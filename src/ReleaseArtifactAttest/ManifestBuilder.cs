using System.Text.Json;

namespace ReleaseArtifactAttest;

/// <summary>
/// Options for <see cref="ManifestBuilder.Create"/>.
/// </summary>
public sealed record CreateOptions
{
    public required string PublishDirectory { get; init; }

    public string? SourceDirectory { get; init; }

    public string? SbomPath { get; init; }

    public IReadOnlyList<string> Exclude { get; init; } = [];

    /// <summary>
    /// When true, symlinks to files are hashed through their target. See <see cref="ArtifactScanner.Scan"/>.
    /// </summary>
    public bool FollowSymlinks { get; init; }

    /// <summary>
    /// When true, paths that differ only by case are accepted. Such a manifest cannot be fully verified on a
    /// case-insensitive file system, where the two files cannot exist side by side.
    /// </summary>
    public bool AllowCaseCollisions { get; init; }
}

/// <summary>
/// Scans a publish directory, gathers build context and produces a signed manifest.
/// </summary>
public sealed class ManifestBuilder
{
    private readonly BuildContextReader _contextReader;
    private readonly TimeProvider _time;

    public ManifestBuilder(BuildContextReader contextReader, TimeProvider? time = null)
    {
        _contextReader = contextReader;
        _time = time ?? TimeProvider.System;
    }

    public ReleaseManifest Create(CreateOptions options, ISigner signer)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(signer);

        var files = new ArtifactScanner(options.Exclude, options.FollowSymlinks).Scan(options.PublishDirectory);
        EnsureNoPathCollisions(files, options.AllowCaseCollisions);
        var context = _contextReader.Read(options.PublishDirectory, options.SourceDirectory ?? Directory.GetCurrentDirectory(), files);
        var unsigned = new ReleaseManifest
        {
            CreatedAt = TruncateToSeconds(_time.GetUtcNow()),
            Build = context,
            Files = files,
            Sbom = options.SbomPath is null ? null : ReadSbom(options.SbomPath),
        };

        return Sign(unsigned, signer);
    }

    public static ReleaseManifest Sign(ReleaseManifest manifest, ISigner signer)
    {
        var payload = ManifestSerializer.GetSigningPayload(manifest);
        var signature = signer.Sign(payload);
        return manifest with { Signature = new ManifestSignature(signer.Algorithm, signer.KeyId, Convert.ToBase64String(signature)) };
    }

    /// <summary>
    /// Hashes a CycloneDX JSON SBOM and validates that it declares <c>bomFormat: CycloneDX</c>.
    /// </summary>
    public static SbomReference ReadSbom(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"SBOM file not found: {path}", path);
        }

        string? specVersion;
        try
        {
            using var stream = File.OpenRead(path);
            using var doc = JsonDocument.Parse(stream);
            if (!doc.RootElement.TryGetProperty("bomFormat", out var format) || format.GetString() != "CycloneDX")
            {
                throw new InvalidDataException($"{path} is not a CycloneDX JSON SBOM (missing bomFormat: CycloneDX).");
            }

            specVersion = doc.RootElement.TryGetProperty("specVersion", out var sv) ? sv.GetString() : null;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path} is not valid JSON: {ex.Message}", ex);
        }

        return new SbomReference("CycloneDX", specVersion, Path.GetFileName(path), ArtifactScanner.HashFile(path));
    }

    /// <summary>
    /// Rejects two entries with the same path, and, unless <paramref name="allowCaseCollisions"/> is true, two paths
    /// that differ only by case. Such paths would collide on Windows and macOS, so the manifest could not be verified there.
    /// </summary>
    internal static void EnsureNoPathCollisions(IEnumerable<FileEntry> files, bool allowCaseCollisions)
    {
        var exact = new HashSet<string>(StringComparer.Ordinal);
        var folded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (!exact.Add(file.Path))
            {
                throw new InvalidDataException($"Two files have the same path '{file.Path}' after Unicode NFC normalisation.");
            }

            if (!folded.TryAdd(file.Path, file.Path) && !allowCaseCollisions)
            {
                throw new InvalidDataException(
                    $"Paths '{folded[file.Path]}' and '{file.Path}' differ only by case and would collide on case-insensitive file systems. " +
                    "Rename one of them, or pass --allow-case-collisions to create the manifest anyway.");
            }
        }
    }

    private static DateTimeOffset TruncateToSeconds(DateTimeOffset value) =>
        new(value.Ticks - (value.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
}
