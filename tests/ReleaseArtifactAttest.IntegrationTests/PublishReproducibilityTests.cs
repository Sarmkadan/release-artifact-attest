namespace ReleaseArtifactAttest.IntegrationTests;

/// <summary>
/// Publishes a generated app twice with the real SDK and checks the manifests produced by <c>attest create</c>.
/// Run with <c>ATTEST_INTEGRATION=1 dotnet test tests/ReleaseArtifactAttest.IntegrationTests</c>.
/// </summary>
public class PublishReproducibilityTests
{
    private const string Rid = "linux-x64";

    // The runtimeTarget name in SampleApp's deps.json, split at '/' into TFM and RID.
    private const string TargetFramework = ".NETCoreApp,Version=v10.0";

    [IntegrationFact]
    public void DeterministicPublish_TwoBuilds_AreReproducible()
    {
        using var root = new TempDir();
        var (left, right) = PublishAndCreate(root, deterministic: true);

        Assert.Equal(Rid, left.Build.RuntimeIdentifier);
        Assert.Equal(Rid, right.Build.RuntimeIdentifier);
        Assert.Equal(TargetFramework, left.Build.TargetFramework);
        Assert.True(left.Build.Assemblies > 0, "the publish output has no managed assemblies");
        Assert.Equal(left.Build.Assemblies, left.Build.DeterministicAssemblies);
        Assert.Empty(left.Build.NonDeterministic);

        var comparison = ManifestComparer.Compare(left, right);
        Assert.True(comparison.Reproducible, "file sets differ between two deterministic publishes");
    }

    [IntegrationFact]
    public void NonDeterministicPublish_IsReportedAsNonDeterministic()
    {
        using var root = new TempDir();
        var (left, right) = PublishAndCreate(root, deterministic: false);

        Assert.Equal(0, left.Build.DeterministicAssemblies);
        Assert.Equal(["SampleApp.dll"], left.Build.NonDeterministic);
        Assert.Equal(Rid, left.Build.RuntimeIdentifier);
        Assert.Equal(TargetFramework, left.Build.TargetFramework);

        var comparison = ManifestComparer.Compare(left, right);
        Assert.False(comparison.Reproducible);
    }

    private static (ReleaseManifest Left, ReleaseManifest Right) PublishAndCreate(TempDir root, bool deterministic)
    {
        var app = root.Sub("app");
        SampleApp.Write(app, deterministic);

        // One restore, then both publishes reuse its assets (project.assets.json). The Release intermediates are
        // cleared before each publish so every publish compiles again instead of copying the previous output.
        Dotnet.Run(app, "restore", "-r", Rid);
        var publishLeft = Path.Combine(root.Path, "publish-left");
        var publishRight = Path.Combine(root.Path, "publish-right");
        foreach (var publish in new[] { publishLeft, publishRight })
        {
            DeleteIfExists(Path.Combine(app, "bin"));
            DeleteIfExists(Path.Combine(app, "obj", "Release"));
            Dotnet.Run(app, "publish", "-r", Rid, "--no-self-contained", "--no-restore", "-o", publish);
        }

        var keyBase = Path.Combine(root.Path, "key");
        RunCli("keygen", "--alg", "ed25519", "--output", keyBase);
        var manifestLeft = Path.Combine(root.Path, "left.manifest.json");
        var manifestRight = Path.Combine(root.Path, "right.manifest.json");
        RunCli("create", publishLeft, "--key", keyBase + ".pem", "--source", app, "-o", manifestLeft);
        RunCli("create", publishRight, "--key", keyBase + ".pem", "--source", app, "-o", manifestRight);

        return (ManifestSerializer.Load(manifestLeft), ManifestSerializer.Load(manifestRight));
    }

    private static void DeleteIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static void RunCli(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = new AttestCli(output, error).Run(args);
        Assert.True(code == AttestCli.Ok, $"attest {string.Join(' ', args)} exited with {code}: {error}{output}");
    }
}
