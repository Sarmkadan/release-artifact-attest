using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.X509;

namespace ReleaseArtifactAttest;

/// <summary>
/// Ed25519 (RFC 8032, pure) signer backed by a local private key.
/// </summary>
public sealed class Ed25519Signer : ISigner
{
    private readonly Ed25519PrivateKeyParameters _key;

    public Ed25519Signer(Ed25519PrivateKeyParameters key)
    {
        _key = key;
        KeyId = Ed25519Verifier.ComputeKeyId(key.GeneratePublicKey());
    }

    public string Algorithm => SignatureAlgorithms.Ed25519;

    public string KeyId { get; }

    public byte[] Sign(ReadOnlySpan<byte> payload)
    {
        var signer = new Org.BouncyCastle.Crypto.Signers.Ed25519Signer();
        signer.Init(true, _key);
        signer.BlockUpdate(payload);
        return signer.GenerateSignature();
    }
}

/// <summary>
/// Ed25519 signature verifier backed by a public key.
/// </summary>
public sealed class Ed25519Verifier : ISignatureVerifier
{
    private readonly Ed25519PublicKeyParameters _key;

    public Ed25519Verifier(Ed25519PublicKeyParameters key)
    {
        _key = key;
        KeyId = ComputeKeyId(key);
    }

    public string Algorithm => SignatureAlgorithms.Ed25519;

    public string KeyId { get; }

    public bool Verify(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> signature)
    {
        if (signature.Length != Ed25519PrivateKeyParameters.SignatureSize)
        {
            return false;
        }

        var verifier = new Org.BouncyCastle.Crypto.Signers.Ed25519Signer();
        verifier.Init(false, _key);
        verifier.BlockUpdate(payload);
        return verifier.VerifySignature(signature.ToArray());
    }

    internal static string ComputeKeyId(Ed25519PublicKeyParameters key) =>
        KeyIds.FromSpki(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(key).GetDerEncoded());
}
