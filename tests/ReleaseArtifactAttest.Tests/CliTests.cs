namespace ReleaseArtifactAttest.Tests;

[Collection("ProcessEnvironment")]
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
    public void Create_EmptyDirectory_ExitsTwoAndWritesNoManifest()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);

        var result = Run("create", publish, "--key", key + ".pem", "-o", manifest);

        Assert.Equal(2, result.Code);
        Assert.Contains("--allow-empty", result.Err);
        Assert.False(File.Exists(manifest));
    }

    [Fact]
    public void Verify_EmptyManifestEmptyDirectory_ExitsOne()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);
        Assert.Equal(0, Run("create", publish, "--key", key + ".pem", "-o", manifest, "--allow-empty").Code);

        var verify = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub");

        Assert.Equal(1, verify.Code);
        Assert.Contains("FAILED: manifest lists no files", verify.Out);
        Assert.DoesNotContain("OK:", verify.Out);
    }

    [Fact]
    public void Verify_EmptyManifestWithAllowEmpty_ExitsZero()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);
        Assert.Equal(0, Run("create", publish, "--key", key + ".pem", "-o", manifest, "--allow-empty").Code);

        var verify = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub", "--allow-empty");

        Assert.Equal(0, verify.Code);
        Assert.Contains("OK: deployment matches the signed manifest", verify.Out);
    }

    [Fact]
    public void Create_IgnoreUntracked_PassesOptionsWithOutputsExcluded()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        var git = new FakeGitProvider(Fixtures.Git);
        var cli = new AttestCli(new StringWriter(), new StringWriter(), git, new FixedTimeProvider(DateTimeOffset.UnixEpoch), () => "10.0.100");
        Assert.Equal(0, cli.Run(["keygen", "-o", key]));

        var code = cli.Run(["create", publish, "--key", key + ".pem", "-o", manifest, "--ignore-untracked"]);

        Assert.Equal(0, code);
        Assert.NotNull(git.LastOptions);
        Assert.True(git.LastOptions.IgnoreUntracked);
        Assert.Equal([Path.GetFullPath(publish), Path.GetFullPath(manifest)], git.LastOptions.ExcludePaths);
    }

    [Fact]
    public void Create_WithoutIgnoreUntracked_KeepsDefaultGitOptions()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        var git = new FakeGitProvider(Fixtures.Git);
        var cli = new AttestCli(new StringWriter(), new StringWriter(), git, new FixedTimeProvider(DateTimeOffset.UnixEpoch), () => "10.0.100");
        Assert.Equal(0, cli.Run(["keygen", "-o", key]));

        Assert.Equal(0, cli.Run(["create", publish, "--key", key + ".pem", "-o", manifest]));

        Assert.NotNull(git.LastOptions);
        Assert.False(git.LastOptions.IgnoreUntracked);
        Assert.Null(git.LastOptions.ExcludePaths);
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
    public void Verify_AddedFileWithNewlineInName_CannotForgeResultLine()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(publish, "release.manifest.json");
        Run("keygen", "-o", key);
        Run("create", publish, "--key", key + ".pem", "-o", manifest);
        File.WriteAllText(Path.Combine(publish, "evil\nOK: deployment matches the signed manifest"), "x");

        var (code, output, _) = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub");

        Assert.Equal(1, code);
        Assert.Contains("added:    evil\\u000AOK:", output);
        Assert.All(output.Split('\n'), line => Assert.False(line.StartsWith("OK:", StringComparison.Ordinal)));
    }

    [Fact]
    public void Create_Cancelled_Returns130AndWritesNoManifest()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Run("keygen", "-o", key);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var o = new StringWriter();
        var e = new StringWriter();
        var cli = new AttestCli(o, e, new FakeGitProvider(Fixtures.Git), new FixedTimeProvider(DateTimeOffset.UnixEpoch), () => "10.0.100");

        var code = cli.Run(["create", publish, "--key", key + ".pem", "-o", manifest], cts.Token);

        Assert.Equal(130, code);
        Assert.Contains("error: cancelled", e.ToString());
        Assert.False(File.Exists(manifest));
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

    [Fact]
    public void Create_MisspelledOption_ExitsTwoWithSuggestion()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");

        var (code, _, err) = Run("create", publish, "--key", Path.Combine(dir.Path, "k.pem"), "--sorce", "x", "-o", manifest);

        Assert.Equal(2, code);
        Assert.Contains("Unknown option --sorce", err);
        Assert.Contains("Did you mean --source?", err);
        Assert.False(File.Exists(manifest));
    }

    [Fact]
    public void Create_CorruptedKeyBase64_ExitsTwoWithError()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);
        var lines = File.ReadAllLines(key + ".pem");
        lines[1] = "!" + lines[1];
        File.WriteAllLines(key + ".pem", lines);

        var (code, _, err) = Run("create", publish, "--key", key + ".pem", "-o", manifest);

        Assert.Equal(2, code);
        Assert.StartsWith("error:", err);
        Assert.False(File.Exists(manifest));
    }

    [Fact]
    public void Verify_UnknownOption_ExitsTwoWithoutSuggestion()
    {
        using var dir = new TempDir();

        var (code, _, err) = Run("verify", dir.Path, "--frobnicate", "x");

        Assert.Equal(2, code);
        Assert.Contains("Unknown option --frobnicate for 'verify'", err);
        Assert.DoesNotContain("Did you mean", err);
    }

    [Fact]
    public void Keygen_OptionFromOtherCommand_ExitsTwo()
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");

        var (code, _, err) = Run("keygen", "-o", key, "--manifest", "m.json");

        Assert.Equal(2, code);
        Assert.Contains("Unknown option --manifest for 'keygen'", err);
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public void Compare_UnknownOption_ExitsTwo()
    {
        var (code, _, err) = Run("compare", "a.json", "b.json", "--frobnicate", "x");

        Assert.Equal(2, code);
        Assert.Contains("Unknown option --frobnicate for 'compare'", err);
    }

    [Fact]
    public void Verify_JsonFlag_IsStillAccepted()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);
        Assert.Equal(0, Run("create", publish, "--key", key + ".pem", "-o", manifest).Code);

        var verify = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub", "--json");

        Assert.Equal(0, verify.Code);
        Assert.Contains("signature: Valid", verify.Out);
    }

    [Fact]
    public void Create_GitProviderThrowsInvalidOperation_ExitsSeventyWithoutStackTrace()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        Run("keygen", "-o", key);
        var o = new StringWriter();
        var e = new StringWriter();
        var cli = new AttestCli(o, e, new ThrowingGitProvider(), new FixedTimeProvider(DateTimeOffset.UnixEpoch), () => "10.0.100");

        var code = cli.Run(["create", publish, "--key", key + ".pem", "-o", Path.Combine(dir.Path, "release.manifest.json")]);

        Assert.Equal(70, code);
        Assert.StartsWith("error: internal error: InvalidOperationException", e.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(" at ReleaseArtifactAttest", e.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Create_GitProviderThrows_AttestDebugSet_PrintsStackTrace()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        Run("keygen", "-o", key);
        var o = new StringWriter();
        var e = new StringWriter();
        var cli = new AttestCli(o, e, new ThrowingGitProvider(), new FixedTimeProvider(DateTimeOffset.UnixEpoch), () => "10.0.100");
        var previous = Environment.GetEnvironmentVariable("ATTEST_DEBUG");
        try
        {
            Environment.SetEnvironmentVariable("ATTEST_DEBUG", "1");

            var code = cli.Run(["create", publish, "--key", key + ".pem", "-o", Path.Combine(dir.Path, "release.manifest.json")]);

            Assert.Equal(70, code);
            Assert.StartsWith("error: internal error: InvalidOperationException", e.ToString(), StringComparison.Ordinal);
            Assert.Contains(" at ReleaseArtifactAttest", e.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ATTEST_DEBUG", previous);
        }
    }

    [Fact]
    public void Run_ExpectedErrors_StillExitTwo()
    {
        var usage = Run("compare", "only-one.json");
        var badAlg = Run("keygen", "--alg", "rsa");
        var missingManifest = Run("verify", "dir", "--manifest", "missing.json", "--pub", "missing.pub");

        Assert.Equal(2, usage.Code);
        Assert.Equal(2, badAlg.Code);
        Assert.Equal(2, missingManifest.Code);
        Assert.DoesNotContain("internal error", usage.Err, StringComparison.Ordinal);
        Assert.DoesNotContain("internal error", badAlg.Err, StringComparison.Ordinal);
        Assert.DoesNotContain("internal error", missingManifest.Err, StringComparison.Ordinal);
    }

    private sealed class ThrowingGitProvider : IGitProvider
    {
        public GitInfo Read(string workingDirectory) => throw new InvalidOperationException("simulated git failure");
    }
}
