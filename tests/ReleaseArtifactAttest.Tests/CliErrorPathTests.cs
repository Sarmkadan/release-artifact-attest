using System.Text.Json.Nodes;

namespace ReleaseArtifactAttest.Tests;

public class CliErrorPathTests
{
    private const string SbomJson = """{"bomFormat":"CycloneDX","specVersion":"1.6"}""";

    /// <summary>
    /// Runs one command. Pass <c>null</c> for <paramref name="git"/> to use the standard fake repository state.
    /// </summary>
    private static (int Code, string Out, string Err) Run(IGitProvider? git, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var cli = new AttestCli(o, e, git ?? new FakeGitProvider(Fixtures.Git), new FixedTimeProvider(DateTimeOffset.UnixEpoch), () => "10.0.100");
        return (cli.Run(args), o.ToString(), e.ToString());
    }

    /// <summary>
    /// Generates an ed25519 key pair as <c>k.pem</c>/<c>k.pub</c>, populates <c>publish</c> and creates
    /// <c>release.manifest.json</c> beside the publish directory.
    /// </summary>
    private static (string Publish, string Key, string Manifest) KeygenAndCreate(TempDir dir)
    {
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run(null, "keygen", "-o", key).Code);
        Assert.Equal(0, Run(null, "create", publish, "--key", key + ".pem", "-o", manifest).Code);
        return (publish, key, manifest);
    }

    [Fact]
    public void NoArguments_PrintsUsageToStdoutAndExitsTwo()
    {
        var result = Run(null);

        Assert.Equal(2, result.Code);
        Assert.Contains("usage:", result.Out);
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("help")]
    public void Help_ExitsZeroAndPrintsUsage(string flag)
    {
        var result = Run(null, flag);

        Assert.Equal(0, result.Code);
        Assert.Contains("usage:", result.Out);
    }

    [Fact]
    public void Version_ExitsZeroAndMentionsManifestFormat()
    {
        var result = Run(null, "--version");

        Assert.Equal(0, result.Code);
        Assert.Contains("manifest format 1", result.Out);
    }

    [Fact]
    public void UnknownCommand_WritesErrorAndUsageToStderr()
    {
        var result = Run(null, "frobnicate");

        Assert.Equal(2, result.Code);
        Assert.Contains("unknown command 'frobnicate'", result.Err);
        Assert.Contains("usage:", result.Err);
        Assert.Empty(result.Out);
    }

    [Fact]
    public void Create_MissingKeyFile_ExitsTwoAndWritesNoManifest()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");

        var (code, _, err) = Run(null, "create", publish, "--key", Path.Combine(dir.Path, "missing.pem"), "-o", manifest);

        Assert.Equal(2, code);
        Assert.StartsWith("error:", err);
        Assert.False(File.Exists(manifest));
    }

    [Fact]
    public void Create_MissingPublishDirectory_ExitsTwoWithDirectoryNotFound()
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run(null, "keygen", "-o", key).Code);

        var (code, _, err) = Run(null, "create", Path.Combine(dir.Path, "nope"), "--key", key + ".pem", "-o", manifest);

        Assert.Equal(2, code);
        Assert.Contains("Directory not found", err);
        Assert.False(File.Exists(manifest));
    }

    [Fact]
    public void Create_PublicKeyPassedAsKey_ExitsTwo()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run(null, "keygen", "-o", key).Code);

        var (code, _, err) = Run(null, "create", publish, "--key", key + ".pub", "-o", manifest);

        Assert.Equal(2, code);
        Assert.Contains("PRIVATE KEY", err);
        Assert.False(File.Exists(manifest));
    }

    [Fact]
    public void Create_DirtyTree_WarnsOnStderrButSucceeds()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run(null, "keygen", "-o", key).Code);

        var (code, _, err) = Run(new FakeGitProvider(new GitInfo("abc", null, true)), "create", publish, "--key", key + ".pem", "-o", manifest);

        Assert.Equal(0, code);
        Assert.Contains("warning: git working tree is dirty", err);
    }

    [Fact]
    public void Create_WithExclude_OmitsFileFromManifest()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run(null, "keygen", "-o", key).Code);

        var create = Run(null, "create", publish, "--key", key + ".pem", "-o", manifest, "--exclude", "appsettings.json");

        Assert.Equal(0, create.Code);
        var loaded = ManifestSerializer.Load(manifest);
        Assert.Equal(3, loaded.Files.Count);
        Assert.DoesNotContain(loaded.Files, f => f.Path == "appsettings.json");

        var verify = Run(null, "verify", publish, "--manifest", manifest, "--pub", key + ".pub", "--exclude", "appsettings.json");
        Assert.Equal(0, verify.Code);
    }

    [Fact]
    public void Create_ManifestInsidePublishDir_RecreateAndVerify_ManifestNeverListed()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(publish, "release.manifest.json");
        Assert.Equal(0, Run(null, "keygen", "-o", key).Code);
        Assert.Equal(0, Run(null, "create", publish, "--key", key + ".pem", "-o", manifest).Code);

        var recreate = Run(null, "create", publish, "--key", key + ".pem", "-o", manifest);
        var verify = Run(null, "verify", publish, "--manifest", manifest, "--pub", key + ".pub");

        Assert.Equal(0, recreate.Code);
        Assert.Equal(0, verify.Code);
        Assert.DoesNotContain(ManifestSerializer.Load(manifest).Files, f => f.Path == "release.manifest.json");
    }

    [Fact]
    public void Verify_WrongPublicKey_ExitsOneWithKeyMismatch()
    {
        using var dir = new TempDir();
        var (publish, _, manifest) = KeygenAndCreate(dir);
        var other = Path.Combine(dir.Path, "other");
        Assert.Equal(0, Run(null, "keygen", "-o", other).Code);

        var (code, output, _) = Run(null, "verify", publish, "--manifest", manifest, "--pub", other + ".pub");

        Assert.Equal(1, code);
        Assert.Contains("signature: KeyMismatch", output);
        Assert.Contains("FAILED:", output);
    }

    [Fact]
    public void Verify_OtherAlgorithmKey_ExitsOneWithAlgorithmMismatch()
    {
        using var dir = new TempDir();
        var (publish, _, manifest) = KeygenAndCreate(dir);
        var other = Path.Combine(dir.Path, "ec");
        Assert.Equal(0, Run(null, "keygen", "--alg", "ecdsa-p256", "-o", other).Code);

        var (code, output, _) = Run(null, "verify", publish, "--manifest", manifest, "--pub", other + ".pub");

        Assert.Equal(1, code);
        Assert.Contains("signature: AlgorithmMismatch", output);
        Assert.Contains("FAILED:", output);
    }

    [Fact]
    public void Verify_EditedManifest_ExitsOneWithInvalid()
    {
        using var dir = new TempDir();
        var (publish, key, manifest) = KeygenAndCreate(dir);
        var text = File.ReadAllText(manifest);
        var edited = text.Replace(Fixtures.Git.Commit!, "ffffffffffffffffffffffffffffffffffffffff", StringComparison.Ordinal);
        Assert.NotEqual(text, edited);
        File.WriteAllText(manifest, edited);

        var (code, output, _) = Run(null, "verify", publish, "--manifest", manifest, "--pub", key + ".pub");

        Assert.Equal(1, code);
        Assert.Contains("signature: Invalid", output);
        Assert.Contains("FAILED:", output);
    }

    [Fact]
    public void Verify_SignatureRemoved_ExitsOneWithMissing()
    {
        using var dir = new TempDir();
        var (publish, key, manifest) = KeygenAndCreate(dir);
        var node = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
        node.Remove("signature");
        File.WriteAllText(manifest, node.ToJsonString());

        var (code, output, _) = Run(null, "verify", publish, "--manifest", manifest, "--pub", key + ".pub");

        Assert.Equal(1, code);
        Assert.Contains("signature: Missing", output);
        Assert.Contains("FAILED:", output);
    }

    [Fact]
    public void Verify_CorruptManifestJson_ExitsTwo()
    {
        using var dir = new TempDir();
        var (publish, key, manifest) = KeygenAndCreate(dir);
        File.WriteAllText(manifest, "{");

        var (code, _, err) = Run(null, "verify", publish, "--manifest", manifest, "--pub", key + ".pub");

        Assert.Equal(2, code);
        Assert.StartsWith("error:", err);
    }

    [Fact]
    public void Verify_MissingManifestFile_ExitsTwo()
    {
        using var dir = new TempDir();
        var (publish, key, _) = KeygenAndCreate(dir);

        var (code, _, err) = Run(null, "verify", publish, "--manifest", Path.Combine(dir.Path, "missing.json"), "--pub", key + ".pub");

        Assert.Equal(2, code);
        Assert.StartsWith("error:", err);
    }

    [Fact]
    public void Verify_SbomMatches_ExitsZero_ThenModifiedSbom_ExitsOne()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        var sbom = Path.Combine(dir.Path, "bom.json");
        File.WriteAllText(sbom, SbomJson);
        Assert.Equal(0, Run(null, "keygen", "-o", key).Code);
        Assert.Equal(0, Run(null, "create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom).Code);

        var matching = Run(null, "verify", publish, "--manifest", manifest, "--pub", key + ".pub", "--sbom", sbom);
        Assert.Equal(0, matching.Code);
        Assert.DoesNotContain("sbom:", matching.Out);

        File.WriteAllText(sbom, """{"bomFormat":"CycloneDX","specVersion":"1.6","components":[]}""");
        var modified = Run(null, "verify", publish, "--manifest", manifest, "--pub", key + ".pub", "--sbom", sbom);

        Assert.Equal(1, modified.Code);
        Assert.Contains("sbom: SBOM digest does not match the manifest", modified.Out);
    }

    [Fact]
    public void Verify_SbomGivenButManifestHasNone_ExitsOne()
    {
        using var dir = new TempDir();
        var (publish, key, manifest) = KeygenAndCreate(dir);
        var sbom = Path.Combine(dir.Path, "bom.json");
        File.WriteAllText(sbom, SbomJson);

        var (code, output, _) = Run(null, "verify", publish, "--manifest", manifest, "--pub", key + ".pub", "--sbom", sbom);

        Assert.Equal(1, code);
        Assert.Contains("sbom: manifest does not reference an SBOM", output);
    }

    [Fact]
    public void ShortAliases_K_M_O_Work()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var manifest = Path.Combine(dir.Path, "m.json");
        var key = Path.Combine(dir.Path, "k");
        Assert.Equal(0, Run(null, "keygen", "-o", key).Code);

        var create = Run(null, "create", publish, "-k", key + ".pem", "-o", manifest);
        var verify = Run(null, "verify", publish, "-m", manifest, "--pub", key + ".pub");

        Assert.Equal(0, create.Code);
        Assert.True(File.Exists(manifest));
        Assert.Equal(0, verify.Code);
    }

    [Fact]
    public void EqualsForm_Works()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "m.json");
        Assert.Equal(0, Run(null, "keygen", "-o", key).Code);

        var create = Run(null, "create", publish, $"--key={key}.pem", $"--output={manifest}");
        var verify = Run(null, "verify", publish, $"--manifest={manifest}", $"--pub={key}.pub");

        Assert.Equal(0, create.Code);
        Assert.True(File.Exists(manifest));
        Assert.Equal(0, verify.Code);
    }

    [Fact]
    public void Compare_MissingFile_ExitsTwo()
    {
        using var dir = new TempDir();
        var (_, _, manifest) = KeygenAndCreate(dir);

        var (code, _, err) = Run(null, "compare", manifest, Path.Combine(dir.Path, "missing.json"));

        Assert.Equal(2, code);
        Assert.StartsWith("error:", err);
    }

    [Fact]
    public void Compare_BuildFieldDifference_IsPrintedButStillReproducible()
    {
        using var dir = new TempDir();
        var a = dir.Sub("a");
        var b = dir.Sub("b");
        Fixtures.PopulatePublish(dir, "a");
        Fixtures.PopulatePublish(dir, "b");
        var key = Path.Combine(dir.Path, "k");
        var manifestA = Path.Combine(dir.Path, "a.json");
        var manifestB = Path.Combine(dir.Path, "b.json");
        Assert.Equal(0, Run(null, "keygen", "-o", key).Code);
        Assert.Equal(0, Run(new FakeGitProvider(new GitInfo("1111111111111111111111111111111111111111", "v1.2.3", false)), "create", a, "--key", key + ".pem", "-o", manifestA).Code);
        Assert.Equal(0, Run(new FakeGitProvider(new GitInfo("2222222222222222222222222222222222222222", "v1.2.3", false)), "create", b, "--key", key + ".pem", "-o", manifestB).Code);

        var (code, output, _) = Run(null, "compare", manifestA, manifestB);

        Assert.Equal(0, code);
        Assert.Contains("build.gitCommit:", output);
        Assert.Contains("REPRODUCIBLE: file sets are identical", output);
    }
}
