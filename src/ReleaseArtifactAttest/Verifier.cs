namespace ReleaseArtifactAttest;

/// <summary>
/// Difference between two file sets.
/// </summary>
public sealed record FileDiff(
    IReadOnlyList<string> Added,
    IReadOnlyList<string> Removed,
    IReadOnlyList<string> Modified)
{
    public bool IsEmpty => Added.Count == 0 && Removed.Count == 0 && Modified.Count == 0;

    /// <summary>
    /// Compares <paramref name="expected"/> (the manifest) to <paramref name="actual"/> (what is on disk).
    /// </summary>
    public static FileDiff Compute(IEnumerable<FileEntry> expected, IEnumerable<FileEntry> actual)
    {
        var expectedMap = expected.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var actualMap = actual.ToDictionary(f => f.Path, StringComparer.Ordinal);

        var added = actualMap.Keys.Where(k => !expectedMap.ContainsKey(k)).Order(StringComparer.Ordinal).ToList();
        var removed = expectedMap.Keys.Where(k => !actualMap.ContainsKey(k)).Order(StringComparer.Ordinal).ToList();
        // A regular file replaced by a symlink (or the reverse) differs in LinkTarget, so it counts as modified.
        var modified = expectedMap
            .Where(p => actualMap.TryGetValue(p.Key, out var a)
                && (a.LinkTarget != p.Value.LinkTarget || a.Sha256 != p.Value.Sha256 || a.Size != p.Value.Size))
            .Select(p => p.Key).Order(StringComparer.Ordinal).ToList();
        return new FileDiff(added, removed, modified);
    }
}

public enum SignatureStatus
{
    Valid,
    Missing,
    Invalid,
    KeyMismatch,
    AlgorithmMismatch,
}

/// <summary>
/// Outcome of verifying a deployed directory against a signed manifest.
/// </summary>
public sealed record VerificationResult(SignatureStatus Signature, FileDiff Files, string? SbomError)
{
    public bool Success => Signature == SignatureStatus.Valid && Files.IsEmpty && SbomError is null;
}

/// <summary>
/// Verifies the manifest signature and compares the manifest to the files on disk.
/// </summary>
public sealed class Verifier
{
    private readonly ISignatureVerifier _key;

    public Verifier(ISignatureVerifier key)
    {
        _key = key;
    }

    public SignatureStatus CheckSignature(ReleaseManifest manifest)
    {
        var sig = manifest.Signature;
        if (sig is null || string.IsNullOrEmpty(sig.Value))
        {
            return SignatureStatus.Missing;
        }

        if (!string.Equals(sig.Algorithm, _key.Algorithm, StringComparison.Ordinal))
        {
            return SignatureStatus.AlgorithmMismatch;
        }

        if (!string.Equals(sig.KeyId, _key.KeyId, StringComparison.Ordinal))
        {
            return SignatureStatus.KeyMismatch;
        }

        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(sig.Value);
        }
        catch (FormatException)
        {
            return SignatureStatus.Invalid;
        }

        return _key.Verify(ManifestSerializer.GetSigningPayload(manifest), raw) ? SignatureStatus.Valid : SignatureStatus.Invalid;
    }

    /// <summary>
    /// Verifies <paramref name="deployedDirectory"/>. Files listed in <paramref name="exclude"/> (for example the manifest itself) are ignored on disk.
    /// When <paramref name="sbomPath"/> is supplied, its digest must match the manifest's SBOM reference.
    /// <paramref name="followSymlinks"/> must match the setting used when the manifest was created.
    /// </summary>
    public VerificationResult Verify(ReleaseManifest manifest, string deployedDirectory, IEnumerable<string>? exclude = null, string? sbomPath = null, bool followSymlinks = false)
    {
        var signature = CheckSignature(manifest);
        var actual = new ArtifactScanner(exclude, followSymlinks).Scan(deployedDirectory);
        var diff = FileDiff.Compute(manifest.Files, actual);

        string? sbomError = null;
        if (sbomPath is not null)
        {
            if (manifest.Sbom is null)
            {
                sbomError = "manifest does not reference an SBOM";
            }
            else if (!File.Exists(sbomPath))
            {
                sbomError = $"SBOM file not found: {sbomPath}";
            }
            else if (ArtifactScanner.HashFile(sbomPath) != manifest.Sbom.Sha256)
            {
                sbomError = "SBOM digest does not match the manifest";
            }
        }

        return new VerificationResult(signature, diff, sbomError);
    }
}
