using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReleaseArtifactAttest;

/// <summary>
/// The signed description of a release. Serialised as canonical JSON; see docs/manifest-format.md.
/// </summary>
public sealed record ReleaseManifest
{
    public const string CurrentFormatVersion = "1";

    [JsonPropertyName("formatVersion")]
    public string FormatVersion { get; init; } = CurrentFormatVersion;

    [JsonPropertyName("tool")]
    public string Tool { get; init; } = "release-artifact-attest/0.1.0";

    [JsonPropertyName("createdAt")]
    public DateTimeOffset CreatedAt { get; init; }

    [JsonPropertyName("build")]
    public required BuildContext Build { get; init; }

    [JsonPropertyName("sbom")]
    public SbomReference? Sbom { get; init; }

    [JsonPropertyName("files")]
    public required IReadOnlyList<FileEntry> Files { get; init; }

    [JsonPropertyName("signature")]
    public ManifestSignature? Signature { get; init; }

    /// <summary>
    /// Properties this version does not model, kept verbatim so they remain part of the signed payload.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extensions { get; init; } = [];
}

/// <summary>
/// Digest of a CycloneDX SBOM that describes the release.
/// </summary>
public sealed record SbomReference(
    [property: JsonPropertyName("format")] string Format,
    [property: JsonPropertyName("specVersion")] string? SpecVersion,
    [property: JsonPropertyName("fileName")] string FileName,
    [property: JsonPropertyName("sha256")] string Sha256)
{
    /// <summary>
    /// Properties this version does not model, kept verbatim so they remain part of the signed payload.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extensions { get; init; } = [];
}

/// <summary>
/// Detached signature over the canonical JSON of the manifest without the signature field.
/// </summary>
public sealed record ManifestSignature(
    [property: JsonPropertyName("algorithm")] string Algorithm,
    [property: JsonPropertyName("keyId")] string KeyId,
    [property: JsonPropertyName("value")] string Value);
