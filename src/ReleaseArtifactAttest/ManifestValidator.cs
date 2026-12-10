using System.Buffers;

namespace ReleaseArtifactAttest;

/// <summary>
/// Rejects manifests that are valid JSON and carry the required sections but describe a malformed release.
/// The rules are listed under "Validation" in docs/manifest-format.md.
/// </summary>
internal static class ManifestValidator
{
    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdef");

    /// <summary>
    /// Throws <see cref="InvalidDataException"/> naming the offending entry when a rule is broken.
    /// </summary>
    public static void Validate(ReleaseManifest manifest)
    {
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < manifest.Files.Count; i++)
        {
            var entry = manifest.Files[i] ?? throw new InvalidDataException($"files[{i}] is null.");

            ValidatePath(i, entry.Path);
            if (!seenPaths.Add(entry.Path))
            {
                throw new InvalidDataException($"files[{i}] repeats path '{entry.Path}'.");
            }

            ValidateDigest(i, entry);
        }

        if (manifest.Signature is { } signature)
        {
            if (signature.Algorithm is null || signature.KeyId is null || signature.Value is null)
            {
                throw new InvalidDataException("signature must have 'algorithm', 'keyId' and 'value'.");
            }
        }

        if (manifest.Sbom is { } sbom)
        {
            if (!IsSha256Hex(sbom.Sha256))
            {
                throw new InvalidDataException("sbom.sha256 must be 64 lowercase hex characters.");
            }

            if (string.IsNullOrEmpty(sbom.FileName))
            {
                throw new InvalidDataException("sbom.fileName must not be empty.");
            }
        }
    }

    private static void ValidatePath(int index, string? path)
    {
        if (path is null)
        {
            throw new InvalidDataException($"files[{index}] has no 'path'.");
        }

        if (path.Length == 0)
        {
            throw new InvalidDataException($"files[{index}] has an empty path.");
        }

        if (path.Contains('\\') || path.Contains('\0'))
        {
            throw new InvalidDataException($"files[{index}] path '{path}' contains a backslash or NUL character.");
        }

        if (path[0] == '/')
        {
            throw new InvalidDataException($"files[{index}] path '{path}' is absolute.");
        }

        if (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':')
        {
            throw new InvalidDataException($"files[{index}] path '{path}' starts with a drive prefix.");
        }

        foreach (var segment in path.Split('/'))
        {
            if (segment is "" or "." or "..")
            {
                throw new InvalidDataException($"files[{index}] path '{path}' contains an empty, '.' or '..' segment.");
            }
        }
    }

    private static void ValidateDigest(int index, FileEntry entry)
    {
        // Symbolic links recorded without follow-symlinks carry neither digest nor size.
        if (entry.LinkTarget is not null && entry.Sha256 is null && entry.Size is null)
        {
            return;
        }

        if (!IsSha256Hex(entry.Sha256))
        {
            throw new InvalidDataException($"files[{index}] path '{entry.Path}' has a sha256 that is not 64 lowercase hex characters.");
        }

        if (entry.Size is not { } size)
        {
            throw new InvalidDataException($"files[{index}] path '{entry.Path}' has no 'size'.");
        }

        if (size < 0)
        {
            throw new InvalidDataException($"files[{index}] path '{entry.Path}' has a negative size ({size}).");
        }
    }

    private static bool IsSha256Hex(string? value) =>
        value is { Length: 64 } && value.AsSpan().IndexOfAnyExcept(HexDigits) < 0;
}
