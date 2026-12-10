using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReleaseArtifactAttest;

/// <summary>
/// A single file in a release, identified by its path relative to the release root.
/// </summary>
public sealed record FileEntry(string Path, string Sha256, long Size)
{
    /// <summary>
    /// Properties this version does not model, kept verbatim so they remain part of the signed payload.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extensions { get; init; } = [];
}

/// <summary>
/// Walks a publish directory and computes a SHA-256 digest for every file.
/// </summary>
public sealed class ArtifactScanner
{
    private readonly IReadOnlyList<string> _excludedFileNames;

    public ArtifactScanner(IEnumerable<string>? excludedFileNames = null)
    {
        _excludedFileNames = excludedFileNames?.ToArray() ?? [];
    }

    /// <summary>
    /// Scans <paramref name="root"/> recursively. Paths use forward slashes and are sorted ordinally.
    /// </summary>
    public IReadOnlyList<FileEntry> Scan(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var fullRoot = System.IO.Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot))
        {
            throw new DirectoryNotFoundException($"Directory not found: {root}");
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false,
        };

        var entries = new List<FileEntry>();
        foreach (var file in Directory.EnumerateFiles(fullRoot, "*", options))
        {
            var relative = NormalizePath(System.IO.Path.GetRelativePath(fullRoot, file));
            if (IsExcluded(relative))
            {
                continue;
            }

            entries.Add(new FileEntry(relative, HashFile(file), new FileInfo(file).Length));
        }

        entries.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return entries;
    }

    /// <summary>
    /// Computes the lowercase hex SHA-256 digest of a file.
    /// </summary>
    public static string HashFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    internal static string NormalizePath(string relative) => relative.Replace('\\', '/');

    private bool IsExcluded(string relative)
    {
        var name = System.IO.Path.GetFileName(relative);
        return _excludedFileNames.Any(x => string.Equals(x, name, StringComparison.Ordinal) || string.Equals(x, relative, StringComparison.Ordinal));
    }
}
