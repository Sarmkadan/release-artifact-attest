using System.Text;

namespace ReleaseArtifactAttest;

/// <summary>
/// Reads and writes manifests and produces the exact byte payload that is signed.
/// </summary>
public static class ManifestSerializer
{
    public static byte[] GetSigningPayload(ReleaseManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return CanonicalJson.SerializeToUtf8(manifest with { Signature = null });
    }

    public static string Serialize(ReleaseManifest manifest) => CanonicalJson.Serialize(manifest);

    public static ReleaseManifest Parse(string json)
    {
        ReleaseManifest manifest;
        try
        {
            manifest = CanonicalJson.Deserialize<ReleaseManifest>(json);
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new InvalidDataException($"Manifest is not valid JSON: {ex.Message}", ex);
        }

        if (manifest.FormatVersion != ReleaseManifest.CurrentFormatVersion)
        {
            throw new InvalidDataException(
                $"Unsupported manifest format version '{manifest.FormatVersion}'; this tool reads version {ReleaseManifest.CurrentFormatVersion}.");
        }

        if (manifest.Files is null || manifest.Build is null)
        {
            throw new InvalidDataException("Manifest is missing required 'files' or 'build' sections.");
        }

        return manifest;
    }

    public static ReleaseManifest Load(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

    public static void Save(ReleaseManifest manifest, string path)
    {
        File.WriteAllBytes(path, CanonicalJson.SerializeToUtf8(manifest));
    }
}
