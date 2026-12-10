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
}
