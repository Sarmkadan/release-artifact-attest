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
}
