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
    public void Scan_FileNameWithBackslash_KeepsBackslashInPath()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        dir.Write("a\\b.txt", "x");

        var entry = Assert.Single(new ArtifactScanner().Scan(dir.Path));

        Assert.Equal("a\\b.txt", entry.Path);
    }

    [Fact]
    public void Scan_BackslashNameNextToDirectory_NoCollision()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        dir.Write("a\\b.txt", "flat");
        dir.Write(Path.Combine("a", "b.txt"), "nested");

        var files = new ArtifactScanner().Scan(dir.Path);

        Assert.Equal(["a/b.txt", "a\\b.txt"], files.Select(f => f.Path));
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

    [UnixOnlyFact]
    public void Scan_Symlink_IsRecordedWithLinkTargetAndNoDigest()
    {
        using var dir = new TempDir();
        dir.Write("real.txt", "hello");
        File.CreateSymbolicLink(Path.Combine(dir.Path, "link.txt"), "real.txt");

        var files = new ArtifactScanner().Scan(dir.Path);

        Assert.Equal(["link.txt", "real.txt"], files.Select(f => f.Path));
        var link = files[0];
        Assert.Equal("real.txt", link.LinkTarget);
        Assert.Null(link.Sha256);
        Assert.Null(link.Size);
        Assert.Null(files[1].LinkTarget);
    }

    [Fact]
    public void HashFileWithSize_FileOpenForWriteByAnotherStream_StillHashes()
    {
        using var dir = new TempDir();
        var path = dir.Write("live.log", "");
        using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        writer.Write(new byte[10]);
        writer.Flush();

        var (sha256, size) = ArtifactScanner.HashFileWithSize(path);

        Assert.Equal(10, size);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(new byte[10])), sha256);
    }

    [Fact]
    public void HashFileWithSize_ReturnsBytesActuallyRead()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "big.bin");
        var content = new byte[3 * 1024 * 1024];
        Random.Shared.NextBytes(content);
        File.WriteAllBytes(path, content);

        var (sha256, size) = ArtifactScanner.HashFileWithSize(path);

        Assert.Equal(3 * 1024 * 1024, size);
        Assert.Equal(ArtifactScanner.HashFile(path), sha256);
    }

    [Fact]
    public void Scan_CancelledToken_ThrowsOperationCanceled()
    {
        using var dir = new TempDir();
        dir.Write("a.txt", "a");
        dir.Write("b.txt", "b");
        dir.Write("c.txt", "c");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => new ArtifactScanner().Scan(dir.Path, cts.Token));
    }

    [UnixOnlyFact]
    public void Scan_DanglingSymlink_IsRecordedWithoutFollowing()
    {
        using var dir = new TempDir();
        File.CreateSymbolicLink(Path.Combine(dir.Path, "gone.txt"), "missing.txt");

        var entry = Assert.Single(new ArtifactScanner().Scan(dir.Path));

        Assert.Equal("gone.txt", entry.Path);
        Assert.Equal("missing.txt", entry.LinkTarget);
    }

    [UnixOnlyFact]
    public void Scan_SymlinkToDirectory_IsNotTraversed()
    {
        using var dir = new TempDir();
        dir.Write(Path.Combine("sub", "f.txt"), "f");
        File.CreateSymbolicLink(Path.Combine(dir.Path, "alias"), "sub");

        var files = new ArtifactScanner().Scan(dir.Path);

        Assert.Equal(["alias", "sub/f.txt"], files.Select(f => f.Path));
        Assert.Equal("sub", files[0].LinkTarget);
    }

    [UnixOnlyFact]
    public void Scan_FollowSymlinks_HashesTargetContent()
    {
        using var dir = new TempDir();
        dir.Write("hello.txt", "hello");
        File.CreateSymbolicLink(Path.Combine(dir.Path, "link.txt"), "hello.txt");

        var link = new ArtifactScanner(followSymlinks: true).Scan(dir.Path).Single(f => f.Path == "link.txt");

        Assert.Equal("hello.txt", link.LinkTarget);
        Assert.Equal("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", link.Sha256);
        Assert.Equal(5, link.Size);
    }

    [UnixOnlyFact]
    public void Scan_FollowSymlinks_TargetOutsideRoot_Throws()
    {
        using var dir = new TempDir();
        dir.Write("secret.txt", "s");
        var root = dir.Sub("root");
        File.CreateSymbolicLink(Path.Combine(root, "leak.txt"), Path.Combine("..", "secret.txt"));

        var ex = Assert.Throws<InvalidDataException>(() => new ArtifactScanner(followSymlinks: true).Scan(root));

        Assert.Contains("leak.txt", ex.Message);
        Assert.Contains("outside the release root", ex.Message);
    }

    [UnixOnlyFact]
    public void Scan_FollowSymlinks_OutsideRootViaIntermediateDirectoryLink_Throws()
    {
        using var dir = new TempDir();
        dir.Write("outside/secret.txt", "s");
        var root = dir.Sub("root");
        File.CreateSymbolicLink(Path.Combine(root, "inner"), Path.Combine("..", "outside"));
        File.CreateSymbolicLink(Path.Combine(root, "leak.txt"), Path.Combine("inner", "secret.txt"));

        Assert.Throws<InvalidDataException>(() => new ArtifactScanner(followSymlinks: true).Scan(root));
    }

    [UnixOnlyFact]
    public void Scan_FollowSymlinks_DanglingSymlink_Throws()
    {
        using var dir = new TempDir();
        File.CreateSymbolicLink(Path.Combine(dir.Path, "gone.txt"), "missing.txt");

        var ex = Assert.Throws<InvalidDataException>(() => new ArtifactScanner(followSymlinks: true).Scan(dir.Path));

        Assert.Contains("does not exist", ex.Message);
    }

    [UnixOnlyFact]
    public void Scan_WithoutFollow_OutsideRootSymlink_IsRecorded()
    {
        using var dir = new TempDir();
        dir.Write("secret.txt", "s");
        var root = dir.Sub("root");
        File.CreateSymbolicLink(Path.Combine(root, "leak.txt"), Path.Combine("..", "secret.txt"));

        var entry = Assert.Single(new ArtifactScanner().Scan(root));

        Assert.Equal(Path.Combine("..", "secret.txt"), entry.LinkTarget);
    }
}
