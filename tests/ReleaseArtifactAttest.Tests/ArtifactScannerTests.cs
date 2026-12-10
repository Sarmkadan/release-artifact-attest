namespace ReleaseArtifactAttest.Tests;

public class ArtifactScannerTests
{
    [Fact]
    public void Scan_NestedFiles_ReturnsSortedForwardSlashPaths()
    {
        using var dir = new TempDir();
        dir.Write("b.txt", "b");
        dir.Write(Path.Combine("sub", "deep", "a.txt"), "a");
        dir.Write("A.txt", "A");

        var files = new ArtifactScanner().Scan(dir.Path);

        Assert.Equal(["A.txt", "b.txt", "sub/deep/a.txt"], files.Select(f => f.Path));
    }

    [Fact]
    public void Scan_KnownContent_ComputesSha256AndSize()
    {
        using var dir = new TempDir();
        dir.Write("hello.txt", "hello");

        var entry = Assert.Single(new ArtifactScanner().Scan(dir.Path));

        Assert.Equal("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", entry.Sha256);
        Assert.Equal(5, entry.Size);
    }

    [Fact]
    public void Scan_EmptyDirectory_ReturnsEmpty()
    {
        using var dir = new TempDir();
        Assert.Empty(new ArtifactScanner().Scan(dir.Path));
    }

    [Fact]
    public void Scan_MissingDirectory_Throws()
    {
        Assert.Throws<DirectoryNotFoundException>(() => new ArtifactScanner().Scan(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
    }

    [Fact]
    public void Scan_ExcludedNameOrRelativePath_IsSkipped()
    {
        using var dir = new TempDir();
        dir.Write("keep.txt", "1");
        dir.Write("release.manifest.json", "{}");
        dir.Write(Path.Combine("logs", "x.log"), "x");

        var files = new ArtifactScanner(["release.manifest.json", "logs/x.log"]).Scan(dir.Path);

        Assert.Equal(["keep.txt"], files.Select(f => f.Path));
    }
}
