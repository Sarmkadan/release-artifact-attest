using System.Security.Cryptography;

namespace ReleaseArtifactAttest;

/// <summary>
/// ECDSA over NIST P-256 with SHA-256. Signatures use the IEEE P1363 (r||s, 64 bytes) encoding.
/// </summary>
public sealed class EcdsaP256Signer : ISigner, IDisposable
{
    private readonly ECDsa _key;

    public EcdsaP256Signer(ECDsa key)
    {
        EcdsaP256Verifier.EnsureP256(key);
        _key = key;
        KeyId = KeyIds.FromSpki(key.ExportSubjectPublicKeyInfo());
    }

    public string Algorithm => SignatureAlgorithms.EcdsaP256;

    public string KeyId { get; }

    public byte[] Sign(ReadOnlySpan<byte> payload) =>
        _key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    public void Dispose() => _key.Dispose();
}

/// <summary>
/// ECDSA P-256 signature verifier.
/// </summary>
public sealed class EcdsaP256Verifier : ISignatureVerifier, IDisposable
{
    private readonly ECDsa _key;

    public EcdsaP256Verifier(ECDsa key)
    {
        EnsureP256(key);
        _key = key;
        KeyId = KeyIds.FromSpki(key.ExportSubjectPublicKeyInfo());
    }

    public string Algorithm => SignatureAlgorithms.EcdsaP256;

    public string KeyId { get; }

    public bool Verify(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> signature) =>
        signature.Length == 64
        && _key.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    public void Dispose() => _key.Dispose();

    internal static void EnsureP256(ECDsa key)
    {
        var parameters = key.ExportParameters(false);
        if (parameters.Curve.Oid?.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
        {
            throw new CryptographicException("Only the NIST P-256 curve is supported for ECDSA keys.");
        }
    }
}
