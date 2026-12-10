using System.Security.Cryptography;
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

        ManifestValidator.Validate(manifest);
        return manifest;
    }

    public static ReleaseManifest Load(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

    public static void Save(ReleaseManifest manifest, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(manifest);

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);

        var bytes = CanonicalJson.SerializeToUtf8(manifest);
        var tempPath = Path.Combine(
            directory,
            $"{Path.GetFileName(fullPath)}.{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4))}.tmp");

        var tempCreated = false;
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                tempCreated = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            tempCreated = false;
        }
        finally
        {
            if (tempCreated)
            {
                TryDeleteQuietly(tempPath);
            }
        }
    }

    private static void TryDeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
