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
    private const string InvalidStructureMessage = "Key file is not a valid PKCS#8/SubjectPublicKeyInfo structure";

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
        try
        {
            var info = PrivateKeyInfo.GetInstance(der);
            var oid = info.PrivateKeyAlgorithm.Algorithm.Id;
            if (oid == Ed25519Oid)
            {
                return new Ed25519Signer((Ed25519PrivateKeyParameters)PrivateKeyFactory.CreateKey(info));
            }

            if (oid == EcPublicKeyOid)
            {
                var ecdsa = ECDsa.Create();
                try
                {
                    ecdsa.ImportPkcs8PrivateKey(der, out _);
                    return new EcdsaP256Signer(ecdsa);
                }
                catch
                {
                    ecdsa.Dispose();
                    throw;
                }
            }

            throw new CryptographicException($"Unsupported private key algorithm OID {oid}.");
        }
        catch (Exception ex) when (ex is not CryptographicException)
        {
            throw new CryptographicException(InvalidStructureMessage, ex);
        }
    }

    public static ISignatureVerifier LoadVerifier(string pem)
    {
        var der = ReadPem(pem, "PUBLIC KEY");
        try
        {
            var info = SubjectPublicKeyInfo.GetInstance(der);
            var oid = info.Algorithm.Algorithm.Id;
            if (oid == Ed25519Oid)
            {
                return new Ed25519Verifier((Ed25519PublicKeyParameters)PublicKeyFactory.CreateKey(info));
            }

            if (oid == EcPublicKeyOid)
            {
                var ecdsa = ECDsa.Create();
                try
                {
                    ecdsa.ImportSubjectPublicKeyInfo(der, out _);
                    return new EcdsaP256Verifier(ecdsa);
                }
                catch
                {
                    ecdsa.Dispose();
                    throw;
                }
            }

            throw new CryptographicException($"Unsupported public key algorithm OID {oid}.");
        }
        catch (Exception ex) when (ex is not CryptographicException)
        {
            throw new CryptographicException(InvalidStructureMessage, ex);
        }
    }

    private static byte[] ReadPem(string pem, string expectedLabel)
    {
        ArgumentNullException.ThrowIfNull(pem);
        var found = new List<string>();
        var rest = pem.AsSpan();
        while (PemEncoding.TryFind(rest, out var fields))
        {
            var label = rest[fields.Label].ToString();
            if (label == expectedLabel)
            {
                return DecodeBase64(rest[fields.Base64Data].ToString());
            }

            found.Add(label);
            rest = rest[fields.Location.End..];
        }

        if (found.Count == 0)
        {
            throw new CryptographicException($"No PEM block found; expected '{expectedLabel}'.");
        }

        var labels = string.Join(", ", found.Select(label => $"'{label}'"));
        var hint = expectedLabel == "PRIVATE KEY" ? UnsupportedPrivateKeyHint(found) : null;
        throw new CryptographicException($"Expected PEM label '{expectedLabel}' but found {labels}.{hint}");
    }

    private static string? UnsupportedPrivateKeyHint(IEnumerable<string> labels)
    {
        foreach (var label in labels)
        {
            switch (label)
            {
                case "EC PRIVATE KEY" or "ENCRYPTED PRIVATE KEY":
                    return " Convert with: openssl pkcs8 -topk8 -nocrypt -in key.pem";
                case "OPENSSH PRIVATE KEY":
                    return " OpenSSH private keys are not supported; create a PKCS#8 key with 'attest keygen'.";
            }
        }

        return null;
    }

    private static byte[] DecodeBase64(string body)
    {
        try
        {
            return Convert.FromBase64String(body);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("PEM body is not valid base64", ex);
        }
    }
}
