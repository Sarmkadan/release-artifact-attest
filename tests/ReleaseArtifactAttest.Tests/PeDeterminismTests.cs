using System.Reflection;
using System.Reflection.Emit;

namespace ReleaseArtifactAttest.Tests;

public class PeDeterminismTests
{
    [Fact]
    public void IsDeterministicAssembly_EmittedAssemblyWithoutDebugDirectory_ReturnsFalse()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "legacy.dll");
        EmitAssembly(path);

        Assert.False(BuildContextReader.IsDeterministicAssembly(path));
    }

    [Fact]
    public void Read_NonDeterministicAssembly_IsListedAndCounted()
    {
        using var dir = new TempDir();
        EmitAssembly(Path.Combine(dir.Path, "legacy.dll"));
        File.Copy(typeof(ArtifactScanner).Assembly.Location, Path.Combine(dir.Path, "attest.dll"));
        var reader = new BuildContextReader(new FakeGitProvider(Fixtures.Git), () => "x");

        var ctx = reader.Read(dir.Path, dir.Path, new ArtifactScanner().Scan(dir.Path));

        Assert.Equal(2, ctx.Assemblies);
        Assert.Equal(1, ctx.DeterministicAssemblies);
        Assert.Equal(["legacy.dll"], ctx.NonDeterministic);
    }

    [Fact]
    public void IsDeterministicAssembly_EmptyFile_ReturnsNull()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "empty.dll");
        File.WriteAllBytes(path, []);

        Assert.Null(BuildContextReader.IsDeterministicAssembly(path));
    }

    [Fact]
    public void IsDeterministicAssembly_EveryTruncation_NeverThrows()
    {
        var image = File.ReadAllBytes(typeof(ArtifactScanner).Assembly.Location);
        var lengths = new List<int> { 1, 2, 63, 64, 127, 128, 255, 256, 511, 512, 1023, 1024, image.Length / 2, image.Length - 1 };
        var random = new Random(12345);
        for (var i = 0; i < 200; i++)
        {
            lengths.Add(random.Next(0, image.Length));
        }

        var failures = Probe(lengths.Select(length => ($"length {length}", image[..length])));

        Assert.Empty(failures);
    }

    [Fact]
    public void IsDeterministicAssembly_RandomByteFlipsInHeaders_NeverThrows()
    {
        var image = File.ReadAllBytes(typeof(ArtifactScanner).Assembly.Location);
        var random = new Random(54321);
        var cases = new List<(string, byte[])>();
        for (var i = 0; i < 300; i++)
        {
            var mutated = (byte[])image.Clone();
            var flips = random.Next(1, 5);
            for (var f = 0; f < flips; f++)
            {
                var position = random.Next(0, Math.Min(2048, mutated.Length));
                mutated[position] ^= (byte)random.Next(1, 256);
            }

            cases.Add(($"iteration {i}", mutated));
        }

        var failures = Probe(cases);

        Assert.Empty(failures);
    }

    [Fact]
    public void IsDeterministicAssembly_MzHeaderFollowedByGarbage_ReturnsNull()
    {
        using var dir = new TempDir();
        var random = new Random(777);
        var bytes = new byte[4096];
        random.NextBytes(bytes);
        bytes[0] = 0x4D;
        bytes[1] = 0x5A;
        var path = Path.Combine(dir.Path, "garbage.dll");
        File.WriteAllBytes(path, bytes);

        Assert.Null(BuildContextReader.IsDeterministicAssembly(path));
    }

    [Fact]
    public void Read_UppercaseExtension_IsCounted()
    {
        using var dir = new TempDir();
        File.Copy(typeof(ArtifactScanner).Assembly.Location, Path.Combine(dir.Path, "ATTEST.DLL"));
        var reader = new BuildContextReader(new FakeGitProvider(Fixtures.Git), () => "x");

        var ctx = reader.Read(dir.Path, dir.Path, new ArtifactScanner().Scan(dir.Path));

        Assert.Equal(1, ctx.Assemblies);
        Assert.Equal(1, ctx.DeterministicAssemblies);
        Assert.Empty(ctx.NonDeterministic);
    }

    [Fact]
    public void Read_NestedAssemblyPath_IsReportedWithForwardSlashes()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, "plugins", "x"));
        EmitAssembly(Path.Combine(dir.Path, "plugins", "x", "legacy.dll"));
        var reader = new BuildContextReader(new FakeGitProvider(Fixtures.Git), () => "x");

        var ctx = reader.Read(dir.Path, dir.Path, new ArtifactScanner().Scan(dir.Path));

        Assert.Equal(["plugins/x/legacy.dll"], ctx.NonDeterministic);
    }

    private static void EmitAssembly(string path)
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("legacy"), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule("legacy");
        var type = module.DefineType("Legacy.Widget", TypeAttributes.Public | TypeAttributes.Class);
        type.CreateType();
        assembly.Save(path);
    }

    private static List<string> Probe(IEnumerable<(string Label, byte[] Bytes)> cases)
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "probe.dll");
        var failures = new List<string>();
        foreach (var (label, bytes) in cases)
        {
            File.WriteAllBytes(path, bytes);
            try
            {
                BuildContextReader.IsDeterministicAssembly(path);
            }
            catch (Exception ex)
            {
                failures.Add($"{label}: {ex.GetType().FullName}");
            }
        }

        return failures;
    }
}
