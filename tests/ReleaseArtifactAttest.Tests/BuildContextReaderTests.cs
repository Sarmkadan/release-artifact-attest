namespace ReleaseArtifactAttest.Tests;

public class BuildContextReaderTests
{
    [Fact]
    public void Read_UsesGitProviderAndDepsTarget()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir);
        var git = new FakeGitProvider(new GitInfo("deadbeef", null, true));
        var reader = new BuildContextReader(git, () => "10.0.100");

        var ctx = reader.Read(dir.Path, dir.Path, new ArtifactScanner().Scan(dir.Path));

        Assert.Equal(1, git.Calls);
        Assert.Equal("deadbeef", ctx.GitCommit);
        Assert.Null(ctx.GitTag);
        Assert.True(ctx.GitDirty);
        Assert.Equal("10.0.100", ctx.SdkVersion);
        Assert.Equal(".NETCoreApp,Version=v10.0", ctx.TargetFramework);
        Assert.Equal("linux-x64", ctx.RuntimeIdentifier);
    }

    [Fact]
    public void Read_NoSdkProbe_FallsBackToRuntimeConfig()
    {
        using var dir = new TempDir();
        Fixtures.PopulatePublish(dir);
        var reader = new BuildContextReader(new FakeGitProvider(Fixtures.Git), () => null);

        var ctx = reader.Read(dir.Path, dir.Path, []);

        Assert.Equal("runtime 10.0.0", ctx.SdkVersion);
    }

    [Fact]
    public void Read_PortableDeps_HasNoRid()
    {
        using var dir = new TempDir();
        dir.Write("app.deps.json", """{"runtimeTarget":{"name":".NETCoreApp,Version=v10.0"}}""");

        var (tfm, rid) = BuildContextReader.ReadDepsTarget(dir.Path);

        Assert.Equal(".NETCoreApp,Version=v10.0", tfm);
        Assert.Null(rid);
    }

    [Fact]
    public void Read_MalformedDeps_ReturnsNulls()
    {
        using var dir = new TempDir();
        dir.Write("app.deps.json", "{ not json");

        Assert.Equal((null, null), BuildContextReader.ReadDepsTarget(dir.Path));
    }

    [Fact]
    public void IsDeterministicAssembly_RealDeterministicBuild_ReturnsTrue()
    {
        // The library under test is built with <Deterministic>true</Deterministic>.
        var path = typeof(ArtifactScanner).Assembly.Location;
        Assert.True(BuildContextReader.IsDeterministicAssembly(path));
    }

    [Fact]
    public void Read_CountsManagedAssembliesAndSkipsFakeDll()
    {
        using var dir = new TempDir();
        File.Copy(typeof(ArtifactScanner).Assembly.Location, Path.Combine(dir.Path, "attest.dll"));
        dir.Write("native.dll", "not a pe file");
        var reader = new BuildContextReader(new FakeGitProvider(Fixtures.Git), () => "x");

        var ctx = reader.Read(dir.Path, dir.Path, new ArtifactScanner().Scan(dir.Path));

        Assert.Equal(1, ctx.Assemblies);
        Assert.Equal(1, ctx.DeterministicAssemblies);
        Assert.Empty(ctx.NonDeterministic);
    }
}
