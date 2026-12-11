using System.Globalization;

namespace ReleaseArtifactAttest;

/// <summary>
/// A difference in a build-context field between two manifests.
/// </summary>
public sealed record FieldDifference(string Field, string? Left, string? Right);

/// <summary>
/// Result of comparing two manifests for reproducibility.
/// </summary>
public sealed record ComparisonResult(FileDiff Files, IReadOnlyList<FieldDifference> Build, bool SbomDiffers)
{
    /// <summary>
    /// Reproducible means byte-identical file sets. Build-context differences are informational.
    /// </summary>
    public bool Reproducible => Files.IsEmpty;
}

/// <summary>
/// Compares two manifests, ignoring timestamps and signatures.
/// </summary>
public static class ManifestComparer
{
    public static ComparisonResult Compare(ReleaseManifest left, ReleaseManifest right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var files = FileDiff.Compute(left.Files, right.Files);
        var build = new List<FieldDifference>();
        void Check(string field, string? a, string? b)
        {
            if (!string.Equals(a, b, StringComparison.Ordinal))
            {
                build.Add(new FieldDifference(field, a, b));
            }
        }

        Check("gitCommit", left.Build.GitCommit, right.Build.GitCommit);
        Check("gitTag", left.Build.GitTag, right.Build.GitTag);
        Check("gitDirty", JsonBool(left.Build.GitDirty), JsonBool(right.Build.GitDirty));
        Check("sdkVersion", left.Build.SdkVersion, right.Build.SdkVersion);
        Check("targetFramework", left.Build.TargetFramework, right.Build.TargetFramework);
        Check("runtimeIdentifier", left.Build.RuntimeIdentifier, right.Build.RuntimeIdentifier);
        Check("assemblies", left.Build.Assemblies.ToString(CultureInfo.InvariantCulture), right.Build.Assemblies.ToString(CultureInfo.InvariantCulture));
        Check("deterministicAssemblies", left.Build.DeterministicAssemblies.ToString(CultureInfo.InvariantCulture), right.Build.DeterministicAssemblies.ToString(CultureInfo.InvariantCulture));

        var sbomDiffers = !string.Equals(left.Sbom?.Sha256, right.Sbom?.Sha256, StringComparison.Ordinal);
        return new ComparisonResult(files, build, sbomDiffers);
    }

    // Rendered as the JSON literal used in the manifest file, so a reported value matches what a user sees there.
    private static string? JsonBool(bool? value) => value switch
    {
        true => "true",
        false => "false",
        null => null,
    };
}
