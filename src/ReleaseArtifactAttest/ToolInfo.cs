using System.Reflection;

namespace ReleaseArtifactAttest;

/// <summary>
/// Identity of this build of the tool, taken from the assembly so the CLI output and signed manifests cannot drift from the package version.
/// </summary>
internal static class ToolInfo
{
    /// <summary>
    /// The semantic version without source revision metadata, e.g. <c>0.2.0</c> or <c>0.2.0-preview.1</c>.
    /// </summary>
    public static string Version { get; } = ComputeVersion();

    /// <summary>
    /// The value written to the signed <c>tool</c> field of newly created manifests, e.g. <c>release-artifact-attest/0.2.0</c>.
    /// </summary>
    public static string ProducerId => "release-artifact-attest/" + Version;

    private static string ComputeVersion()
    {
        var assembly = typeof(ToolInfo).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrEmpty(informational))
        {
            // The SDK appends "+<commit sha>" as source revision id; it is build metadata, not part of the version.
            var plus = informational.IndexOf('+');
            var version = plus >= 0 ? informational[..plus] : informational;
            if (version.Length > 0)
            {
                return version;
            }
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
