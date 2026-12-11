namespace ReleaseArtifactAttest.Tests;

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "attest-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Write(string relative, string content)
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public string Sub(string name)
    {
        var full = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(full);
        return full;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>
/// A fact that is reported as skipped on Windows, where creating symbolic links needs elevated rights.
/// </summary>
internal sealed class UnixOnlyFactAttribute : FactAttribute
{
    public UnixOnlyFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "Symbolic link tests run on Unix only.";
        }
    }
}

internal sealed class FakeGitProvider(GitInfo info) : IGitProvider
{
    public int Calls { get; private set; }

    public GitReadOptions? LastOptions { get; private set; }

    public GitInfo Read(string workingDirectory)
    {
        Calls++;
        return info;
    }

    public GitInfo Read(string workingDirectory, GitReadOptions options)
    {
        LastOptions = options;
        return Read(workingDirectory);
    }
}

internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal static class Fixtures
{
    public static readonly GitInfo Git = new("0123456789abcdef0123456789abcdef01234567", "v1.2.3", false);

    public static void PopulatePublish(TempDir dir, string root = "")
    {
        dir.Write(System.IO.Path.Combine(root, "app.deps.json"), """{"runtimeTarget":{"name":".NETCoreApp,Version=v10.0/linux-x64"}}""");
        dir.Write(System.IO.Path.Combine(root, "app.runtimeconfig.json"), """{"runtimeOptions":{"framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}""");
        dir.Write(System.IO.Path.Combine(root, "appsettings.json"), """{"Logging":{}}""");
        dir.Write(System.IO.Path.Combine(root, "wwwroot", "index.html"), "<html></html>");
    }

    public static ManifestBuilder Builder(GitInfo? git = null) =>
        new(new BuildContextReader(new FakeGitProvider(git ?? Git), () => "10.0.100"),
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, 123, TimeSpan.Zero)));
}
