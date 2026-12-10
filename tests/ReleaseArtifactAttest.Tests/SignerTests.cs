using System.Security.Cryptography;
using System.Text;

namespace ReleaseArtifactAttest.Tests;

public class SignerTests
{
    public static TheoryData<string> Algorithms => new() { SignatureAlgorithms.Ed25519, SignatureAlgorithms.EcdsaP256 };

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void SignVerify_RoundTripsThroughPem(string algorithm)
    {
        var pair = KeyFiles.Generate(algorithm);
        var signer = KeyFiles.LoadSigner(pair.PrivateKeyPem);
        var verifier = KeyFiles.LoadVerifier(pair.PublicKeyPem);
        var payload = Encoding.UTF8.GetBytes("payload");

        var signature = signer.Sign(payload);

        Assert.True(verifier.Verify(payload, signature));
        Assert.Equal(algorithm, signer.Algorithm);
        Assert.Equal(pair.KeyId, signer.KeyId);
        Assert.Equal(signer.KeyId, verifier.KeyId);
    }

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void Verify_TamperedPayload_ReturnsFalse(string algorithm)
    {
        var pair = KeyFiles.Generate(algorithm);
        var signature = KeyFiles.LoadSigner(pair.PrivateKeyPem).Sign("payload"u8);

        Assert.False(KeyFiles.LoadVerifier(pair.PublicKeyPem).Verify("payloaD"u8, signature));
    }

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void Verify_TruncatedSignature_ReturnsFalse(string algorithm)
    {
        var pair = KeyFiles.Generate(algorithm);
        var signature = KeyFiles.LoadSigner(pair.PrivateKeyPem).Sign("payload"u8);

        Assert.False(KeyFiles.LoadVerifier(pair.PublicKeyPem).Verify("payload"u8, signature.AsSpan(0, 10)));
    }

    [Fact]
    public void Generate_TwoKeys_HaveDifferentKeyIds()
    {
        Assert.NotEqual(KeyFiles.Generate(SignatureAlgorithms.Ed25519).KeyId, KeyFiles.Generate(SignatureAlgorithms.Ed25519).KeyId);
    }

    [Fact]
    public void Generate_UnknownAlgorithm_Throws()
    {
        Assert.Throws<ArgumentException>(() => KeyFiles.Generate("rsa"));
    }

    [Fact]
    public void LoadSigner_PublicKeyPem_ThrowsLabelMismatch()
    {
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var ex = Assert.Throws<CryptographicException>(() => KeyFiles.LoadSigner(pair.PublicKeyPem));
        Assert.Contains("PRIVATE KEY", ex.Message);
    }

    [Fact]
    public void LoadSigner_EcdsaP384_IsRejected()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Throws<CryptographicException>(() => KeyFiles.LoadSigner(p384.ExportPkcs8PrivateKeyPem()));
    }

    [Fact]
    public void LoadVerifier_Garbage_Throws()
    {
        Assert.Throws<CryptographicException>(() => KeyFiles.LoadVerifier("not a key"));
    }
}
