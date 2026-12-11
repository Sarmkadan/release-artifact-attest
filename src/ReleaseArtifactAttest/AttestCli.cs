using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ReleaseArtifactAttest;

/// <summary>
/// Implements the <c>attest</c> commands. Exit codes: 0 success, 1 verification/compare failure, 2 usage or input error,
/// 70 internal error (an unexpected exception; the message is printed without a stack trace unless <c>ATTEST_DEBUG=1</c>).
/// </summary>
public sealed class AttestCli
{
    public const int Ok = 0;
    public const int Failed = 1;
    public const int UsageError = 2;
    public const int InternalError = 70;
    public const int Cancelled = 130;

    private readonly TextWriter _out;
    private readonly TextWriter _err;
    private readonly IGitProvider _git;
    private readonly TimeProvider _time;
    private readonly Func<string?>? _sdkProbe;

    public AttestCli(TextWriter output, TextWriter error, IGitProvider? git = null, TimeProvider? time = null, Func<string?>? sdkProbe = null)
    {
        _out = output;
        _err = error;
        _git = git ?? new GitCliProvider();
        _time = time ?? TimeProvider.System;
        _sdkProbe = sdkProbe;
    }

    /// <summary>
    /// Runs one command. Cancelling <paramref name="ct"/> stops a scan and returns <see cref="Cancelled"/> with no output file written.
    /// </summary>
    public int Run(string[] args, CancellationToken ct = default)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage(_out);
            return args.Length == 0 ? UsageError : Ok;
        }

        int Fail(int exitCode, string message, Exception? detail = null)
        {
            _err.WriteLine($"error: {message}");
            if (detail is not null)
            {
                _err.WriteLine(detail.ToString());
            }

            return exitCode;
        }

        try
        {
            var parsed = ParsedArgs.Parse(args.Skip(1));
            if (s_allowedOptions.TryGetValue(args[0], out var allowed))
            {
                var unknown = parsed.OptionNames.Order(StringComparer.Ordinal).FirstOrDefault(name => !allowed.Contains(name));
                if (unknown is not null)
                {
                    var suggestion = Suggest(unknown, allowed);
                    throw new ArgumentException($"Unknown option {unknown} for '{args[0]}'." + (suggestion is null ? string.Empty : $" Did you mean {suggestion}?"));
                }
            }

            return args[0] switch
            {
                "keygen" => Keygen(parsed),
                "create" => Create(parsed, ct),
                "verify" => Verify(parsed, ct),
                "compare" => Compare(parsed),
                "--version" => Version(),
                _ => Unknown(args[0]),
            };
        }
        catch (OperationCanceledException)
        {
            return Fail(Cancelled, "cancelled");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or CryptographicException or UnauthorizedAccessException or JsonException)
        {
            return Fail(UsageError, ex.Message);
        }
        catch (Exception ex)
        {
            var debug = Environment.GetEnvironmentVariable("ATTEST_DEBUG") == "1";
            return Fail(InternalError, $"internal error: {ex.GetType().Name}: {ex.Message}", debug ? ex : null);
        }
    }

    private int Version()
    {
        _out.WriteLine("attest " + ToolInfo.Version + " (manifest format " + ReleaseManifest.CurrentFormatVersion + ")");
        return Ok;
    }

    private int Unknown(string command)
    {
        _err.WriteLine($"error: unknown command '{command}'");
        PrintUsage(_err);
        return UsageError;
    }

    private int Keygen(ParsedArgs args)
    {
        var alg = (args.Get("--alg") ?? "ed25519") switch
        {
            "ed25519" => SignatureAlgorithms.Ed25519,
            "ecdsa-p256" or SignatureAlgorithms.EcdsaP256 => SignatureAlgorithms.EcdsaP256,
            var other => throw new ArgumentException($"Unknown algorithm '{other}'. Use ed25519 or ecdsa-p256."),
        };
        var basePath = args.Get("--output") ?? "attest";
        if (Path.EndsInDirectorySeparator(basePath))
        {
            throw new ArgumentException("--output must be a file base name, not a directory");
        }

        var privPath = basePath + ".pem";
        var pubPath = basePath + ".pub";
        if (!args.Has("--force") && (File.Exists(privPath) || File.Exists(pubPath)))
        {
            throw new IOException($"{privPath} or {pubPath} already exists; pass --force to overwrite.");
        }

        var pair = KeyFiles.Generate(alg);
        var overwrite = args.Has("--force");
        var pubCreated = false;
        try
        {
            pubCreated = WriteKeyFile(pubPath, pair.PublicKeyPem, isPrivate: false, overwrite);
            WriteKeyFile(privPath, pair.PrivateKeyPem, isPrivate: true, overwrite);
        }
        catch (Exception)
        {
            if (pubCreated)
            {
                File.Delete(pubPath);
            }

            throw;
        }

        _out.WriteLine($"generated {pair.Algorithm} key {pair.KeyId}");
        _out.WriteLine($"  private: {privPath}");
        _out.WriteLine($"  public:  {pubPath}");
        return Ok;
    }

    /// <summary>
    /// Writes PEM text to a sibling temp file created with the final mode, then moves it onto <paramref name="path"/>.
    /// </summary>
    /// <returns><c>true</c> when <paramref name="path"/> did not exist before this call.</returns>
    /// <exception cref="IOException">The target exists and <paramref name="overwrite"/> is <c>false</c>, or the move fails.</exception>
    private static bool WriteKeyFile(string path, string pem, bool isPrivate, bool overwrite)
    {
        var existed = File.Exists(path);
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (isPrivate && !OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (var stream = new FileStream(tmp, options))
            {
                stream.Write(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(pem));
            }

            File.Move(tmp, path, overwrite);
        }
        finally
        {
            if (File.Exists(tmp))
            {
                File.Delete(tmp);
            }
        }

        return !existed;
    }

    private int Create(ParsedArgs args, CancellationToken ct)
    {
        var dir = SinglePositional(args, "publish directory");
        var signer = KeyFiles.LoadSigner(File.ReadAllText(args.Require("--key")));
        var output = args.Get("--output") ?? "release.manifest.json";

        var exclude = args.GetAll("--exclude").ToList();
        var outputFull = Path.GetFullPath(output);
        var dirFull = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
        if (outputFull.StartsWith(dirFull, StringComparison.Ordinal))
        {
            exclude.Add(ArtifactScanner.NormalizePath(Path.GetRelativePath(dirFull, outputFull)));
        }

        // The publish directory and the manifest are build outputs, so their own changes never make the source tree dirty.
        GitReadOptions? gitOptions = args.Has("--ignore-untracked")
            ? new GitReadOptions(IgnoreUntracked: true, ExcludePaths: [Path.GetFullPath(dir), outputFull])
            : null;

        var builder = new ManifestBuilder(new BuildContextReader(_git, _sdkProbe), _time);
        var manifest = builder.Create(new CreateOptions
        {
            PublishDirectory = dir,
            SourceDirectory = args.Get("--source"),
            SbomPath = args.Get("--sbom"),
            Exclude = exclude,
            FollowSymlinks = args.Has("--follow-symlinks"),
            AllowCaseCollisions = args.Has("--allow-case-collisions"),
            AllowEmpty = args.Has("--allow-empty"),
            GitOptions = gitOptions,
        }, signer, ct);
        (signer as IDisposable)?.Dispose();

        ManifestSerializer.Save(manifest, output);
        _out.WriteLine($"wrote {output}: {manifest.Files.Count} files, signed {manifest.Signature!.Algorithm} key {manifest.Signature.KeyId}");
        if (manifest.Build.GitDirty == true)
        {
            _err.WriteLine("warning: git working tree is dirty");
        }

        if (manifest.Build.NonDeterministic.Count > 0)
        {
            _err.WriteLine($"warning: {manifest.Build.NonDeterministic.Count} assemblies were not built deterministically");
        }

        return Ok;
    }

    private int Verify(ParsedArgs args, CancellationToken ct)
    {
        var dir = SinglePositional(args, "deployed directory");
        var manifestPath = args.Require("--manifest");
        var manifest = ManifestSerializer.Load(manifestPath);
        var key = KeyFiles.LoadVerifier(File.ReadAllText(args.Require("--pub")));
        if (manifest.Files.Count == 0 && !args.Has("--allow-empty"))
        {
            (key as IDisposable)?.Dispose();
            _out.WriteLine("FAILED: manifest lists no files");
            return Failed;
        }

        var exclude = args.GetAll("--exclude").ToList();
        var manifestFull = Path.GetFullPath(manifestPath);
        var dirFull = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
        if (manifestFull.StartsWith(dirFull, StringComparison.Ordinal))
        {
            exclude.Add(ArtifactScanner.NormalizePath(Path.GetRelativePath(dirFull, manifestFull)));
        }

        var result = new Verifier(key).Verify(manifest, dir, exclude, args.Get("--sbom"), args.Has("--follow-symlinks"), ct);
        (key as IDisposable)?.Dispose();

        _out.WriteLine($"signature: {result.Signature}");
        PrintDiff(result.Files);
        if (result.SbomError is not null)
        {
            _out.WriteLine($"sbom: {result.SbomError}");
        }

        _out.WriteLine(result.Success ? "OK: deployment matches the signed manifest" : "FAILED: deployment does not match the signed manifest");
        return result.Success ? Ok : Failed;
    }

    private int Compare(ParsedArgs args)
    {
        if (args.Positional.Count != 2)
        {
            throw new ArgumentException("compare expects exactly two manifest paths.");
        }

        var left = ManifestSerializer.Load(args.Positional[0]);
        var right = ManifestSerializer.Load(args.Positional[1]);
        var result = ManifestComparer.Compare(left, right);

        PrintDiff(result.Files);
        foreach (var field in result.Build)
        {
            _out.WriteLine($"  build.{field.Field}: {ConsoleText.Escape(field.Left ?? "(none)")} -> {ConsoleText.Escape(field.Right ?? "(none)")}");
        }

        if (result.SbomDiffers)
        {
            _out.WriteLine("  sbom digest differs");
        }

        _out.WriteLine(result.Reproducible ? "REPRODUCIBLE: file sets are identical" : "NOT REPRODUCIBLE: file sets differ");
        return result.Reproducible ? Ok : Failed;
    }

    private void PrintDiff(FileDiff diff)
    {
        foreach (var path in diff.Added)
        {
            _out.WriteLine($"  added:    {ConsoleText.Escape(path)}");
        }

        foreach (var path in diff.Removed)
        {
            _out.WriteLine($"  removed:  {ConsoleText.Escape(path)}");
        }

        foreach (var path in diff.Modified)
        {
            _out.WriteLine($"  modified: {ConsoleText.Escape(path)}");
        }

        foreach (var rename in diff.CaseRenamed)
        {
            _out.WriteLine($"  renamed (case): {rename.From} -> {rename.To}");
        }
    }

    private static string SinglePositional(ParsedArgs args, string what)
    {
        if (args.Positional.Count != 1)
        {
            throw new ArgumentException($"Expected exactly one {what}.");
        }

        return args.Positional[0];
    }

    /// <summary>
    /// Options each command reads. An option a command reads must be listed here as well as in its handler;
    /// any option not listed is rejected as unknown.
    /// </summary>
    private static readonly Dictionary<string, HashSet<string>> s_allowedOptions = new(StringComparer.Ordinal)
    {
        ["keygen"] = new(StringComparer.Ordinal) { "--alg", "--output", "--force" },
        ["create"] = new(StringComparer.Ordinal) { "--key", "--output", "--sbom", "--source", "--exclude", "--follow-symlinks", "--allow-case-collisions", "--ignore-untracked", "--allow-empty" },
        ["verify"] = new(StringComparer.Ordinal) { "--manifest", "--pub", "--sbom", "--exclude", "--json", "--follow-symlinks", "--allow-empty" },
        ["compare"] = new(StringComparer.Ordinal) { "--json" },
        ["--version"] = new(StringComparer.Ordinal),
    };

    /// <summary>
    /// Returns the candidate closest to <paramref name="name"/> within edit distance 2, or <c>null</c> when none is that close.
    /// </summary>
    private static string? Suggest(string name, IEnumerable<string> candidates)
    {
        string? best = null;
        var bestDistance = 3;
        foreach (var candidate in candidates.Order(StringComparer.Ordinal))
        {
            var distance = EditDistance(name, candidate);
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static int EditDistance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }

            (prev, curr) = (curr, prev);
        }

        return prev[b.Length];
    }

    private static void PrintUsage(TextWriter w)
    {
        w.WriteLine("""
            usage:
              attest keygen [--alg ed25519|ecdsa-p256] [-o basename] [--force]
              attest create <publish-dir> --key key.pem [-o release.manifest.json] [--sbom bom.json] [--source dir] [--exclude name] [--follow-symlinks] [--allow-case-collisions] [--allow-empty]
              attest verify <deployed-dir> --manifest m.json --pub key.pub [--sbom bom.json] [--exclude name] [--follow-symlinks] [--allow-empty]
              attest compare <m1.json> <m2.json>
              attest --version
            exit codes: 0 ok, 1 failed, 2 usage/input error, 70 internal error
            """);
    }
}
