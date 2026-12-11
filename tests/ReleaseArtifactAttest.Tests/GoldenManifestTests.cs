using System.Text;
using System.Text.Json.Nodes;
using Org.BouncyCastle.Crypto.Parameters;

namespace ReleaseArtifactAttest.Tests;

/// <summary>
/// Pins the version 1 wire format. The golden file was produced once from <see cref="BuildSignedFixture"/> and reviewed
/// against docs/manifest-format.md; any change to these bytes changes the signed payload of every released manifest.
/// </summary>
public class GoldenManifestTests
{
    private const string GoldenFileName = "manifest-v1.json";
    private const string PublicKeyHex = "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a";

    // RFC 8032 test vector 1 seed.
    private const string SeedHex = "9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60";

    internal static ReleaseManifest BuildSignedFixture()
    {
        var signer = new Ed25519Signer(new Ed25519PrivateKeyParameters(Convert.FromHexString(SeedHex)));
        var unsigned = new ReleaseManifest
        {
            Tool = "release-artifact-attest/0.1.0",
            CreatedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            Build = new BuildContext
            {
                GitCommit = "0123456789abcdef0123456789abcdef01234567",
                GitTag = "v1.0.0",
                GitDirty = false,
                SdkVersion = "10.0.100",
                TargetFramework = ".NETCoreApp,Version=v10.0",
                RuntimeIdentifier = "linux-x64",
                Assemblies = 2,
                DeterministicAssemblies = 1,
                NonDeterministic = ["legacy.dll"],
            },
            Sbom = new SbomReference("CycloneDX", "1.6", "bom.json", new string('a', 64)),
            Files =
            [
                new FileEntry("app.dll", new string('1', 64), 4096),
                new FileEntry("big.bin", new string('3', 64), 9007199254740993),
                new FileEntry("wwwroot/dé/ü 1.txt", new string('2', 64), 0),
            ],
        };

        return ManifestBuilder.Sign(unsigned, signer);
    }

    private static string GoldenPath => Path.Combine(AppContext.BaseDirectory, "Golden", GoldenFileName);

    private static byte[] ReadGoldenBytes() => File.ReadAllBytes(GoldenPath);

    private static string ReadGoldenText() => Encoding.UTF8.GetString(ReadGoldenBytes());

    private static int FirstDifference(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        var common = Math.Min(expected.Length, actual.Length);
        for (var i = 0; i < common; i++)
        {
            if (expected[i] != actual[i])
            {
                return i;
            }
        }

        return expected.Length == actual.Length ? -1 : common;
    }

    [Fact]
    public void Serialize_FixedManifest_MatchesGoldenBytes()
    {
        var golden = ReadGoldenBytes();
        var actual = CanonicalJson.SerializeToUtf8(BuildSignedFixture());

        var offset = FirstDifference(golden, actual);

        Assert.True(
            offset < 0,
            $"Serialized manifest differs from {GoldenFileName} at byte offset {offset} " +
            $"(golden length {golden.Length}, actual length {actual.Length}).");
    }

    [Fact]
    public void Golden_ParsesAndVerifiesWithPublicKey()
    {
        var manifest = ManifestSerializer.Parse(ReadGoldenText());
        var verifier = new Verifier(new Ed25519Verifier(new Ed25519PublicKeyParameters(Convert.FromHexString(PublicKeyHex))));

        Assert.Equal(SignatureStatus.Valid, verifier.CheckSignature(manifest));
    }

    [Fact]
    public void Golden_SigningPayload_IsGoldenWithoutSignatureProperty()
    {
        var text = ReadGoldenText();
        var node = JsonNode.Parse(text)!.AsObject();
        Assert.True(node.Remove("signature"));

        var manifest = ManifestSerializer.Parse(text);

        Assert.Equal(CanonicalJson.Canonicalize(node), ManifestSerializer.GetSigningPayload(manifest));
    }

    [Fact]
    public void Golden_HasNoBomNoWhitespaceAndLiteralNonAscii()
    {
        var bytes = ReadGoldenBytes();

        Assert.Equal((byte)'{', bytes[0]);

        var inString = false;
        var escaped = false;
        for (var i = 0; i < bytes.Length; i++)
        {
            var b = bytes[i];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (b == '\\')
                {
                    escaped = true;
                }
                else if (b == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (b == '"')
            {
                inString = true;
            }
            else
            {
                Assert.False(
                    b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n',
                    $"Insignificant whitespace 0x{b:X2} outside a string at byte offset {i}.");
            }
        }

        var expected = Encoding.UTF8.GetBytes("wwwroot/dé/ü 1.txt");
        Assert.True(
            bytes.AsSpan().IndexOf(expected) >= 0,
            "Non-ASCII file name is not written as literal UTF-8 bytes.");
    }

    [Fact]
    public void Golden_TopLevelKeyOrder_IsOrdinal()
    {
        var node = JsonNode.Parse(ReadGoldenText())!.AsObject();

        var keys = node.Select(p => p.Key).ToArray();

        Assert.Equal(["build", "createdAt", "files", "formatVersion", "sbom", "signature", "tool"], keys);
    }

    [Fact]
    public void Golden_CreatedAt_IsIso8601UtcSeconds()
    {
        var text = ReadGoldenText();
        var node = JsonNode.Parse(text)!.AsObject();

        Assert.Equal("2026-01-02T03:04:05+00:00", node["createdAt"]!.GetValue<string>());
        Assert.Contains("\"createdAt\":\"2026-01-02T03:04:05+00:00\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Docs_MentionEveryPropertyInGolden()
    {
        var root = FindRepoRoot();
        var docs = File.ReadAllText(Path.Combine(root, "docs", "manifest-format.md"), Encoding.UTF8);

        var names = new SortedSet<string>(StringComparer.Ordinal);
        CollectPropertyNames(JsonNode.Parse(ReadGoldenText()), names);

        foreach (var name in names)
        {
            Assert.True(
                docs.Contains($"`{name}`", StringComparison.Ordinal),
                $"Property '{name}' occurs in {GoldenFileName} but is not documented in backticks in docs/manifest-format.md.");
        }
    }

    private static void CollectPropertyNames(JsonNode? node, ISet<string> names)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var pair in obj)
                {
                    names.Add(pair.Key);
                    CollectPropertyNames(pair.Value, names);
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    CollectPropertyNames(item, names);
                }

                break;
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "release-artifact-attest.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("release-artifact-attest.slnx was not found above the test output directory.");
    }
}
