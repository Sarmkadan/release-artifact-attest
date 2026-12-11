namespace ReleaseArtifactAttest.Tests;

[Collection("ProcessEnvironment")]
public class KeygenCliTests
{
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var cli = new AttestCli(o, e, new FakeGitProvider(Fixtures.Git), new FixedTimeProvider(DateTimeOffset.UnixEpoch), () => "10.0.100");
        return (cli.Run(args), o.ToString(), e.ToString());
    }

    [Theory]
    [InlineData("ed25519", "ed25519")]
    [InlineData("ecdsa-p256", "ecdsa-p256-sha256")]
    [InlineData("ecdsa-p256-sha256", "ecdsa-p256-sha256")]
    public void Keygen_AcceptedAlgorithm_PrintsManifestAlgorithmName(string alg, string manifestName)
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");

        var (code, output, _) = Run("keygen", "--alg", alg, "-o", key);

        Assert.Equal(0, code);
        var line = output.Split('\n').Single(l => l.StartsWith("generated ", StringComparison.Ordinal));
        Assert.StartsWith($"generated {manifestName} key ", line);
    }

    [Theory]
    [InlineData("ED25519")]
    [InlineData("rsa")]
    public void Keygen_RejectedAlgorithm_ExitsTwoAndWritesNothing(string alg)
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");

        var (code, _, err) = Run("keygen", "--alg", alg, "-o", key);

        Assert.Equal(2, code);
        Assert.StartsWith("error:", err);
        Assert.Contains("Unknown algorithm", err);
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public void Keygen_OutputWithTrailingSeparator_ExitsTwoAndCreatesNoHiddenFiles()
    {
        using var dir = new TempDir();
        var outDir = dir.Sub("out");

        var (code, _, err) = Run("keygen", "-o", outDir + Path.DirectorySeparatorChar);

        Assert.Equal(2, code);
        Assert.StartsWith("error:", err);
        Assert.Contains("--output must be a file base name, not a directory", err);
        Assert.Empty(Directory.GetFileSystemEntries(outDir));
    }

    [Fact]
    public void Keygen_OutputInMissingDirectory_ExitsTwoAndDoesNotCreateDirectory()
    {
        using var dir = new TempDir();
        var missing = Path.Combine(dir.Path, "missing");

        var (code, _, err) = Run("keygen", "-o", Path.Combine(missing, "k"));

        Assert.Equal(2, code);
        Assert.StartsWith("error:", err);
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public void Keygen_Force_OverwritesBothFilesWithNewKey()
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");
        Assert.Equal(0, Run("keygen", "-o", key).Code);
        var oldPem = File.ReadAllText(key + ".pem");
        var oldPub = File.ReadAllText(key + ".pub");
        var oldId = KeyFiles.LoadVerifier(oldPub).KeyId;

        var (code, _, _) = Run("keygen", "-o", key, "--force");

        Assert.Equal(0, code);
        Assert.NotEqual(oldPem, File.ReadAllText(key + ".pem"));
        Assert.NotEqual(oldPub, File.ReadAllText(key + ".pub"));
        Assert.NotEqual(oldId, KeyFiles.LoadVerifier(File.ReadAllText(key + ".pub")).KeyId);
    }

    [Fact]
    public void Keygen_OnlyPublicKeyExists_RefusesWithoutWritingPrivateKey()
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");
        File.WriteAllText(key + ".pub", "old");

        var (code, _, err) = Run("keygen", "-o", key);

        Assert.Equal(2, code);
        Assert.Contains("--force", err);
        Assert.False(File.Exists(key + ".pem"));
        Assert.Equal("old", File.ReadAllText(key + ".pub"));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }

    [Theory]
    [InlineData("ed25519")]
    [InlineData("ecdsa-p256")]
    public void Keygen_PrintedKeyId_MatchesPublicKeyFile(string alg)
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");

        var (_, output, _) = Run("keygen", "--alg", alg, "-o", key);

        var printedId = output.Split('\n').Single(l => l.StartsWith("generated ", StringComparison.Ordinal)).Split(' ')[3];
        Assert.Equal(printedId, KeyFiles.LoadVerifier(File.ReadAllText(key + ".pub")).KeyId);
    }

    [Theory]
    [InlineData("ed25519", "PRIVATE KEY", "PUBLIC KEY")]
    [InlineData("ecdsa-p256", "PRIVATE KEY", "PUBLIC KEY")]
    public void Keygen_Files_UseLfAndSingleTrailingNewlineAndPemLabels(string alg, string privateLabel, string publicLabel)
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");
        Assert.Equal(0, Run("keygen", "--alg", alg, "-o", key).Code);

        foreach (var (path, label) in new[] { (key + ".pem", privateLabel), (key + ".pub", publicLabel) })
        {
            var text = File.ReadAllText(path);
            Assert.StartsWith($"-----BEGIN {label}-----\n", text);
            Assert.EndsWith($"-----END {label}-----\n", text);
            Assert.DoesNotContain("\r", text);
            Assert.False(text.EndsWith("\n\n", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("ed25519", "Ed25519Signer")]
    [InlineData("ecdsa-p256", "EcdsaP256Signer")]
    public void Keygen_GeneratedKeys_SignAndVerifyRoundTrip(string alg, string expectedSignerType)
    {
        using var dir = new TempDir();
        var key = Path.Combine(dir.Path, "k");
        Assert.Equal(0, Run("keygen", "--alg", alg, "-o", key).Code);
        var payload = "{\"files\":[]}"u8.ToArray();

        var signer = KeyFiles.LoadSigner(File.ReadAllText(key + ".pem"));
        var verifier = KeyFiles.LoadVerifier(File.ReadAllText(key + ".pub"));
        var signature = signer.Sign(payload);

        Assert.Equal(expectedSignerType, signer.GetType().Name);
        Assert.Equal(signer.KeyId, verifier.KeyId);
        Assert.True(verifier.Verify(payload, signature));
        Assert.False(verifier.Verify("{\"files\":[1]}"u8, signature));
    }
}
