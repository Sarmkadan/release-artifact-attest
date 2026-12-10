namespace ReleaseArtifactAttest.Tests;

public class VerifierTests
{
    private static (ReleaseManifest Manifest, KeyPairPem Pair) Build(TempDir dir, string algorithm = SignatureAlgorithms.Ed25519)
    {
        Fixtures.PopulatePublish(dir);
        var pair = KeyFiles.Generate(algorithm);
        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, KeyFiles.LoadSigner(pair.PrivateKeyPem));
        return (manifest, pair);
    }

    [Fact]
    public void Verify_UnchangedDirectory_Succeeds()
    {
        using var dir = new TempDir();
        var (manifest, pair) = Build(dir);

        var result = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).Verify(manifest, dir.Path);

        Assert.True(result.Success);
    }

    [Fact]
    public void Verify_AddedRemovedModified_AreReported()
    {
        using var dir = new TempDir();
        var (manifest, pair) = Build(dir);
        dir.Write("extra.dll", "x");
        File.Delete(Path.Combine(dir.Path, "wwwroot", "index.html"));
        dir.Write("appsettings.json", """{"Logging":{"Level":"Debug"}}""");

        var result = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).Verify(manifest, dir.Path);

        Assert.False(result.Success);
        Assert.Equal(SignatureStatus.Valid, result.Signature);
        Assert.Equal(["extra.dll"], result.Files.Added);
        Assert.Equal(["wwwroot/index.html"], result.Files.Removed);
        Assert.Equal(["appsettings.json"], result.Files.Modified);
    }

    [Fact]
    public void Verify_ExcludedFileListedInManifestAndModified_Succeeds()
    {
        using var dir = new TempDir();
        var (manifest, pair) = Build(dir);
        dir.Write("appsettings.json", """{"x":1}""");

        var result = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).Verify(manifest, dir.Path, ["appsettings.json"]);

        Assert.True(result.Success);
        Assert.True(result.Files.IsEmpty);
    }

    [Fact]
    public void Verify_ExcludedFileListedInManifestAndDeleted_Succeeds()
    {
        using var dir = new TempDir();
        var (manifest, pair) = Build(dir);
        File.Delete(Path.Combine(dir.Path, "wwwroot", "index.html"));

        var result = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).Verify(manifest, dir.Path, ["wwwroot/index.html"]);

        Assert.True(result.Success);
        Assert.Empty(result.Files.Removed);
    }

    [Fact]
    public void Verify_ExcludeDoesNotHideOtherChanges()
    {
        using var dir = new TempDir();
        var (manifest, pair) = Build(dir);
        dir.Write("appsettings.json", """{"x":1}""");
        dir.Write("extra.dll", "x");

        var result = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).Verify(manifest, dir.Path, ["appsettings.json"]);

        Assert.False(result.Success);
        Assert.Equal(["extra.dll"], result.Files.Added);
        Assert.Empty(result.Files.Removed);
        Assert.Empty(result.Files.Modified);
    }

    [UnixOnlyFact]
    public void Verify_RegularFileReplacedBySymlink_IsModified()
    {
        using var dir = new TempDir();
        var (manifest, pair) = Build(dir);
        File.Delete(Path.Combine(dir.Path, "wwwroot", "index.html"));
        File.CreateSymbolicLink(Path.Combine(dir.Path, "wwwroot", "index.html"), Path.Combine("..", "appsettings.json"));

        var result = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).Verify(manifest, dir.Path);

        Assert.False(result.Success);
        Assert.Empty(result.Files.Added);
        Assert.Empty(result.Files.Removed);
        Assert.Equal(["wwwroot/index.html"], result.Files.Modified);
    }

    [UnixOnlyFact]
    public void Verify_SymlinkReplacedByRegularFile_IsModified()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir);
        File.CreateSymbolicLink(Path.Combine(dir.Path, "current.json"), "appsettings.json");
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, KeyFiles.LoadSigner(pair.PrivateKeyPem));
        File.Delete(Path.Combine(dir.Path, "current.json"));
        dir.Write("current.json", """{"Logging":{"Level":"Debug"}}""");

        var result = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).Verify(manifest, dir.Path);

        Assert.Empty(result.Files.Added);
        Assert.Empty(result.Files.Removed);
        Assert.Equal(["current.json"], result.Files.Modified);
    }

    [UnixOnlyFact]
    public void Verify_SymlinkRetargeted_IsModified()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir);
        File.CreateSymbolicLink(Path.Combine(dir.Path, "current.json"), "appsettings.json");
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, KeyFiles.LoadSigner(pair.PrivateKeyPem));
        File.Delete(Path.Combine(dir.Path, "current.json"));
        File.CreateSymbolicLink(Path.Combine(dir.Path, "current.json"), Path.Combine("wwwroot", "index.html"));

        var result = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).Verify(manifest, dir.Path);

        Assert.Equal(["current.json"], result.Files.Modified);
    }

    [UnixOnlyFact]
    public void Verify_UnchangedSymlink_Succeeds()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir);
        File.CreateSymbolicLink(Path.Combine(dir.Path, "current.json"), "appsettings.json");
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, KeyFiles.LoadSigner(pair.PrivateKeyPem));

        var result = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).Verify(manifest, dir.Path);

        Assert.True(result.Success);
    }

    [Fact]
    public void CheckSignature_TamperedFileHashInManifest_IsInvalid()
    {
        using var dir = new TempDir();
        var (manifest, pair) = Build(dir);
        var tampered = manifest with { Files = [.. manifest.Files.Select(f => f with { Sha256 = new string('0', 64) })] };

        Assert.Equal(SignatureStatus.Invalid, new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).CheckSignature(tampered));
    }

    [Fact]
    public void CheckSignature_DifferentKey_IsKeyMismatch()
    {
        using var dir = new TempDir();
        var (manifest, _) = Build(dir);
        var other = KeyFiles.Generate(SignatureAlgorithms.Ed25519);

        Assert.Equal(SignatureStatus.KeyMismatch, new Verifier(KeyFiles.LoadVerifier(other.PublicKeyPem)).CheckSignature(manifest));
    }

    [Fact]
    public void CheckSignature_ForgedKeyIdWithWrongKey_IsInvalid()
    {
        using var dir = new TempDir();
        var (manifest, _) = Build(dir);
        var other = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var forged = manifest with { Signature = manifest.Signature! with { KeyId = other.KeyId } };

        Assert.Equal(SignatureStatus.Invalid, new Verifier(KeyFiles.LoadVerifier(other.PublicKeyPem)).CheckSignature(forged));
    }

    [Fact]
    public void CheckSignature_AlgorithmMismatchAndMissing()
    {
        using var dir = new TempDir();
        var (manifest, _) = Build(dir);
        var ecdsa = KeyFiles.LoadVerifier(KeyFiles.Generate(SignatureAlgorithms.EcdsaP256).PublicKeyPem);

        Assert.Equal(SignatureStatus.AlgorithmMismatch, new Verifier(ecdsa).CheckSignature(manifest));
        Assert.Equal(SignatureStatus.Missing, new Verifier(ecdsa).CheckSignature(manifest with { Signature = null }));
    }

    [Fact]
    public void CheckSignature_BadBase64_IsInvalid()
    {
        using var dir = new TempDir();
        var (manifest, pair) = Build(dir);
        var bad = manifest with { Signature = manifest.Signature! with { Value = "!!not-base64!!" } };

        Assert.Equal(SignatureStatus.Invalid, new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).CheckSignature(bad));
    }

    [Fact]
    public void Verify_SbomDigestMismatch_Fails()
    {
        using var dir = new TempDir();
        var publish = dir.Sub("publish");
        var sbom = dir.Write("bom.json", """{"bomFormat":"CycloneDX","specVersion":"1.5"}""");
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        File.WriteAllText(Path.Combine(publish, "a.txt"), "a");
        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = publish, SbomPath = sbom }, KeyFiles.LoadSigner(pair.PrivateKeyPem));
        var verifier = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem));

        Assert.True(verifier.Verify(manifest, publish, sbomPath: sbom).Success);
        File.WriteAllText(sbom, """{"bomFormat":"CycloneDX","specVersion":"1.5","components":[{}]}""");
        Assert.Equal("SBOM digest does not match the manifest", verifier.Verify(manifest, publish, sbomPath: sbom).SbomError);
    }
}
