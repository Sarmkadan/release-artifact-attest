using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace ReleaseArtifactAttest;

/// <summary>
/// Collects <see cref="BuildContext"/> from git, the publish directory's deps/runtimeconfig files and the PE headers of its assemblies.
/// </summary>
public sealed class BuildContextReader
{
    private readonly IGitProvider _git;
    private readonly Func<string?> _sdkVersionProbe;

    public BuildContextReader(IGitProvider git, Func<string?>? sdkVersionProbe = null)
    {
        _git = git;
        _sdkVersionProbe = sdkVersionProbe ?? (() => Environment.GetEnvironmentVariable("ATTEST_SDK_VERSION"));
    }

    public BuildContext Read(string publishDirectory, string sourceDirectory, IReadOnlyList<FileEntry> files)
    {
        var git = _git.Read(sourceDirectory);
        var (tfm, rid) = ReadDepsTarget(publishDirectory);
        var sdk = _sdkVersionProbe() ?? ReadRuntimeVersion(publishDirectory);

        var assemblies = 0;
        var deterministic = 0;
        var nonDeterministic = new List<string>();
        foreach (var file in files.Where(f => f.LinkTarget is null && (f.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))))
        {
            var flag = IsDeterministicAssembly(Path.Combine(publishDirectory, file.Path));
            if (flag is null)
            {
                continue;
            }

            assemblies++;
            if (flag.Value)
            {
                deterministic++;
            }
            else
            {
                nonDeterministic.Add(file.Path);
            }
        }

        return new BuildContext
        {
            GitCommit = git.Commit,
            GitTag = git.Tag,
            GitDirty = git.Dirty,
            SdkVersion = sdk,
            TargetFramework = tfm,
            RuntimeIdentifier = rid,
            Assemblies = assemblies,
            DeterministicAssemblies = deterministic,
            NonDeterministic = nonDeterministic,
        };
    }

    /// <summary>
    /// Returns true when the PE file carries a Reproducible debug directory entry, false for a managed
    /// assembly without one, and null when the file is not a managed PE image.
    /// </summary>
    public static bool? IsDeterministicAssembly(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new PEReader(stream);
            if (!reader.HasMetadata)
            {
                return null;
            }

            return reader.ReadDebugDirectory().Any(e => e.Type == DebugDirectoryEntryType.Reproducible);
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    internal static (string? Tfm, string? Rid) ReadDepsTarget(string publishDirectory)
    {
        var candidates = Directory.EnumerateFiles(publishDirectory, "*.deps.json", SearchOption.TopDirectoryOnly)
            .OrderBy(x => x, StringComparer.Ordinal).ToList();
        if (candidates.Count == 0)
        {
            return (null, null);
        }

        // The entry application is the one with a runtimeconfig.json next to its deps.json; plugins don't have one.
        var entryCandidates = candidates
            .Where(d => File.Exists(Path.Combine(publishDirectory, Path.GetFileName(d)[..^".deps.json".Length] + ".runtimeconfig.json")))
            .ToList();
        var deps = entryCandidates.Count == 1 ? entryCandidates[0] : candidates[0];

        try
        {
            var bytes = File.ReadAllBytes(deps);
            ReadOnlyMemory<byte> json = bytes;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                json = bytes.AsMemory(3);
            }

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("runtimeTarget", out var target)
                || target.ValueKind != JsonValueKind.Object
                || !target.TryGetProperty("name", out var nameEl)
                || nameEl.ValueKind != JsonValueKind.String)
            {
                return (null, null);
            }

            var name = nameEl.GetString();
            if (string.IsNullOrEmpty(name))
            {
                return (null, null);
            }

            var slash = name.IndexOf('/', StringComparison.Ordinal);
            var tfm = slash < 0 ? name : name[..slash];
            var rid = slash < 0 ? null : name[(slash + 1)..];
            return (string.IsNullOrEmpty(tfm) ? null : tfm, string.IsNullOrEmpty(rid) ? null : rid);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    internal static string? ReadRuntimeVersion(string publishDirectory)
    {
        var config = Directory.EnumerateFiles(publishDirectory, "*.runtimeconfig.json", SearchOption.TopDirectoryOnly)
            .OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault();
        if (config is null)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(config));
            if (doc.RootElement.TryGetProperty("runtimeOptions", out var options))
            {
                if (options.TryGetProperty("framework", out var fw) && fw.TryGetProperty("version", out var v))
                {
                    return "runtime " + v.GetString();
                }

                if (options.TryGetProperty("includedFrameworks", out var inc) && inc.ValueKind == JsonValueKind.Array && inc.GetArrayLength() > 0
                    && inc[0].TryGetProperty("version", out var iv))
                {
                    return "runtime " + iv.GetString();
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }
}
