using System.Text;

namespace ReleaseArtifactAttest;

/// <summary>
/// A path that is in the manifest as <see cref="From"/> and on disk as <see cref="To"/>, where the two differ only by case.
/// </summary>
public sealed record CaseRename(string From, string To);

/// <summary>
/// Difference between two file sets. Paths are compared in Unicode NFC. A path that appears only on one side with a
/// counterpart on the other side that differs only by case is reported in <see cref="CaseRenamed"/>, not as add and remove.
/// </summary>
public sealed record FileDiff(
    IReadOnlyList<string> Added,
    IReadOnlyList<string> Removed,
    IReadOnlyList<string> Modified,
    IReadOnlyList<CaseRename> CaseRenamed)
{
    public bool IsEmpty => Added.Count == 0 && Removed.Count == 0 && Modified.Count == 0 && CaseRenamed.Count == 0;

    /// <summary>
    /// Compares <paramref name="expected"/> (the manifest) to <paramref name="actual"/> (what is on disk).
    /// Throws <see cref="InvalidDataException"/> when two entries of one side have the same path after NFC normalisation.
    /// </summary>
    public static FileDiff Compute(IEnumerable<FileEntry> expected, IEnumerable<FileEntry> actual)
    {
        var expectedMap = ByPath(expected);
        var actualMap = ByPath(actual);

        var addedKeys = actualMap.Keys.Where(k => !expectedMap.ContainsKey(k)).Order(StringComparer.Ordinal).ToList();
        var removedKeys = expectedMap.Keys.Where(k => !actualMap.ContainsKey(k)).Order(StringComparer.Ordinal).ToList();

        // Pair each removed path with an added path that differs only by case. Ordinal equality is impossible here,
        // because a path cannot be both missing from one map and present in the other.
        var unpairedAdded = addedKeys.ToList();
        var removed = new List<string>();
        var caseRenamed = new List<CaseRename>();
        foreach (var key in removedKeys)
        {
            var index = unpairedAdded.FindIndex(a => string.Equals(a, key, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                removed.Add(key);
            }
            else
            {
                caseRenamed.Add(new CaseRename(key, unpairedAdded[index]));
                unpairedAdded.RemoveAt(index);
            }
        }

        // A regular file replaced by a symlink (or the reverse) differs in LinkTarget, so it counts as modified.
        var modified = expectedMap
            .Where(p => actualMap.TryGetValue(p.Key, out var a)
                && (Nfc(a.LinkTarget) != Nfc(p.Value.LinkTarget) || a.Sha256 != p.Value.Sha256 || a.Size != p.Value.Size))
            .Select(p => p.Key).Order(StringComparer.Ordinal).ToList();
        return new FileDiff(unpairedAdded, removed, modified, caseRenamed);
    }

    private static Dictionary<string, FileEntry> ByPath(IEnumerable<FileEntry> entries)
    {
        var map = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var key = entry.Path.Normalize(NormalizationForm.FormC);
            if (!map.TryAdd(key, entry))
            {
                throw new InvalidDataException($"Path '{key}' is listed more than once after Unicode NFC normalisation.");
            }
        }

        return map;
    }

    private static string? Nfc(string? value) => value?.Normalize(NormalizationForm.FormC);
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

        // Convert.FromBase64String ignores the unused low bits of the final character and skips whitespace, so
        // several texts would decode to one signature. Accept only the canonical encoding of the decoded bytes.
        if (!string.Equals(Convert.ToBase64String(raw), sig.Value, StringComparison.Ordinal))
        {
            return SignatureStatus.Invalid;
        }

        return _key.Verify(ManifestSerializer.GetSigningPayload(manifest), raw) ? SignatureStatus.Valid : SignatureStatus.Invalid;
    }

    /// <summary>
    /// Verifies <paramref name="deployedDirectory"/>. Files listed in <paramref name="exclude"/> (for example the manifest itself) are ignored on disk.
    /// When <paramref name="sbomPath"/> is supplied, its digest must match the manifest's SBOM reference.
    /// <paramref name="followSymlinks"/> must match the setting used when the manifest was created.
    /// Cancelling <paramref name="ct"/> throws <see cref="OperationCanceledException"/> instead of returning a result.
    /// </summary>
    public VerificationResult Verify(ReleaseManifest manifest, string deployedDirectory, IEnumerable<string>? exclude = null, string? sbomPath = null, bool followSymlinks = false, CancellationToken ct = default)
    {
        var signature = CheckSignature(manifest);
        var scanner = new ArtifactScanner(exclude, followSymlinks);
        var actual = scanner.Scan(deployedDirectory, ct);
        var expected = manifest.Files.Where(f => !scanner.IsExcluded(f.Path));
        var diff = FileDiff.Compute(expected, actual);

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
