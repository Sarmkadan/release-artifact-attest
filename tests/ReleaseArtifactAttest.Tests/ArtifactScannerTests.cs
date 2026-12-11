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

    [Fact]
    public void Scan_DotFile_IsIncluded()
    {
        using var dir = new TempDir();
        dir.Write(".env", "SECRET=1");

        var entry = Assert.Single(new ArtifactScanner().Scan(dir.Path));

        Assert.Equal(".env", entry.Path);
        Assert.Equal(8, entry.Size);
    }

    [Fact]
    public void Scan_HiddenAttributeFile_IsIncluded()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        var path = dir.Write("hidden.dll", "x");
        File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.System);

        var entry = Assert.Single(new ArtifactScanner().Scan(dir.Path));

        Assert.Equal("hidden.dll", entry.Path);
        Assert.Equal(1, entry.Size);
    }

    [Fact]
    public void Scan_ZeroByteFile_HasEmptyDigestAndZeroSize()
    {
        using var dir = new TempDir();
        dir.Write("empty.bin", "");

        var entry = Assert.Single(new ArtifactScanner().Scan(dir.Path));

        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", entry.Sha256);
        Assert.Equal(0, entry.Size);
    }

    [Fact]
    public void Scan_FileNamesWithSpacesAndUnicode_AreListedVerbatim()
    {
        using var dir = new TempDir();
        var names = new[]
        {
            "my file.txt",
            "crème brûlée.json",
            Path.Combine("日本語", "テスト.txt"),
            "\U0001F389 party.txt",
        };
        foreach (var name in names)
        {
            dir.Write(name, "x");
        }

        var files = new ArtifactScanner().Scan(dir.Path);

        Assert.Equal(
            [
                "crème brûlée.json",
                "my file.txt",
                "日本語/テスト.txt",
                "\U0001F389 party.txt",
            ],
            files.Select(f => f.Path));
    }

    [Fact]
    public void Scan_DeeplyNestedDirectories_ReturnsForwardSlashPath()
    {
        using var dir = new TempDir();
        var levels = Enumerable.Repeat("d", 30).ToArray();
        dir.Write(Path.Combine([.. levels, "deep.txt"]), "deep");

        var entry = Assert.Single(new ArtifactScanner().Scan(dir.Path));

        Assert.Equal(string.Join('/', levels) + "/deep.txt", entry.Path);
    }

    [Fact]
    public void Scan_EmptySubdirectoriesOnly_ReturnsEmptyList()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, "a", "b"));
        Directory.CreateDirectory(Path.Combine(dir.Path, "c"));

        Assert.Empty(new ArtifactScanner().Scan(dir.Path));
    }

    [Fact]
    public void Scan_ExcludedNameMatchesAtAnyDepth()
    {
        using var dir = new TempDir();
        dir.Write("appsettings.json", "{}");
        dir.Write(Path.Combine("a", "b", "appsettings.json"), "{}");
        dir.Write("keep.json", "{}");

        var files = new ArtifactScanner(["appsettings.json"]).Scan(dir.Path);

        Assert.Equal(["keep.json"], files.Select(f => f.Path));
    }

    [Fact]
    public void Scan_RootGivenWithTrailingSeparatorAndRelativeSegments_SameResult()
    {
        using var dir = new TempDir();
        dir.Write("a.txt", "a");
        dir.Write(Path.Combine("sub", "b.txt"), "b");
        var name = Path.GetFileName(dir.Path);
        var expected = new ArtifactScanner().Scan(dir.Path).Select(f => (f.Path, f.Sha256, f.Size)).ToArray();

        var trailing = dir.Path + Path.DirectorySeparatorChar;
        var relativeSegments = Path.Combine(dir.Path, "..", name);

        Assert.Equal(expected, new ArtifactScanner().Scan(trailing).Select(f => (f.Path, f.Sha256, f.Size)));
        Assert.Equal(expected, new ArtifactScanner().Scan(relativeSegments).Select(f => (f.Path, f.Sha256, f.Size)));
    }

    [Fact]
    [Trait("Category", "Perf")]
    public void Scan_LargeFile_StreamsWithoutLoadingIntoMemory()
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        using var dir = new TempDir();
        const long size = 64L * 1024 * 1024;
        var path = Path.Combine(dir.Path, "big.bin");
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        {
            stream.SetLength(size);
        }

        var zeros = new byte[1024 * 1024];
        using var expectedHash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        for (var i = 0; i < 64; i++)
        {
            expectedHash.AppendData(zeros);
        }
        var expected = Convert.ToHexStringLower(expectedHash.GetHashAndReset());

        var entry = Assert.Single(new ArtifactScanner().Scan(dir.Path));

        Assert.Equal(expected, entry.Sha256);
        Assert.Equal(size, entry.Size);
        Assert.Equal("3b6a07d0d404fab4e23b6d34bc6696a6a312dd92821332385e5af7c01c421351", expected);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"Took {timer.Elapsed}.");
    }
}
