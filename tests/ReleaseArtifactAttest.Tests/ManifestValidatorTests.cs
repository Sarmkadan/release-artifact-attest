using System.Text.Json.Nodes;

namespace ReleaseArtifactAttest.Tests;

public class ManifestValidatorTests
{
    private const string ValidHash = "0000000000000000000000000000000000000000000000000000000000000000";
    private const string OtherHash = "1111111111111111111111111111111111111111111111111111111111111111";

    public static TheoryData<string, string, long> InvalidEntries()
    {
        var data = new TheoryData<string, string, long>();
        foreach (var path in new[] { "", "../x", "a/../b", "/abs", "a\\b", "a//b", "./a", "C:/x" })
        {
            data.Add(path, ValidHash, 1);
        }

        data.Add("a", "abc", 1);
        data.Add("a", new string('A', 64), 1);
        data.Add("a", new string('a', 63), 1);
        data.Add("a", ValidHash, -1);
        return data;
    }

    [Theory]
    [MemberData(nameof(InvalidEntries))]
    public void Parse_InvalidFileEntry_ThrowsInvalidData(string path, string sha256, long size)
    {
        var json = Manifest([Entry(path, sha256, size)]);

        Assert.Throws<InvalidDataException>(() => ManifestSerializer.Parse(json));
    }

    [Fact]
    public void Parse_DuplicatePaths_ThrowsAndNamesThePath()
    {
        var json = Manifest([Entry("dup/x.txt", ValidHash), Entry("other.txt"), Entry("dup/x.txt", OtherHash)]);

        var ex = Assert.Throws<InvalidDataException>(() => ManifestSerializer.Parse(json));

        Assert.Contains("dup/x.txt", ex.Message);
    }

    [Fact]
    public void Parse_NullFileEntry_Throws()
    {
        var json = Manifest([null]);

        Assert.Throws<InvalidDataException>(() => ManifestSerializer.Parse(json));
    }

    [Fact]
    public void Parse_MissingPathMember_Throws()
    {
        var json = Manifest([Entry(path: null)]);

        Assert.Throws<InvalidDataException>(() => ManifestSerializer.Parse(json));
    }

    [Fact]
    public void Parse_SignatureWithoutValue_Throws()
    {
        var root = JsonNode.Parse(Manifest([Entry("a.txt")]))!.AsObject();
        root["signature"] = new JsonObject { ["algorithm"] = "ed25519", ["keyId"] = "k" };

        Assert.Throws<InvalidDataException>(() => ManifestSerializer.Parse(root.ToJsonString()));
    }

    [Fact]
    public void Parse_SymlinkEntryWithoutDigest_Passes()
    {
        var link = Entry("current.json", sha256: null, size: null);
        link["linkTarget"] = "appsettings.json";

        var manifest = ManifestSerializer.Parse(Manifest([link]));

        Assert.Equal("appsettings.json", manifest.Files[0].LinkTarget);
    }

    [Fact]
    public void Parse_ValidManifest_WithNestedUnicodePath_Passes()
    {
        var manifest = ManifestSerializer.Parse(Manifest([Entry("wwwroot/dé/ü 1.txt")]));

        Assert.Equal("wwwroot/dé/ü 1.txt", manifest.Files[0].Path);
    }

    [Fact]
    public void Parse_CreatedManifest_RoundTripsThroughSerializer()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir);
        var pair = KeyFiles.Generate(SignatureAlgorithms.Ed25519);
        var manifest = Fixtures.Builder().Create(new CreateOptions { PublishDirectory = dir.Path }, KeyFiles.LoadSigner(pair.PrivateKeyPem));

        var parsed = ManifestSerializer.Parse(ManifestSerializer.Serialize(manifest));

        Assert.Equal(manifest.Files.Count, parsed.Files.Count);
    }

    private static JsonObject Entry(string? path, string? sha256 = ValidHash, long? size = 1)
    {
        var entry = new JsonObject();
        if (path is not null)
        {
            entry["Path"] = path;
        }

        if (sha256 is not null)
        {
            entry["Sha256"] = sha256;
        }

        if (size is not null)
        {
            entry["Size"] = size.Value;
        }

        return entry;
    }

    private static string Manifest(JsonNode?[] files)
    {
        var root = new JsonObject
        {
            ["formatVersion"] = "1",
            ["build"] = new JsonObject(),
            ["files"] = new JsonArray(files),
        };
        return root.ToJsonString();
    }
}
