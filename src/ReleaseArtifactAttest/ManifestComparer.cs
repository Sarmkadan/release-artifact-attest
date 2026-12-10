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
        Check("gitDirty", left.Build.GitDirty?.ToString(), right.Build.GitDirty?.ToString());
        Check("sdkVersion", left.Build.SdkVersion, right.Build.SdkVersion);
        Check("targetFramework", left.Build.TargetFramework, right.Build.TargetFramework);
        Check("runtimeIdentifier", left.Build.RuntimeIdentifier, right.Build.RuntimeIdentifier);

        var sbomDiffers = !string.Equals(left.Sbom?.Sha256, right.Sbom?.Sha256, StringComparison.Ordinal);
        return new ComparisonResult(files, build, sbomDiffers);
    }
}
