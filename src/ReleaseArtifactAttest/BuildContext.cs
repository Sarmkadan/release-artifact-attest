using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReleaseArtifactAttest;

/// <summary>
/// Describes where and how the release was built.
/// </summary>
public sealed record BuildContext
{
    [JsonPropertyName("gitCommit")]
    public string? GitCommit { get; init; }

    [JsonPropertyName("gitTag")]
    public string? GitTag { get; init; }

    [JsonPropertyName("gitDirty")]
    public bool? GitDirty { get; init; }

    [JsonPropertyName("sdkVersion")]
    public string? SdkVersion { get; init; }

    [JsonPropertyName("targetFramework")]
    public string? TargetFramework { get; init; }

    [JsonPropertyName("runtimeIdentifier")]
    public string? RuntimeIdentifier { get; init; }

    [JsonPropertyName("assemblies")]
    public int Assemblies { get; init; }

    [JsonPropertyName("deterministicAssemblies")]
    public int DeterministicAssemblies { get; init; }

    [JsonPropertyName("nonDeterministic")]
    public IReadOnlyList<string> NonDeterministic { get; init; } = [];

    /// <summary>
    /// Properties this version does not model, kept verbatim so they remain part of the signed payload.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extensions { get; init; } = [];
}
