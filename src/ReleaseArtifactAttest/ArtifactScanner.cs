using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReleaseArtifactAttest;

/// <summary>
/// A single file in a release, identified by its path relative to the release root.
/// A symbolic link is an entry with <see cref="LinkTarget"/> set; its <see cref="Sha256"/> and <see cref="Size"/> are null
/// unless the scan followed the link.
/// </summary>
public sealed record FileEntry(
    string Path,
    string? Sha256,
    long? Size,
    [property: JsonPropertyName("linkTarget")] string? LinkTarget = null)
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
    private const int HashBufferSize = 80 * 1024;

    private readonly IReadOnlyList<string> _excludedFileNames;
    private readonly bool _followSymlinks;

    public ArtifactScanner(IEnumerable<string>? excludedFileNames = null, bool followSymlinks = false)
    {
        _excludedFileNames = excludedFileNames?.Select(NormalizePath).ToArray() ?? [];
        _followSymlinks = followSymlinks;
    }

    /// <summary>
    /// Scans <paramref name="root"/> recursively. Paths use forward slashes and are sorted ordinally.
    /// Symbolic links are recorded with their stored target and are never traversed, so a link to a directory
    /// contributes one entry. With follow-symlinks, a link to a file is hashed through its target; a link that is
    /// dangling or resolves outside <paramref name="root"/> throws <see cref="InvalidDataException"/>.
    /// Cancellation is checked before each directory entry; a cancelled scan throws <see cref="OperationCanceledException"/>
    /// and returns no partial result.
    /// </summary>
    public IReadOnlyList<FileEntry> Scan(string root, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var fullRoot = System.IO.Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot))
        {
            throw new DirectoryNotFoundException($"Directory not found: {root}");
        }

        var resolvedRoot = ResolvePhysicalPath(fullRoot) ?? fullRoot;
        var entries = new List<FileEntry>();
        Walk(fullRoot, resolvedRoot, fullRoot, entries, ct);

        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (!seenPaths.Add(entry.Path))
            {
                throw new InvalidDataException($"Two files map to the same manifest path '{entry.Path}'");
            }
        }

        entries.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return entries;
    }

    /// <summary>
    /// Computes the lowercase hex SHA-256 digest of a file.
    /// </summary>
    public static string HashFile(string path) => HashFileWithSize(path).Sha256;

    /// <summary>
    /// Computes the lowercase hex SHA-256 digest of a file and the number of bytes that were hashed, both from the same
    /// read, so the size always belongs to the digest even if the file grows while it is read. The file may be open for
    /// reading and writing by other processes. Throws <see cref="OperationCanceledException"/> if <paramref name="ct"/> is cancelled.
    /// </summary>
    public static (string Sha256, long Size) HashFileWithSize(string path, CancellationToken ct = default)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, HashBufferSize, FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(HashBufferSize);
        try
        {
            long total = 0;
            int read;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                read = stream.Read(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    break;
                }

                hash.AppendData(buffer, 0, read);
                total += read;
            }

            return (Convert.ToHexStringLower(hash.GetHashAndReset()), total);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Converts a relative path to the form stored in manifests: <c>/</c> separators and Unicode NFC, so that a name
    /// written as NFD on macOS and as NFC elsewhere produces the same entry. On hosts whose separator is not
    /// <c>\</c>, a backslash is an ordinary name character and is kept as is.
    /// </summary>
    internal static string NormalizePath(string relative)
    {
        var separated = System.IO.Path.DirectorySeparatorChar == '\\' ? relative.Replace('\\', '/') : relative;
        return separated.Normalize(NormalizationForm.FormC);
    }

    private void Walk(string fullRoot, string resolvedRoot, string directory, List<FileEntry> entries, CancellationToken ct)
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            ct.ThrowIfCancellationRequested();
            var relative = NormalizePath(System.IO.Path.GetRelativePath(fullRoot, path));
            if (IsExcluded(relative))
            {
                continue;
            }

            var linkTarget = ReadLinkTarget(path);
            if (linkTarget is not null)
            {
                entries.Add(_followSymlinks
                    ? FollowLink(resolvedRoot, path, relative, NormalizePath(linkTarget), ct)
                    : new FileEntry(relative, null, null, NormalizePath(linkTarget)));
            }
            else if (Directory.Exists(path))
            {
                Walk(fullRoot, resolvedRoot, path, entries, ct);
            }
            else
            {
                var (sha256, size) = HashFileWithSize(path, ct);
                entries.Add(new FileEntry(relative, sha256, size));
            }
        }
    }

    private static FileEntry FollowLink(string resolvedRoot, string path, string relative, string linkTarget, CancellationToken ct)
    {
        var resolved = ResolvePhysicalPath(path)
            ?? throw new InvalidDataException($"Symlink '{relative}' cannot be followed: its target does not exist.");
        if (!IsWithin(resolvedRoot, resolved))
        {
            throw new InvalidDataException($"Symlink '{relative}' resolves outside the release root and cannot be followed.");
        }

        // Directory links are recorded without a digest; their contents are covered by the files they contain.
        if (Directory.Exists(resolved))
        {
            return new FileEntry(relative, null, null, linkTarget);
        }

        var (sha256, size) = HashFileWithSize(resolved, ct);
        return new FileEntry(relative, sha256, size, linkTarget);
    }

    /// <summary>
    /// Returns the target stored in a symbolic link (or junction), or null when <paramref name="path"/> is not a link.
    /// </summary>
    private static string? ReadLinkTarget(string path) =>
        (Directory.Exists(path) ? (FileSystemInfo)new DirectoryInfo(path) : new FileInfo(path)).LinkTarget;

    /// <summary>
    /// Resolves every symbolic link in <paramref name="fullPath"/> one component at a time, including links in parent
    /// directories. Returns null when the path does not exist after resolution.
    /// </summary>
    internal static string? ResolvePhysicalPath(string fullPath)
    {
        const int maxLinkHops = 40;
        var current = System.IO.Path.GetPathRoot(fullPath) ?? string.Empty;
        var pending = new Stack<string>();
        PushComponents(pending, fullPath[current.Length..]);

        var hops = 0;
        while (pending.Count > 0)
        {
            var part = pending.Pop();
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                current = System.IO.Path.GetDirectoryName(current) ?? current;
                continue;
            }

            var next = System.IO.Path.Combine(current, part);
            var target = ReadLinkTarget(next);
            if (target is null)
            {
                if (!File.Exists(next) && !Directory.Exists(next))
                {
                    return null;
                }

                current = next;
                continue;
            }

            if (++hops > maxLinkHops)
            {
                throw new IOException($"Too many levels of symbolic links while resolving '{fullPath}'.");
            }

            if (System.IO.Path.IsPathRooted(target))
            {
                current = System.IO.Path.GetPathRoot(target)!;
                PushComponents(pending, target[current.Length..]);
            }
            else
            {
                PushComponents(pending, target);
            }
        }

        return current;
    }

    private static void PushComponents(Stack<string> pending, string path)
    {
        var parts = path.Split(new[] { '/', System.IO.Path.DirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        for (var i = parts.Length - 1; i >= 0; i--)
        {
            pending.Push(parts[i]);
        }
    }

    private static bool IsWithin(string root, string path)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var prefix = root.EndsWith(System.IO.Path.DirectorySeparatorChar) ? root : root + System.IO.Path.DirectorySeparatorChar;
        return string.Equals(path, root, comparison) || path.StartsWith(prefix, comparison);
    }

    internal bool IsExcluded(string relative)
    {
        var name = System.IO.Path.GetFileName(relative);
        return _excludedFileNames.Any(x => string.Equals(x, name, StringComparison.Ordinal) || string.Equals(x, relative, StringComparison.Ordinal));
    }
}
