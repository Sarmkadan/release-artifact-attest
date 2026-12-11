namespace ReleaseArtifactAttest.Tests;

public class ManifestComparerTests
{
    private static ReleaseManifest M(string commit, params FileEntry[] files) => new()
    {
        CreatedAt = DateTimeOffset.UnixEpoch,
        Build = new BuildContext { GitCommit = commit, SdkVersion = "10.0.100" },
        Files = files,
    };

    [Fact]
    public void Compare_IdenticalFilesDifferentTimestamps_IsReproducible()
    {
        var a = M("c1", new FileEntry("a.dll", "11", 1));
        var b = a with { CreatedAt = DateTimeOffset.UtcNow, Signature = new ManifestSignature("ed25519", "k", "s") };

        var result = ManifestComparer.Compare(a, b);

        Assert.True(result.Reproducible);
        Assert.Empty(result.Build);
        Assert.False(result.SbomDiffers);
    }

    [Fact]
    public void Compare_DifferentHash_IsNotReproducibleAndListsModified()
    {
        var result = ManifestComparer.Compare(M("c1", new FileEntry("a.dll", "11", 1)), M("c2", new FileEntry("a.dll", "22", 1)));

        Assert.False(result.Reproducible);
        Assert.Equal(["a.dll"], result.Files.Modified);
        var field = Assert.Single(result.Build);
        Assert.Equal(new FieldDifference("gitCommit", "c1", "c2"), field);
    }

    [Fact]
    public void FileDiff_SameHashDifferentSize_IsModified()
    {
        var diff = FileDiff.Compute([new FileEntry("a", "11", 1)], [new FileEntry("a", "11", 2)]);
        Assert.Equal(["a"], diff.Modified);
    }

