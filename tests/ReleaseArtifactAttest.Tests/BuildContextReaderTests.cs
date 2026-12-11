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
    public void ReadRuntimeVersion_FrameworksArray_PrefersNetCoreApp()
    {
        using var dir = new TempDir();
        dir.Write("app.runtimeconfig.json", """
            {"runtimeOptions":{"tfm":"net10.0","frameworks":[
                {"name":"Microsoft.AspNetCore.App","version":"10.0.1"},
                {"name":"Microsoft.NETCore.App","version":"10.0.0"}]}}
            """);

        Assert.Equal("runtime 10.0.0", BuildContextReader.ReadRuntimeVersion(dir.Path));
    }

    [Fact]
    public void ReadRuntimeVersion_FrameworksArrayWithoutNetCoreApp_TakesFirst()
    {
        using var dir = new TempDir();
        dir.Write("app.runtimeconfig.json", """
            {"runtimeOptions":{"frameworks":[
                {"name":"Microsoft.WindowsDesktop.App","version":"10.0.2"}]}}
            """);

        Assert.Equal("runtime 10.0.2", BuildContextReader.ReadRuntimeVersion(dir.Path));
    }

    [Fact]
    public void ReadRuntimeVersion_IncludedFrameworks_SelfContained()
    {
        using var dir = new TempDir();
        dir.Write("app.runtimeconfig.json", """
            {"runtimeOptions":{"includedFrameworks":[
                {"name":"Microsoft.NETCore.App","version":"10.0.0"}]}}
            """);

        Assert.Equal("runtime 10.0.0", BuildContextReader.ReadRuntimeVersion(dir.Path));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"runtimeOptions":5}""")]
    [InlineData("""{"runtimeOptions":{"framework":"x"}}""")]
    [InlineData("""{"runtimeOptions":{"framework":{"version":10}}}""")]
    [InlineData("""{"runtimeOptions":{"framework":{"version":null}}}""")]
    [InlineData("""{"runtimeOptions":{"includedFrameworks":[1]}}""")]
    [InlineData("{ not json")]
    public void ReadRuntimeVersion_UnexpectedShape_ReturnsNull(string contents)
    {
        using var dir = new TempDir();
        dir.Write("app.runtimeconfig.json", contents);

        Assert.Null(BuildContextReader.ReadRuntimeVersion(dir.Path));
    }

    [Fact]
    public void ReadRuntimeVersion_NoFile_ReturnsNull()
    {
        using var dir = new TempDir();

        Assert.Null(BuildContextReader.ReadRuntimeVersion(dir.Path));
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

    [Theory]
    [InlineData("[]")]
    [InlineData("\"x\"")]
    [InlineData("""{"runtimeTarget":"x"}""")]
    [InlineData("""{"runtimeTarget":{"name":5}}""")]
    [InlineData("""{"runtimeTarget":{"name":""}}""")]
    [InlineData("""{"runtimeTarget":null}""")]
    public void ReadDepsTarget_UnexpectedShape_ReturnsNulls(string contents)
    {
        using var dir = new TempDir();
        dir.Write("app.deps.json", contents);

        Assert.Equal((null, null), BuildContextReader.ReadDepsTarget(dir.Path));
    }

    [Fact]
    public void ReadDepsTarget_TrailingSlash_HasNullRid()
    {
        using var dir = new TempDir();
        dir.Write("app.deps.json", """{"runtimeTarget":{"name":".NETCoreApp,Version=v10.0/"}}""");

        Assert.Equal((".NETCoreApp,Version=v10.0", null), BuildContextReader.ReadDepsTarget(dir.Path));
    }

    [Fact]
    public void ReadDepsTarget_PrefersDepsWithMatchingRuntimeConfig()
    {
        using var dir = new TempDir();
        dir.Write("Aaa.Plugin.deps.json", """{"runtimeTarget":{"name":".NETStandard,Version=v2.0"}}""");
        dir.Write("MyApp.deps.json", """{"runtimeTarget":{"name":".NETCoreApp,Version=v10.0/win-x64"}}""");
        dir.Write("MyApp.runtimeconfig.json", "{}");

        var (tfm, rid) = BuildContextReader.ReadDepsTarget(dir.Path);

        Assert.Equal(".NETCoreApp,Version=v10.0", tfm);
        Assert.Equal("win-x64", rid);
    }

    [Fact]
    public void ReadDepsTarget_NoDepsFile_ReturnsNulls()
    {
        using var dir = new TempDir();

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
