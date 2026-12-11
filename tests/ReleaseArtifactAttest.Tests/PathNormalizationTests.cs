namespace ReleaseArtifactAttest.Tests;

public class PathNormalizationTests
{
    private const string Nfc = "caf\u00e9.txt";
    private const string Nfd = "cafe\u0301.txt";

    [Fact]
    public void NormalizePath_NfdName_ReturnsNfcWithForwardSlashes()
    {
        Assert.Equal(Nfc, ArtifactScanner.NormalizePath(Nfd));
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal("sub/" + Nfc, ArtifactScanner.NormalizePath("sub\\" + Nfd));
        }
    }

    [Fact]
    public void NormalizePath_BackslashOnPosix_IsKept()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal("a\\\\b", ArtifactScanner.NormalizePath("a\\\\b"));
    }

    [Fact]
    public void Compute_NfdManifestNameAgainstNfcOnDisk_IsEmpty()
    {
        var diff = FileDiff.Compute([new FileEntry(Nfd, "11", 1)], [new FileEntry(Nfc, "11", 1)]);

        Assert.True(diff.IsEmpty);
    }

    [Fact]
    public void Compute_NfdLinkTargetAgainstNfcLinkTarget_IsNotModified()
    {
        var diff = FileDiff.Compute(
            [new FileEntry("link", null, null, Nfd)],
            [new FileEntry("link", null, null, Nfc)]);

        Assert.True(diff.IsEmpty);
    }

    [Fact]
    public void Compute_SamePathInNfdAndNfc_Throws()
    {
        var entries = new[] { new FileEntry(Nfd, "11", 1), new FileEntry(Nfc, "22", 1) };

        var ex = Assert.Throws<InvalidDataException>(() => FileDiff.Compute(entries, entries[..1]));

        Assert.Contains("NFC", ex.Message);
    }

    [Fact]
    public void Compute_CaseOnlyRename_ReportedAsCaseRenameNotAddAndRemove()
    {
        var diff = FileDiff.Compute(
            [new FileEntry("Readme.md", "11", 1)],
            [new FileEntry("README.md", "11", 1)]);

        Assert.Empty(diff.Added);
        Assert.Empty(diff.Removed);
        Assert.Empty(diff.Modified);
        var rename = Assert.Single(diff.CaseRenamed);
        Assert.Equal(new CaseRename("Readme.md", "README.md"), rename);
        Assert.False(diff.IsEmpty);
    }

    [Fact]
    public void Compute_CaseRenameWithChangedContent_IsStillReportedAsCaseRename()
    {
        var diff = FileDiff.Compute(
            [new FileEntry("Readme.md", "11", 1)],
            [new FileEntry("README.md", "22", 2)]);

        Assert.Equal(new CaseRename("Readme.md", "README.md"), Assert.Single(diff.CaseRenamed));
        Assert.False(diff.IsEmpty);
    }

    [Fact]
    public void Compute_CaseRenameMixedWithRealAddAndRemove_ReportsEachSeparately()
    {
        var diff = FileDiff.Compute(
            [new FileEntry("Old.txt", "11", 1), new FileEntry("gone.txt", "22", 1)],
            [new FileEntry("old.TXT", "11", 1), new FileEntry("new.txt", "33", 1)]);

        Assert.Equal(["new.txt"], diff.Added);
        Assert.Equal(["gone.txt"], diff.Removed);
        Assert.Equal(new CaseRename("Old.txt", "old.TXT"), Assert.Single(diff.CaseRenamed));
    }

    [Fact]
    public void Compute_CaseOnlyPairInManifestButBothPresentOnDisk_IsNotRenamed()
    {
        var diff = FileDiff.Compute(
            [new FileEntry("a.txt", "11", 1), new FileEntry("A.txt", "22", 1)],
            [new FileEntry("a.txt", "11", 1), new FileEntry("A.txt", "22", 1)]);

        Assert.True(diff.IsEmpty);
    }

    [Fact]
    public void EnsureNoPathCollisions_CaseOnlyPaths_ThrowsWithFlagHint()
    {
        var files = new[] { new FileEntry("Lib.dll", "11", 1), new FileEntry("lib.dll", "22", 1) };

        var ex = Assert.Throws<InvalidDataException>(() => ManifestBuilder.EnsureNoPathCollisions(files, allowCaseCollisions: false));

        Assert.Contains("Lib.dll", ex.Message);
        Assert.Contains("lib.dll", ex.Message);
        Assert.Contains("--allow-case-collisions", ex.Message);
    }

    [Fact]
    public void EnsureNoPathCollisions_CaseOnlyPathsWithFlag_Passes()
    {
        var files = new[] { new FileEntry("Lib.dll", "11", 1), new FileEntry("lib.dll", "22", 1) };

        ManifestBuilder.EnsureNoPathCollisions(files, allowCaseCollisions: true);
    }

    [Fact]
    public void EnsureNoPathCollisions_DistinctPaths_Passes()
    {
        var files = new[] { new FileEntry("a.dll", "11", 1), new FileEntry("b.dll", "22", 1) };

        ManifestBuilder.EnsureNoPathCollisions(files, allowCaseCollisions: false);
    }

    [Fact]
    public void EnsureNoPathCollisions_ExactDuplicateEvenWithFlag_Throws()
    {
        var files = new[] { new FileEntry(Nfc, "11", 1), new FileEntry(Nfc, "22", 1) };

        Assert.Throws<InvalidDataException>(() => ManifestBuilder.EnsureNoPathCollisions(files, allowCaseCollisions: true));
    }

    [Fact]
    public void Verify_CaseOnlyRenameOnDisk_ReportedAsCaseRename()
    {
        using var dir = new TempDir();
        dir.Write("Readme.md", "hello");
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, KeyFiles.LoadSigner(pair.PrivateKeyPem));

        // Two steps so the rename also works on case-insensitive file systems.
        File.Move(Path.Combine(dir.Path, "Readme.md"), Path.Combine(dir.Path, "tmp-rename"));
        File.Move(Path.Combine(dir.Path, "tmp-rename"), Path.Combine(dir.Path, "README.md"));

        var result = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).Verify(manifest, dir.Path);

        Assert.False(result.Success);
        Assert.Empty(result.Files.Added);
        Assert.Empty(result.Files.Removed);
        Assert.Equal(new CaseRename("Readme.md", "README.md"), Assert.Single(result.Files.CaseRenamed));
    }
}
