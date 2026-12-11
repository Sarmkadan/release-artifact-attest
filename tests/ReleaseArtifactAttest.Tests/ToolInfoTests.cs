using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ReleaseArtifactAttest.Tests;

public class ToolInfoTests
{
    private static readonly Regex SemVer = new(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant);

    [Fact]
    public void Version_HasNoBuildMetadataAndLooksLikeSemVer()
    {
        Assert.Matches(SemVer, ToolInfo.Version);
        Assert.DoesNotContain("+", ToolInfo.Version);
    }

    [Fact]
    public void Version_MatchesCsprojVersion()
    {
        var root = FindRepoRoot();
        var csproj = XDocument.Load(Path.Combine(root, "src", "ReleaseArtifactAttest", "ReleaseArtifactAttest.csproj"));
        var declared = csproj.Descendants("Version").Single().Value.Trim();

        Assert.Equal(declared, ToolInfo.Version);
    }

    [Fact]
    public void CliVersion_PrintsToolInfoVersion()
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var cli = new AttestCli(o, e);

        var code = cli.Run(["--version"]);

        Assert.Equal(0, code);
        Assert.Equal($"attest {ToolInfo.Version} (manifest format 1)" + Environment.NewLine, o.ToString());
    }

    [Fact]
    public void NewManifest_ToolDefaultsToProducerId()
    {
        var manifest = new ReleaseManifest { Build = new BuildContext(), Files = [] };

        Assert.Equal(ToolInfo.ProducerId, manifest.Tool);
    }

    [Fact]
    public void ParsedManifest_KeepsForeignToolString()
    {
        var manifest = ManifestSerializer.Parse("{\"formatVersion\":\"1\",\"tool\":\"release-artifact-attest/9.9.9\",\"build\":{},\"files\":[]}");

        Assert.Equal("release-artifact-attest/9.9.9", manifest.Tool);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "release-artifact-attest.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found above " + AppContext.BaseDirectory);
    }
}