    private static BuildContext WithField(BuildContext build, string field, string? value) => field switch
    {
        "gitCommit" => build with { GitCommit = value },
        "gitTag" => build with { GitTag = value },
        "sdkVersion" => build with { SdkVersion = value },
        "targetFramework" => build with { TargetFramework = value },
        "runtimeIdentifier" => build with { RuntimeIdentifier = value },
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, "not a string build field"),
    };

    [Theory]
    [InlineData("gitCommit", "c1", "c2")]
    [InlineData("gitTag", "v1.0.0", "v1.0.1")]
    [InlineData("sdkVersion", "10.0.100", "10.0.101")]
    [InlineData("targetFramework", "net10.0", "net11.0")]
    [InlineData("runtimeIdentifier", "linux-x64", "linux-arm64")]
    public void Compare_SingleBuildFieldDiffers_ReportsExactlyThatField(string field, string leftValue, string rightValue)
    {
        var baseline = M("c1", new FileEntry("a.dll", "11", 1));
        var left = baseline with { Build = WithField(baseline.Build, field, leftValue) };
        var right = baseline with { Build = WithField(baseline.Build, field, rightValue) };

        var result = ManifestComparer.Compare(left, right);

        Assert.True(result.Reproducible);
        Assert.Equal(new FieldDifference(field, leftValue, rightValue), Assert.Single(result.Build));
    }

    [Fact]
    public void Compare_GitDirtyDiffers_UsesLowercaseJsonBooleans()
    {
        var baseline = M("c1", new FileEntry("a.dll", "11", 1));
        var left = baseline with { Build = baseline.Build with { GitDirty = false } };
        var right = baseline with { Build = baseline.Build with { GitDirty = true } };

        var result = ManifestComparer.Compare(left, right);

        Assert.Equal(new FieldDifference("gitDirty", "false", "true"), Assert.Single(result.Build));
    }

    [Fact]
    public void Compare_FieldPresentOnOneSideOnly_ReportsNullSide()
    {
        var baseline = M("c1", new FileEntry("a.dll", "11", 1));
        var left = baseline with { Build = baseline.Build with { GitTag = null } };
        var right = baseline with { Build = baseline.Build with { GitTag = "v1" } };

        var result = ManifestComparer.Compare(left, right);

        Assert.Equal(new FieldDifference("gitTag", null, "v1"), Assert.Single(result.Build));
    }

    [Fact]
    public void Compare_AssemblyCountsDiffer_AreReported()
    {
        var baseline = M("c1", new FileEntry("a.dll", "11", 1));
        var left = baseline with { Build = baseline.Build with { Assemblies = 3, DeterministicAssemblies = 3 } };
        var right = baseline with { Build = baseline.Build with { Assemblies = 4, DeterministicAssemblies = 2 } };

        var result = ManifestComparer.Compare(left, right);

        Assert.Equal(
            new[]
            {
                new FieldDifference("assemblies", "3", "4"),
                new FieldDifference("deterministicAssemblies", "3", "2"),
            },
            result.Build);
    }

    [Fact]
    public void Compare_SbomOnOneSideOnly_SbomDiffersTrue()
    {
        var baseline = M("c1", new FileEntry("a.dll", "11", 1));
        var left = baseline with { Sbom = new SbomReference("CycloneDX", "1.5", "bom.json", "aa") };

        var result = ManifestComparer.Compare(left, baseline);

        Assert.True(result.SbomDiffers);
    }

    [Fact]
    public void Compare_SameSbomDigestDifferentFileName_SbomDiffersFalse()
    {
        var baseline = M("c1", new FileEntry("a.dll", "11", 1));
        var left = baseline with { Sbom = new SbomReference("CycloneDX", "1.5", "a.json", "aa") };
        var right = baseline with { Sbom = new SbomReference("CycloneDX", "1.5", "b.json", "aa") };

        var result = ManifestComparer.Compare(left, right);

        Assert.False(result.SbomDiffers);
    }

    [Fact]
    public void Compare_BothWithoutSbom_SbomDiffersFalse()
    {
        var baseline = M("c1", new FileEntry("a.dll", "11", 1));

        var result = ManifestComparer.Compare(baseline, baseline);

        Assert.False(result.SbomDiffers);
    }

    [Fact]
    public void Compare_FileOnlyInRight_IsAdded_OnlyInLeft_IsRemoved()
    {
        var left = M("c1", new FileEntry("keep.dll", "11", 1), new FileEntry("old-b.dll", "22", 1), new FileEntry("old-a.dll", "33", 1));
        var right = M("c1", new FileEntry("keep.dll", "11", 1), new FileEntry("new-b.dll", "44", 1), new FileEntry("new-a.dll", "55", 1));

        var result = ManifestComparer.Compare(left, right);

        Assert.Equal(["new-a.dll", "new-b.dll"], result.Files.Added);
        Assert.Equal(["old-a.dll", "old-b.dll"], result.Files.Removed);
        Assert.Empty(result.Files.Modified);
        Assert.False(result.Reproducible);
    }

    [Fact]
    public void Compare_EmptyManifests_AreReproducible()
    {
        var result = ManifestComparer.Compare(M("c1"), M("c1"));

        Assert.True(result.Reproducible);
        Assert.Empty(result.Build);
    }

    [Theory]
    [InlineData(true, "left")]
    [InlineData(false, "right")]
    public void Compare_NullArgument_Throws(bool nullLeft, string paramName)
    {
        var manifest = M("c1");
        var ex = nullLeft
            ? Assert.Throws<ArgumentNullException>(() => ManifestComparer.Compare(null!, manifest))
            : Assert.Throws<ArgumentNullException>(() => ManifestComparer.Compare(manifest, null!));

        Assert.Equal(paramName, ex.ParamName);
    }

    [Fact]
    public void Compare_FieldOrder_IsStable()
    {
        var baseline = M("c1", new FileEntry("a.dll", "11", 1));
        var left = baseline with
        {
            Build = baseline.Build with { GitTag = "v1", GitDirty = false, TargetFramework = "net10.0", RuntimeIdentifier = "linux-x64", Assemblies = 3, DeterministicAssemblies = 3 },
        };
        var right = baseline with
        {
            Build = baseline.Build with { GitCommit = "c2", GitTag = "v2", GitDirty = true, SdkVersion = "10.0.101", TargetFramework = "net11.0", RuntimeIdentifier = "linux-arm64", Assemblies = 4, DeterministicAssemblies = 2 },
        };

        var result = ManifestComparer.Compare(left, right);

        Assert.Equal(
            ["gitCommit", "gitTag", "gitDirty", "sdkVersion", "targetFramework", "runtimeIdentifier", "assemblies", "deterministicAssemblies"],
            result.Build.Select(f => f.Field));
    }
}
