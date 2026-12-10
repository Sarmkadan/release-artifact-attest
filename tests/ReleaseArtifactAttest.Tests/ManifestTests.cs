namespace ReleaseArtifactAttest.Tests;

public class ManifestTests
{
    [Fact]
    public void Create_ProducesSignedManifestWithBuildContext()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir);
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);

        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, KeyFiles.LoadSigner(pair.PrivateKeyPem));

        Assert.Equal(4, manifest.Files.Count);
        Assert.Equal(Fixtures.Git.Commit, manifest.Build.GitCommit);
        Assert.Equal("v1.2.3", manifest.Build.GitTag);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), manifest.CreatedAt);
        Assert.Equal(pair.KeyId, manifest.Signature!.KeyId);
        Assert.Equal(SignatureStatus.Valid, new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).CheckSignature(manifest));
    }

    [Fact]
    public void SaveLoad_RoundTrip_PreservesSignatureValidity()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir, "publish");
        var pair = KeyFiles.Generate(SignatureAlgorithms.EcdsaP256);
        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = Path.Combine(dir.Path, "publish") }, KeyFiles.LoadSigner(pair.PrivateKeyPem));
        var path = Path.Combine(dir.Path, "m.json");

        ManifestSerializer.Save(manifest, path);
        var loaded = ManifestSerializer.Load(path);

        Assert.Equal(File.ReadAllText(path), ManifestSerializer.Serialize(loaded));
        Assert.Equal(SignatureStatus.Valid, new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).CheckSignature(loaded));
    }

    [Fact]
    public void Parse_UnsupportedFormatVersion_Throws()
    {
        var ex = Assert.Throws<InvalidDataException>(() => ManifestSerializer.Parse("""{"formatVersion":"99","build":{},"files":[]}"""));
        Assert.Contains("99", ex.Message);
    }

    [Fact]
    public void Parse_MissingFiles_Throws()
    {
        Assert.Throws<InvalidDataException>(() => ManifestSerializer.Parse("""{"formatVersion":"1","build":{}}"""));
    }

    [Fact]
    public void Parse_InvalidJson_ThrowsInvalidData()
    {
        Assert.Throws<InvalidDataException>(() => ManifestSerializer.Parse("{"));
    }

    [Fact]
    public void Create_WithCycloneDxSbom_EmbedsDigest()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir, "publish");
        var sbom = dir.Write("bom.json", """{"bomFormat":"CycloneDX","specVersion":"1.6","components":[]}""");
        var signer = KeyFiles.LoadSigner(KeyFiles.Generate(SignatureAlgorithms.Ed25519).PrivateKeyPem);

        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = Path.Combine(dir.Path, "publish"), SbomPath = sbom }, signer);

        Assert.NotNull(manifest.Sbom);
        Assert.Equal("1.6", manifest.Sbom.SpecVersion);
        Assert.Equal("bom.json", manifest.Sbom.FileName);
        Assert.Equal(ArtifactScanner.HashFile(sbom), manifest.Sbom.Sha256);
    }

    [Fact]
    public void ReadSbom_NotCycloneDx_Throws()
    {
        using var dir = new TempDir();
        var sbom = dir.Write("spdx.json", """{"spdxVersion":"SPDX-2.3"}""");
        Assert.Throws<InvalidDataException>(() => ManifestBuilder.ReadSbom(sbom));
    }
}
