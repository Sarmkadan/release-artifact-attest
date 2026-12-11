using System.Text;

namespace ReleaseArtifactAttest.Tests;

[Collection("ProcessEnvironment")]
public class SbomCliTests
{
    private const string ValidSbom = """{"bomFormat":"CycloneDX","specVersion":"1.5"}""";

    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var cli = new AttestCli(o, e, new FakeGitProvider(Fixtures.Git), new FixedTimeProvider(DateTimeOffset.UnixEpoch), () => "10.0.100");
        return (cli.Run(args), o.ToString(), e.ToString());
    }

    [Fact]
    public void Create_WithSbom_ManifestRecordsFormatSpecVersionFileNameAndDigest()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = dir.Write("bom.json", ValidSbom);
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);

        var result = Run("create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom);

        Assert.Equal(0, result.Code);
        var loaded = ManifestSerializer.Load(manifest);
        Assert.NotNull(loaded.Sbom);
        Assert.Equal("CycloneDX", loaded.Sbom.Format);
        Assert.Equal("bom.json", loaded.Sbom.FileName);
        Assert.Equal("1.5", loaded.Sbom.SpecVersion);
        Assert.Equal(ArtifactScanner.HashFile(sbom), loaded.Sbom.Sha256);
    }

    [Fact]
    public void Create_SbomInsidePublishDir_IsAlsoListedInFiles()
    {
        // Documents current behaviour: the SBOM is a publish file like any other, so it is hashed twice,
        // once as a file entry and once as the SBOM reference.
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = dir.Write("publish/bom.json", ValidSbom);
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);

        var result = Run("create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom);

        Assert.Equal(0, result.Code);
        var loaded = ManifestSerializer.Load(manifest);
        var entry = Assert.Single(loaded.Files, f => f.Path == "bom.json");
        Assert.Equal(ArtifactScanner.HashFile(sbom), entry.Sha256);
        Assert.Equal(ArtifactScanner.HashFile(sbom), loaded.Sbom!.Sha256);
    }

    [Fact]
    public void Create_SbomMissing_ExitsTwoWithMessage()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = Path.Combine(dir.Path, "missing.json");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);

        var result = Run("create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom);

        Assert.Equal(2, result.Code);
        Assert.Contains("error: SBOM file not found", result.Err);
        Assert.False(File.Exists(manifest));
    }

    [Fact]
    public void Create_SbomNotCycloneDx_ExitsTwo()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = dir.Write("bom.json", """{"bomFormat":"SPDX","specVersion":"2.3"}""");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);

        var result = Run("create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom);

        Assert.Equal(2, result.Code);
        Assert.Contains("not a CycloneDX JSON SBOM", result.Err);
        Assert.False(File.Exists(manifest));
    }

    [Fact]
    public void Create_SbomEmptyFile_ExitsTwoNotCrash()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = dir.Write("bom.json", string.Empty);
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);

        var result = Run("create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom);

        Assert.Equal(2, result.Code);
        Assert.Contains("error: ", result.Err);
        Assert.DoesNotContain("internal error", result.Err);
        Assert.False(File.Exists(manifest));
    }

    [Fact]
    public void Create_SbomWithUtf8Bom_IsAccepted()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = Path.Combine(dir.Path, "bom.json");
        ReadOnlySpan<byte> utf8Bom = [0xEF, 0xBB, 0xBF];
        File.WriteAllBytes(sbom, [.. utf8Bom, .. Encoding.UTF8.GetBytes(ValidSbom)]);
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);

        var result = Run("create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom);

        Assert.Equal(0, result.Code);
        var loaded = ManifestSerializer.Load(manifest);
        Assert.Equal("1.5", loaded.Sbom!.SpecVersion);
        // The digest covers the raw bytes, BOM included, so verification reads the same bytes.
        Assert.Equal(ArtifactScanner.HashFile(sbom), loaded.Sbom.Sha256);
        Assert.Equal(0, Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub", "--sbom", sbom).Code);
    }

    [Fact]
    public void Verify_MatchingSbom_Ok()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = dir.Write("bom.json", ValidSbom);
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);
        Assert.Equal(0, Run("create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom).Code);

        var verify = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub", "--sbom", sbom);

        Assert.Equal(0, verify.Code);
        Assert.Contains("OK: deployment matches the signed manifest", verify.Out);
        Assert.DoesNotContain("sbom:", verify.Out);
    }

    [Fact]
    public void Verify_SbomEditedAfterCreate_ExitsOneWithDigestMessage()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = dir.Write("bom.json", ValidSbom);
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);
        Assert.Equal(0, Run("create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom).Code);
        File.WriteAllText(sbom, """{"bomFormat":"CycloneDX","specVersion":"1.5","components":[]}""");

        var verify = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub", "--sbom", sbom);

        Assert.Equal(1, verify.Code);
        Assert.Contains("signature: Valid", verify.Out);
        Assert.Contains("sbom: SBOM digest does not match the manifest", verify.Out);
        Assert.Contains("FAILED: deployment does not match the signed manifest", verify.Out);
    }

    [Fact]
    public void Verify_SbomFlagButManifestHasNone_ExitsOneWithMessage()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = dir.Write("bom.json", ValidSbom);
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);
        Assert.Equal(0, Run("create", publish, "--key", key + ".pem", "-o", manifest).Code);

        var verify = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub", "--sbom", sbom);

        Assert.Equal(1, verify.Code);
        Assert.Contains("sbom: manifest does not reference an SBOM", verify.Out);
        Assert.Contains("FAILED: deployment does not match the signed manifest", verify.Out);
    }

    [Fact]
    public void Verify_SbomPathMissing_ExitsOneNotTwo()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = dir.Write("bom.json", ValidSbom);
        var missing = Path.Combine(dir.Path, "gone.json");
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);
        Assert.Equal(0, Run("create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom).Code);

        var verify = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub", "--sbom", missing);

        // Current behaviour: a missing --sbom file is a verification failure (exit 1), not a usage error (exit 2).
        Assert.Equal(1, verify.Code);
        Assert.Contains($"sbom: SBOM file not found: {missing}", verify.Out);
        Assert.Empty(verify.Err);
    }

    [Fact]
    public void Verify_NoSbomFlag_IgnoresSbomEntirely()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = dir.Write("bom.json", ValidSbom);
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);
        Assert.Equal(0, Run("create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom).Code);
        File.WriteAllText(sbom, "tampered");

        var verify = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub");

        Assert.Equal(0, verify.Code);
        Assert.Contains("signature: Valid", verify.Out);
        Assert.DoesNotContain("sbom:", verify.Out);
    }

    [Fact]
    public void Verify_SbomDigestEditedInManifest_SignatureInvalid()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = dir.Write("bom.json", ValidSbom);
        var key = Path.Combine(dir.Path, "k");
        var manifest = Path.Combine(dir.Path, "release.manifest.json");
        Assert.Equal(0, Run("keygen", "-o", key).Code);
        Assert.Equal(0, Run("create", publish, "--key", key + ".pem", "-o", manifest, "--sbom", sbom).Code);
        var digest = ArtifactScanner.HashFile(sbom);
        var forged = (digest[0] == 'a' ? "b" : "a") + digest[1..];
        var json = File.ReadAllText(manifest);
        Assert.Contains(digest, json);
        File.WriteAllText(manifest, json.Replace(digest, forged));

        var verify = Run("verify", publish, "--manifest", manifest, "--pub", key + ".pub");

        Assert.Equal(1, verify.Code);
        Assert.Contains("signature: Invalid", verify.Out);
    }
}
