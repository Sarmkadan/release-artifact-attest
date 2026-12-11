using System.Text;
using System.Text.Json.Nodes;

namespace ReleaseArtifactAttest.Tests;

public class ManifestTests
{
    /// <summary>
    /// Simulates a newer producer: adds an unknown top-level field, an unknown build field and an unknown file field,
    /// then signs the resulting canonical payload with <paramref name="signer"/>.
    /// </summary>
    private static JsonObject AddFieldsAndResign(ReleaseManifest manifest, ISigner signer)
    {
        var node = JsonNode.Parse(ManifestSerializer.Serialize(manifest))!.AsObject();
        node["releaseChannel"] = "stable";
        node["build"]!.AsObject()["buildHost"] = "runner-7";
        node["files"]!.AsArray()[0]!.AsObject()["mirror"] = "cdn-eu";

        node.Remove("signature");
        var signature = signer.Sign(CanonicalJson.Canonicalize(node));
        node["signature"] = new JsonObject
        {
            ["algorithm"] = signer.Algorithm,
            ["keyId"] = signer.KeyId,
            ["value"] = Convert.ToBase64String(signature),
        };
        return node;
    }

    [Fact]
    public void Load_ManifestWithUnknownFields_VerifiesWhenResigned()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir);
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var signer = KeyFiles.LoadSigner(pair.PrivateKeyPem);
        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, signer);
        var path = dir.Write("m.json", AddFieldsAndResign(manifest, signer).ToJsonString());

        var loaded = ManifestSerializer.Load(path);

        Assert.Equal(SignatureStatus.Valid, new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).CheckSignature(loaded));
    }

    [Fact]
    public void Load_TamperedUnknownFields_AreInvalid()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir);
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var signer = KeyFiles.LoadSigner(pair.PrivateKeyPem);
        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, signer);
        var verifier = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem));

        var topLevel = AddFieldsAndResign(manifest, signer);
        topLevel["releaseChannel"] = "canary";
        var topLevelPath = dir.Write("top.json", topLevel.ToJsonString());

        var nested = AddFieldsAndResign(manifest, signer);
        nested["build"]!.AsObject()["buildHost"] = "runner-8";
        var nestedPath = dir.Write("nested.json", nested.ToJsonString());

        Assert.Equal(SignatureStatus.Invalid, verifier.CheckSignature(ManifestSerializer.Load(topLevelPath)));
        Assert.Equal(SignatureStatus.Invalid, verifier.CheckSignature(ManifestSerializer.Load(nestedPath)));
    }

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
    public void Create_EmptyDirectory_ThrowsInvalidData()
    {
        using var dir = new TempDir();
        var signer = KeyFiles.LoadSigner(KeyFiles.Generate(SignatureAlgorithms.Ed25519).PrivateKeyPem);

        var ex = Assert.Throws<InvalidDataException>(() => Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, signer));

        Assert.Contains("--allow-empty", ex.Message);
    }

    [Fact]
    public void Create_AllFilesExcluded_ThrowsInvalidData()
    {
        using var dir = new TempDir();
        dir.Write("only.txt", "x");
        var signer = KeyFiles.LoadSigner(KeyFiles.Generate(SignatureAlgorithms.Ed25519).PrivateKeyPem);

        Assert.Throws<InvalidDataException>(() => Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path, Exclude = ["only.txt"] }, signer));
    }

    [Fact]
    public void Create_EmptyDirectoryWithAllowEmpty_ProducesZeroFileManifest()
    {
        using var dir = new TempDir();
        var signer = KeyFiles.LoadSigner(KeyFiles.Generate(SignatureAlgorithms.Ed25519).PrivateKeyPem);

        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path, AllowEmpty = true }, signer);

        Assert.Empty(manifest.Files);
        Assert.NotNull(manifest.Signature);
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

    [Theory]
    [InlineData("[]")]
    [InlineData("\"CycloneDX\"")]
    [InlineData("""{"bomFormat":1}""")]
    [InlineData("""{"bomFormat":"CycloneDX","specVersion":1.6}""")]
    [InlineData("""{"bomFormat":null}""")]
    [InlineData("")]
    [InlineData("{ not json")]
    public void ReadSbom_MalformedShape_ThrowsInvalidData(string contents)
    {
        using var dir = new TempDir();
        var sbom = dir.Write("bom.json", contents);

        Assert.Throws<InvalidDataException>(() => ManifestBuilder.ReadSbom(sbom));
    }

    [Fact]
    public void ReadSbom_Utf8Bom_IsAcceptedAndDigestCoversBom()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "bom.json");
        var json = Encoding.UTF8.GetBytes("""{"bomFormat":"CycloneDX","specVersion":"1.6"}""");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. json]);

        var sbom = ManifestBuilder.ReadSbom(path);

        Assert.Equal("1.6", sbom.SpecVersion);
        Assert.Equal(ArtifactScanner.HashFile(path), sbom.Sha256);
    }

    [Fact]
    public void ReadSbom_NoSpecVersion_ReturnsNullSpecVersion()
    {
        using var dir = new TempDir();
        var sbom = dir.Write("bom.json", """{"bomFormat":"CycloneDX"}""");

        var reference = ManifestBuilder.ReadSbom(sbom);

        Assert.Null(reference.SpecVersion);
    }

    [Fact]
    public void ReadSbom_MissingFile_ThrowsFileNotFound()
    {
        using var dir = new TempDir();

        Assert.Throws<FileNotFoundException>(() => ManifestBuilder.ReadSbom(Path.Combine(dir.Path, "missing.json")));
    }

    private static ReleaseManifest EmptyManifest() => new()
    {
        CreatedAt = DateTimeOffset.UnixEpoch,
        Build = new BuildContext(),
        Files = [],
    };

    [Fact]
    public void Save_MissingParentDirectory_CreatesIt()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "a", "b", "m.json");

        ManifestSerializer.Save(EmptyManifest(), path);

        Assert.True(File.Exists(path));
        Assert.Equal("1", ManifestSerializer.Load(path).FormatVersion);
    }

    [Fact]
    public void Save_OverExistingFile_ReplacesContentAndLeavesNoTempFiles()
    {
        using var dir = new TempDir();
        var path = dir.Write("m.json", "garbage");
        var manifest = EmptyManifest();

        ManifestSerializer.Save(manifest, path);

        Assert.Equal(ManifestSerializer.Serialize(manifest), File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void Save_TargetIsDirectory_ThrowsAndLeavesNoTempFiles()
    {
        using var dir = new TempDir();
        var path = dir.Sub("m.json");

        var ex = Record.Exception(() => ManifestSerializer.Save(EmptyManifest(), path));

        Assert.True(ex is IOException or UnauthorizedAccessException, ex?.GetType().FullName);
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void Save_NullManifest_ThrowsBeforeTouchingDisk()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "m.json");

        Assert.Throws<ArgumentNullException>(() => ManifestSerializer.Save(null!, path));

        Assert.False(File.Exists(path));
    }
}
