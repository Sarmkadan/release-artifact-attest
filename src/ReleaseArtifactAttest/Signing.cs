using System.Security.Cryptography;

namespace ReleaseArtifactAttest;

/// <summary>
/// Supported signature algorithms and their identifiers in the manifest.
/// </summary>
public static class SignatureAlgorithms
{
    public const string Ed25519 = "ed25519";
    public const string EcdsaP256 = "ecdsa-p256-sha256";
}

/// <summary>
/// Signs manifest payloads with a private key.
/// </summary>
public interface ISigner
{
    string Algorithm { get; }

    string KeyId { get; }

    byte[] Sign(ReadOnlySpan<byte> payload);
}

/// <summary>
/// Verifies signatures with a public key.
/// </summary>
public interface ISignatureVerifier
{
    string Algorithm { get; }

    string KeyId { get; }

    bool Verify(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> signature);
}

internal static class KeyIds
{
    /// <summary>
    /// Key id is the first 16 hex chars of SHA-256 over the DER SubjectPublicKeyInfo.
    /// </summary>
    public static string FromSpki(ReadOnlySpan<byte> spki) => Convert.ToHexStringLower(SHA256.HashData(spki))[..16];
}
