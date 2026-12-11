using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace ReleaseArtifactAttest.Tests;

public class CanonicalJsonTests
{
    [Fact]
    public void Canonicalize_SortsKeysRecursivelyAndStripsWhitespace()
    {
        var node = JsonNode.Parse("""{ "b": 1, "a": { "z": true, "y": [ {"d":1,"c":2} ] } }""");

        var text = System.Text.Encoding.UTF8.GetString(CanonicalJson.Canonicalize(node));

        Assert.Equal("""{"a":{"y":[{"c":2,"d":1}],"z":true},"b":1}""", text);
    }

    [Fact]
    public void Canonicalize_OmitsNullProperties()
    {
        var node = JsonNode.Parse("""{"a":null,"b":"x"}""");
        Assert.Equal("""{"b":"x"}""", System.Text.Encoding.UTF8.GetString(CanonicalJson.Canonicalize(node)));
    }

    [Fact]
    public void Serialize_SameManifestTwice_IsByteIdentical()
    {
        var manifest = new ReleaseManifest
        {
            CreatedAt = DateTimeOffset.UnixEpoch,
            Build = new BuildContext { GitCommit = "abc" },
            Files = [new FileEntry("a", "00", 1)],
        };

        Assert.Equal(CanonicalJson.SerializeToUtf8(manifest), CanonicalJson.SerializeToUtf8(manifest with { }));
    }

    [Fact]
    public void Serialize_NonAsciiPath_IsNotEscaped()
    {
        var text = CanonicalJson.Serialize(new FileEntry("dé/ü.txt", "00", 1));
        Assert.Contains("dé/ü.txt", text);
    }

    [Fact]
    public void Canonicalize_KeysDifferingOnlyByCase_AndNonAsciiKeys_AreSortedOrdinally()
    {
        // Ordinal (UTF-16 code unit) order: 'A' < 'B' < 'a' < 'b' < 'é' < '中' < U+D83D (emoji high surrogate) < U+FF5E.
        var node = JsonNode.Parse("""{"b":1,"中":2,"A":3,"\uD83D\uDE00":4,"a":5,"é":6,"B":7,"～":8}""");

        var text = Encoding.UTF8.GetString(CanonicalJson.Canonicalize(node));

        // Supplementary-plane characters are written as an escaped UTF-16 surrogate pair.
        Assert.Equal("""{"A":3,"B":7,"a":5,"b":1,"é":6,"中":2,"\uD83D\uDE00":4,"～":8}""", text);
    }

    [Fact]
    public void Canonicalize_EscapesControlCharactersQuotesBackslashesAndLineSeparators()
    {
        var value = "a\"b\\c\u0000\u0001\u001f\b\t\n\f\r\u007f\u2028\u2029/";

        var text = Encoding.UTF8.GetString(CanonicalJson.Canonicalize(JsonValue.Create(value)));

        Assert.Equal("\"a\\\"b\\\\c\\u0000\\u0001\\u001F\\b\\t\\n\\f\\r\\u007F\\u2028\\u2029/\"", text);
    }

    [Fact]
    public void Canonicalize_LoneSurrogate_IsRejectedInsteadOfRewritten()
    {
        Assert.Throws<InvalidDataException>(() => CanonicalJson.Canonicalize(JsonValue.Create("x\uD800y")));
        Assert.Throws<InvalidDataException>(() => CanonicalJson.Canonicalize(JsonValue.Create("\uDC00")));
        Assert.Throws<InvalidDataException>(() => CanonicalJson.Canonicalize(new JsonObject { ["k\uD83D"] = 1 }));
        Assert.Throws<InvalidDataException>(() => CanonicalJson.Serialize(new FileEntry("bad\uD800", "00", 1)));
    }

    [Fact]
    public void Canonicalize_ValidSurrogatePair_IsWrittenAsEscapedPair()
    {
        var text = Encoding.UTF8.GetString(CanonicalJson.Canonicalize(JsonValue.Create("🚀")));

        Assert.Equal("\"\\uD83D\\uDE80\"", text);
    }

    [Fact]
    public void Serialize_LargeSizes_RoundTripThroughFileEntryWithoutLoss()
    {
        long[] sizes = [9007199254740993L, long.MaxValue, 1L << 62];
        foreach (var size in sizes)
        {
            var json = CanonicalJson.Serialize(new FileEntry("big.bin", new string('0', 64), size));

            Assert.Contains(size.ToString(CultureInfo.InvariantCulture), json);
            Assert.Equal(size, CanonicalJson.Deserialize<FileEntry>(json).Size);
        }
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("ar-SA")]
    public void Serialize_DateTimeOffset_IsStableIsoFormatWhateverTheCulture(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var created = new DateTimeOffset(2026, 12, 1, 10, 0, 0, 123, TimeSpan.Zero);
            var manifest = new ReleaseManifest { CreatedAt = created, Build = new BuildContext(), Files = [] };
            var invariant = Encoding.UTF8.GetString(CanonicalJson.SerializeToUtf8(manifest));

            CultureInfo.CurrentCulture = new CultureInfo(culture);
            var localized = Encoding.UTF8.GetString(CanonicalJson.SerializeToUtf8(manifest));

            Assert.Equal(invariant, localized);
            Assert.Contains("\"createdAt\":\"2026-12-01T10:00:00.123+00:00\"", localized);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Canonicalize_OfCanonicalOutput_IsIdempotent()
    {
        var manifest = new ReleaseManifest
        {
            CreatedAt = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            Build = new BuildContext { GitCommit = "abc \"\\", NonDeterministic = ["x\u0001.dll"] },
            Files =
            [
                new FileEntry("Lib.dll", "00", 9007199254740993L),
                new FileEntry("lib.dll", null, null, "../Lib.dll"),
                new FileEntry("😀 dir/ü x", "11", 0),
            ],
        };

        var first = CanonicalJson.SerializeToUtf8(manifest);
        var second = CanonicalJson.Canonicalize(JsonNode.Parse(first));
        var third = CanonicalJson.Canonicalize(JsonNode.Parse(second));

        Assert.Equal(first, second);
        Assert.Equal(second, third);
        Assert.Equal(first, CanonicalJson.SerializeToUtf8(CanonicalJson.Deserialize<ReleaseManifest>(
            Encoding.UTF8.GetString(first))));
    }

    [Fact]
    public void Manifest_WithSlashesSpacesAndEmojiInPaths_VerifiesAfterSaveAndLoad()
    {
        using var dir = new TempDir();
        using var output = new TempDir();
        Fixtures.PopulatePublish(dir);
        dir.Write("bin dir/🚀 app.dll", "dll");
        dir.Write("wwwroot/assets/😀 logo.svg", "<svg/>");
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, KeyFiles.LoadSigner(pair.PrivateKeyPem));
        var path = Path.Combine(output.Path, "release manifest 🚀.json");

        ManifestSerializer.Save(manifest, path);
        var loaded = ManifestSerializer.Load(path);

        Assert.Contains(loaded.Files, f => f.Path == "bin dir/🚀 app.dll");
        Assert.Contains(loaded.Files, f => f.Path == "wwwroot/assets/😀 logo.svg");
        var result = new Verifier(KeyFiles.LoadVerifier(pair.PublicKeyPem)).Verify(loaded, dir.Path);
        Assert.True(result.Success);
    }
}
