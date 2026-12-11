using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ReleaseArtifactAttest.Tests;

/// <summary>
/// Exhaustive, deterministic tampering of a signed canonical manifest. Every byte position is mutated, so no
/// position can survive parse, re-canonicalisation and verification unnoticed.
/// </summary>
public class ManifestTamperFuzzTests
{
    private static readonly byte[] Masks = [0x01, 0x02, 0x20, 0x80];

    private const string Base64Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    private sealed record Violation(int Index, byte Mask, string Context, string Reason);

    private static (byte[] Original, Verifier Verifier) CreateSignedManifest(TempDir dir)
    {
        Fixtures.PopulatePublish(dir, "publish");
        var publish = Path.Combine(dir.Path, "publish");
        var sbom = dir.Write("bom.json", """{"bomFormat":"CycloneDX","specVersion":"1.6"}""");
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var manifest = Fixtures.Builder().Create(
            new CreateOptions { PublishDirectory = publish, SbomPath = sbom },
            KeyFiles.LoadSigner(pair.PrivateKeyPem));

        return (CanonicalJson.SerializeToUtf8(manifest), new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)));
    }

    private static string Context(byte[] bytes, int index)
    {
        var start = Math.Max(0, index - 10);
        var length = Math.Min(20, bytes.Length - start);
        return Encoding.UTF8.GetString(bytes, start, length);
    }

    [Fact]
    public void EverySingleByteMutation_IsRejectedOrSemanticallyIdentical()
    {
        using var dir = new TempDir();
        var (original, verifier) = CreateSignedManifest(dir);
        var violations = new List<Violation>();
        var mutated = new byte[original.Length];

        for (var index = 0; index < original.Length; index++)
        {
            foreach (var mask in Masks)
            {
                Array.Copy(original, mutated, original.Length);
                mutated[index] ^= mask;
                var text = Encoding.UTF8.GetString(mutated);

                ReleaseManifest manifest;
                try
                {
                    manifest = ManifestSerializer.Parse(text);
                }
                catch (InvalidDataException)
                {
                    continue;
                }
                catch (Exception ex)
                {
                    violations.Add(new Violation(index, mask, Context(original, index), $"{ex.GetType().FullName}: {ex.Message}"));
                    continue;
                }

                if (verifier.CheckSignature(manifest) == SignatureStatus.Valid)
                {
                    violations.Add(new Violation(index, mask, Context(original, index), "parsed and verified as Valid"));
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"{violations.Count} mutation(s) survived parse and verify:{Environment.NewLine}"
            + string.Join(Environment.NewLine, violations.Select(v =>
                $"  index {v.Index}, mask 0x{v.Mask:X2}, context \"{v.Context}\": {v.Reason}")));
    }

    [Fact]
    public void EveryTruncation_FailsToParse()
    {
        using var dir = new TempDir();
        var (original, _) = CreateSignedManifest(dir);
        var failures = new List<string>();

        for (var length = 0; length < original.Length; length++)
        {
            var text = Encoding.UTF8.GetString(original, 0, length);
            try
            {
                ManifestSerializer.Parse(text);
                failures.Add($"length {length}: parsed");
            }
            catch (InvalidDataException)
            {
            }
            catch (Exception ex)
            {
                failures.Add($"length {length}: {ex.GetType().FullName}: {ex.Message}");
            }
        }

        Assert.True(
            failures.Count == 0,
            $"{failures.Count} truncated prefix(es) did not fail with InvalidDataException:{Environment.NewLine}"
            + string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void InsertedWhitespaceAndReorderedKeys_StayValid()
    {
        using var dir = new TempDir();
        var (original, verifier) = CreateSignedManifest(dir);
        var node = JsonNode.Parse(Encoding.UTF8.GetString(original))!.AsObject();

        var reversed = new JsonObject();
        foreach (var pair in node.Reverse())
        {
            reversed.Add(pair.Key, pair.Value?.DeepClone());
        }

        // Verification is over the canonical form, not the file bytes (docs/manifest-format.md, "Canonical JSON rules").
        var text = reversed.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        var manifest = ManifestSerializer.Parse(text);

        Assert.Equal(SignatureStatus.Valid, verifier.CheckSignature(manifest));
    }

    [Fact]
    public void DuplicatedSignatureProperty_DoesNotBypass()
    {
        using var dir = new TempDir();
        var (original, verifier) = CreateSignedManifest(dir);
        var text = Encoding.UTF8.GetString(original);
        var signature = ManifestSerializer.Parse(text).Signature!;

        var zeroSignature = new string('A', 86) + "==";
        var duplicate = $",\"signature\":{{\"algorithm\":\"{signature.Algorithm}\",\"keyId\":\"{signature.KeyId}\",\"value\":\"{zeroSignature}\"}}";
        var tampered = text.Insert(text.LastIndexOf('}'), duplicate);

        try
        {
            var manifest = ManifestSerializer.Parse(tampered);
            Assert.NotEqual(SignatureStatus.Valid, verifier.CheckSignature(manifest));
        }
        catch (InvalidDataException)
        {
        }
    }

    [Fact]
    public void CheckSignature_NonCanonicalBase64_IsInvalid()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir);
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var manifest = Fixtures.Builder().Create(
            new CreateOptions { PublishDirectory = dir.Path },
            KeyFiles.LoadSigner(pair.PrivateKeyPem));
        var verifier = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem));
        var value = manifest.Signature!.Value;
        Assert.Equal(SignatureStatus.Valid, verifier.CheckSignature(manifest));

        // A 64-byte signature ends in two base64 characters plus "=="; the second of them carries four unused low bits.
        var unusedBitsIndex = value.Length - 3;
        var alternative = Base64Alphabet[Base64Alphabet.IndexOf(value[unusedBitsIndex]) ^ 0x01];
        var nonCanonical = value.Remove(unusedBitsIndex, 1).Insert(unusedBitsIndex, alternative.ToString());
        Assert.Equal(
            Convert.FromBase64String(value),
            Convert.FromBase64String(nonCanonical));

        var tampered = manifest with { Signature = manifest.Signature! with { Value = nonCanonical } };

        Assert.Equal(SignatureStatus.Invalid, verifier.CheckSignature(tampered));
    }
}
