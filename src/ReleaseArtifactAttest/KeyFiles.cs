using System.Security.Cryptography;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace ReleaseArtifactAttest;

/// <summary>
/// A freshly generated key pair as PEM text: PKCS#8 private key and SubjectPublicKeyInfo public key.
/// </summary>
public sealed record KeyPairPem(string Algorithm, string PrivateKeyPem, string PublicKeyPem, string KeyId);

/// <summary>
/// Generates and loads local PEM key files.
/// </summary>
public static class KeyFiles
{
    private const string Ed25519Oid = "1.3.101.112";
    private const string EcPublicKeyOid = "1.2.840.10045.2.1";

    public static KeyPairPem Generate(string algorithm)
    {
        switch (algorithm)
        {
            case SignatureAlgorithms.Ed25519:
            {
                var generator = new Ed25519KeyPairGenerator();
                generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
                var pair = generator.GenerateKeyPair();
                var priv = PrivateKeyInfoFactory.CreatePrivateKeyInfo(pair.Private).GetDerEncoded();
                var pub = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pair.Public).GetDerEncoded();
                return new KeyPairPem(algorithm,
                    PemEncoding.WriteString("PRIVATE KEY", priv) + "\n",
                    PemEncoding.WriteString("PUBLIC KEY", pub) + "\n",
                    KeyIds.FromSpki(pub));
            }

            case SignatureAlgorithms.EcdsaP256:
            {
                using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                return new KeyPairPem(algorithm,
                    ecdsa.ExportPkcs8PrivateKeyPem() + "\n",
                    ecdsa.ExportSubjectPublicKeyInfoPem() + "\n",
                    KeyIds.FromSpki(ecdsa.ExportSubjectPublicKeyInfo()));
            }

            default:
                throw new ArgumentException($"Unknown algorithm '{algorithm}'. Use '{SignatureAlgorithms.Ed25519}' or '{SignatureAlgorithms.EcdsaP256}'.", nameof(algorithm));
        }
    }

    public static ISigner LoadSigner(string pem)
    {
        var der = ReadPem(pem, "PRIVATE KEY");
        var info = PrivateKeyInfo.GetInstance(der);
        var oid = info.PrivateKeyAlgorithm.Algorithm.Id;
        if (oid == Ed25519Oid)
        {
            return new Ed25519Signer((Ed25519PrivateKeyParameters)PrivateKeyFactory.CreateKey(info));
        }

        if (oid == EcPublicKeyOid)
        {
            var ecdsa = ECDsa.Create();
            ecdsa.ImportPkcs8PrivateKey(der, out _);
            return new EcdsaP256Signer(ecdsa);
        }

        throw new CryptographicException($"Unsupported private key algorithm OID {oid}.");
    }

    public static ISignatureVerifier LoadVerifier(string pem)
    {
        var der = ReadPem(pem, "PUBLIC KEY");
        var info = SubjectPublicKeyInfo.GetInstance(der);
        var oid = info.Algorithm.Algorithm.Id;
        if (oid == Ed25519Oid)
        {
            return new Ed25519Verifier((Ed25519PublicKeyParameters)PublicKeyFactory.CreateKey(info));
        }

        if (oid == EcPublicKeyOid)
        {
            var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(der, out _);
            return new EcdsaP256Verifier(ecdsa);
        }

        throw new CryptographicException($"Unsupported public key algorithm OID {oid}.");
    }

    private static byte[] ReadPem(string pem, string expectedLabel)
    {
        ArgumentNullException.ThrowIfNull(pem);
        if (!PemEncoding.TryFind(pem, out var fields))
        {
            throw new CryptographicException($"No PEM block found; expected '{expectedLabel}'.");
        }

        var label = pem[fields.Label];
        if (label != expectedLabel)
        {
            throw new CryptographicException($"Expected PEM label '{expectedLabel}' but found '{label}'.");
        }

        return Convert.FromBase64String(pem[fields.Base64Data]);
    }
}
