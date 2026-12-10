namespace ReleaseArtifactAttest.Tests;

public class CliTests
{
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var cli = new AttestCli(o, e, new FakeGitProvider(Fixtures.Git), new FixedTimeProvider(DateTimeOffset.UnixEpoch), () => "10.0.100");
        return (cli.Run(args), o.ToString(), e.ToString());
    }

    [Theory]
    [InlineData("ed25519")]
    [InlineData("ecdsa-p256")]
    public void EndToEnd_KeygenCreateVerify_Succeeds(string alg)
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");

        Assert.Equal(0, Run("keygen", "--alg", alg, "-o", key).Code);
        Assert.Equal(0, Run("create", publish, "--key", key + ".pem", "-o", manifest).Code);
        var verify = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub");

        Assert.Equal(0, verify.Code);
        Assert.Contains("signature: Valid", verify.Out);
    }

    [Fact]
    public void Verify_ModifiedDeployment_ExitsOneAndListsChanges()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(publish, "release.manifest.json");
        Run("keygen", "-o", key);
        Run("create", publish, "--key", key + ".pem", "-o", manifest);
        File.AppendAllText(Path.Combine(publish, "appsettings.json"), " ");
        File.WriteAllText(Path.Combine(publish, "backdoor.dll"), "x");

        var (code, output, _) = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub");

        Assert.Equal(1, code);
        Assert.Contains("added:    backdoor.dll", output);
        Assert.Contains("modified: appsettings.json", output);
        Assert.DoesNotContain("release.manifest.json", output);
    }

    [Fact]
    public void Keygen_ExistingFiles_RefusesWithoutForce()
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");
        Run("keygen", "-o", key);
        var before = File.ReadAllText(key + ".pem");

        var (code, _, err) = Run("keygen", "-o", key);

        Assert.Equal(2, code);
        Assert.Contains("--force", err);
        Assert.Equal(before, File.ReadAllText(key + ".pem"));
        Assert.Equal(0, Run("keygen", "-o", key, "--force").Code);
    }

    [Fact]
    public void Keygen_PrivateKey_IsOwnerOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");
        Run("keygen", "-o", key);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(key + ".pem"));
    }

    [Fact]
    public void Keygen_LeavesOnlyPemAndPub()
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");

        Assert.Equal(0, Run("keygen", "-o", key).Code);

        var names = Directory.GetFileSystemEntries(dir.Path).Select(p => Path.GetFileName(p)!).Order().ToArray();
        Assert.Equal(["k.pem", "k.pub"], names);
    }

    [Fact]
    public void Keygen_ForceOverWorldReadableFile_ResultIsOwnerOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");
        File.WriteAllText(key + ".pem", "old");
        File.WriteAllText(key + ".pub", "old");
        File.SetUnixFileMode(key + ".pem", UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        Assert.Equal(0, Run("keygen", "-o", key, "--force").Code);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(key + ".pem"));
        Assert.NotEqual("old", File.ReadAllText(key + ".pem"));
        Assert.NotEqual("old", File.ReadAllText(key + ".pub"));
    }

    [Fact]
    public void Keygen_PublicPathIsDirectory_ExitsTwoAndLeavesNoPrivateKey()
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");
        Directory.CreateDirectory(key + ".pub");

        var (code, _, _) = Run("keygen", "-o", key);

        Assert.Equal(2, code);
        Assert.False(File.Exists(key + ".pem"));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void Compare_TwoBuilds_ReportsReproducibility()
    {
        using var dir = new TempDir();
        var a = dir.Sub("a");
        var b = dir.Sub("b");
        Fixtures.PopulatePublish(dir, "a");
        Fixtures.PopulatePublish(dir, "b");
        var key = Path.Combine(dir.Path, "k");
        Run("keygen", "-o", key);
        Run("create", a, "--key", key + ".pem", "-o", Path.Combine(dir.Path, "a.json"));
        Run("create", b, "--key", key + ".pem", "-o", Path.Combine(dir.Path, "b.json"));

        Assert.Equal(0, Run("compare", Path.Combine(dir.Path, "a.json"), Path.Combine(dir.Path, "b.json")).Code);

        File.WriteAllText(Path.Combine(b, "appsettings.json"), "{}");
        Run("create", b, "--key", key + ".pem", "-o", Path.Combine(dir.Path, "b.json"));
        var (code, output, _) = Run("compare", Path.Combine(dir.Path, "a.json"), Path.Combine(dir.Path, "b.json"));

        Assert.Equal(1, code);
        Assert.Contains("NOT REPRODUCIBLE", output);
    }

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("create")]
    [InlineData("verify", "dir")]
    [InlineData("compare", "only-one")]
    [InlineData("keygen", "--alg", "rsa")]
    [InlineData("keygen", "-o")]
    public void Run_BadUsage_ExitsTwo(params string[] args)
    {
        Assert.Equal(2, Run(args).Code);
    }
}
