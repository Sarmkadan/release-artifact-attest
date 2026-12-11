using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;

namespace ReleaseArtifactAttest.Tests;

/// <summary>
/// Known-answer and interoperability checks. These pin the wire format of signatures and key ids
/// so that a dependency bump or refactor cannot silently change what existing manifests contain.
/// </summary>
public class SignatureVectorTests
{
    // RFC 8032 section 7.1, TEST 1 (empty message).
    private const string Rfc8032Test1Seed = "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60";
    private const string Rfc8032Test1Public = "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a";
    private const string Rfc8032Test1Signature =
        "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b";

    // RFC 8032 section 7.1, TEST 2 (one-byte message 0x72).
    private const string Rfc8032Test2Seed = "4ccd089b28ff96da9db6c346ec114e0f5b8a319f35aba624da8cf6ed4fb8a6fb";
    private const string Rfc8032Test2Public = "3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c";
    private const string Rfc8032Test2Signature =
        "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00";

    // PKCS#8 (RFC 8410) prefix for an Ed25519 private key: SEQUENCE { version 0, AlgorithmIdentifier 1.3.101.112, OCTET STRING { OCTET STRING seed } }.
    private const string Ed25519Pkcs8Prefix = "302e020100300506032b657004220420";

    // SubjectPublicKeyInfo prefix for an Ed25519 public key (RFC 8410).
    private const string Ed25519SpkiPrefix = "302a300506032b6570032100";

    [Fact]
    public void Ed25519_Rfc8032_Test1_EmptyMessage()
    {
        var signer = new Ed25519Signer(new Ed25519PrivateKeyParameters(Convert.FromHexString(Rfc8032Test1Seed)));
        var publicKey = Convert.FromHexString(Rfc8032Test1Public);

        var signature = signer.Sign([]);

        Assert.Equal(Rfc8032Test1Signature, Convert.ToHexStringLower(signature));
        Assert.True(new Ed25519Verifier(new Ed25519PublicKeyParameters(publicKey)).Verify([], Convert.FromHexString(Rfc8032Test1Signature)));
    }

    [Fact]
    public void Ed25519_Rfc8032_Test2_OneByte()
    {
        var signer = new Ed25519Signer(new Ed25519PrivateKeyParameters(Convert.FromHexString(Rfc8032Test2Seed)));
        var message = Convert.FromHexString("72");

        var signature = signer.Sign(message);

        Assert.Equal(Rfc8032Test2Signature, Convert.ToHexStringLower(signature));
        Assert.True(new Ed25519Verifier(new Ed25519PublicKeyParameters(Convert.FromHexString(Rfc8032Test2Public)))
            .Verify(message, Convert.FromHexString(Rfc8032Test2Signature)));
    }

    [Fact]
    public void Ed25519_Pkcs8PemOfRfcSeed_LoadsAndProducesVector()
    {
        var der = Convert.FromHexString(Ed25519Pkcs8Prefix + Rfc8032Test1Seed);
        var pem = PemEncoding.WriteString("PRIVATE KEY", der);

        var signer = KeyFiles.LoadSigner(pem);

        Assert.Equal(SignatureAlgorithms.Ed25519, signer.Algorithm);
        Assert.Equal(Rfc8032Test1Signature, Convert.ToHexStringLower(signer.Sign([])));
    }

    [Fact]
    public void Ed25519_KeyId_IsSha256OfSpkiPrefix()
    {
        var spki = Convert.FromHexString(Ed25519SpkiPrefix + Rfc8032Test1Public);
        var expected = Convert.ToHexStringLower(SHA256.HashData(spki))[..16];

        var verifier = new Ed25519Verifier(new Ed25519PublicKeyParameters(Convert.FromHexString(Rfc8032Test1Public)));

        Assert.Equal(44, spki.Length);
        Assert.Equal(expected, verifier.KeyId);
    }

    [Fact]
    public void Ed25519_Sign_IsDeterministic()
    {
        var signer = new Ed25519Signer(new Ed25519PrivateKeyParameters(Convert.FromHexString(Rfc8032Test2Seed)));
        var payload = Encoding.UTF8.GetBytes("deterministic payload");

        Assert.Equal(signer.Sign(payload), signer.Sign(payload));
    }

    [Fact]
    public void Ecdsa_Signature_Is64BytesAndVerifiesWithPlainDotNet()
    {
        var pair = KeyFiles.Generate(SignatureAlgorithms.EcdsaP256);
        var payload = Encoding.UTF8.GetBytes("payload");

        var signature = KeyFiles.LoadSigner(pair.PrivateKeyPem).Sign(payload);

        Assert.Equal(64, signature.Length);
        using var plain = ECDsa.Create();
        plain.ImportFromPem(pair.PublicKeyPem);
        Assert.True(plain.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    [Fact]
    public void Ecdsa_DerEncodedSignature_IsRejected()
    {
        var pair = KeyFiles.Generate(SignatureAlgorithms.EcdsaP256);
        var payload = Encoding.UTF8.GetBytes("payload");
        using var plain = ECDsa.Create();
        plain.ImportFromPem(pair.PrivateKeyPem);
        var derSignature = plain.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        var verifier = KeyFiles.LoadVerifier(pair.PublicKeyPem);

        Assert.False(verifier.Verify(payload, derSignature));
    }

    [Theory]
    [InlineData(SignatureAlgorithms.Ed25519)]
    [InlineData(SignatureAlgorithms.EcdsaP256)]
    public void Verify_AllZeroSignatureOfCorrectLength_ReturnsFalseWithoutThrowing(string algorithm)
    {
        var pair = KeyFiles.Generate(algorithm);
        var verifier = KeyFiles.LoadVerifier(pair.PublicKeyPem);
        var zeros = new byte[64];

        Assert.False(verifier.Verify("payload"u8, zeros));
    }

    [Theory]
    [InlineData(SignatureAlgorithms.Ed25519)]
    [InlineData(SignatureAlgorithms.EcdsaP256)]
    public void Verify_EmptySignature_ReturnsFalse(string algorithm)
    {
        var pair = KeyFiles.Generate(algorithm);

        Assert.False(KeyFiles.LoadVerifier(pair.PublicKeyPem).Verify("payload"u8, []));
    }

    [Theory]
    [InlineData(SignatureAlgorithms.Ed25519)]
    [InlineData(SignatureAlgorithms.EcdsaP256)]
    public void KeyId_Is16LowercaseHexChars(string algorithm)
    {
        var pair = KeyFiles.Generate(algorithm);

        Assert.Matches("^[0-9a-f]{16}$", pair.KeyId);
        Assert.Matches("^[0-9a-f]{16}$", KeyFiles.LoadSigner(pair.PrivateKeyPem).KeyId);
        Assert.Matches("^[0-9a-f]{16}$", KeyFiles.LoadVerifier(pair.PublicKeyPem).KeyId);
    }
}
