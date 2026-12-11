namespace ReleaseArtifactAttest.Tests;

public class GitCliProviderTests
{
    private static GitInfo ReadWithin(GitCliProvider provider, string workingDirectory, TimeSpan limit)
    {
        var task = Task.Run(() => provider.Read(workingDirectory));
        Assert.True(task.Wait(limit), $"Read did not return within {limit}.");
        return task.Result;
    }

    private static string WriteScript(TempDir dir, string body)
    {
        var path = System.IO.Path.Combine(dir.Path, "fake-git.sh");
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    [UnixOnlyFact]
    public void Read_ScriptFloodsStderr_DoesNotDeadlock()
    {
        using var dir = new TempDir();
        var script = WriteScript(dir, """
            head -c 1048576 /dev/zero | tr '\0' 'x' >&2
            echo abc123
            """);

        var info = ReadWithin(new GitCliProvider(script, TimeSpan.FromSeconds(30)), dir.Path, TimeSpan.FromSeconds(10));

        Assert.Equal("abc123", info.Commit);
    }

    [UnixOnlyFact]
    public void Read_HangingProcess_TimesOutAndReturnsEmpty()
    {
        using var dir = new TempDir();
        var script = WriteScript(dir, "sleep 30");

        var info = ReadWithin(new GitCliProvider(script, TimeSpan.FromSeconds(1)), dir.Path, TimeSpan.FromSeconds(10));

        Assert.Equal(new GitInfo(null, null, null), info);
    }

    [UnixOnlyFact]
    public void Read_NonZeroExit_ReturnsEmpty()
    {
        using var dir = new TempDir();
        var script = WriteScript(dir, "exit 128");

        var info = ReadWithin(new GitCliProvider(script, TimeSpan.FromSeconds(30)), dir.Path, TimeSpan.FromSeconds(10));

        Assert.Equal(new GitInfo(null, null, null), info);
    }

    [Fact]
    public void Read_MissingExecutable_ReturnsEmpty()
    {
        using var dir = new TempDir();
        var provider = new GitCliProvider("definitely-not-git-" + Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(30));

        var info = provider.Read(dir.Path);

        Assert.Equal(new GitInfo(null, null, null), info);
    }

    [Fact]
    public void Read_MissingDirectory_ThrowsDirectoryNotFound()
    {
        using var dir = new TempDir();
        var missing = System.IO.Path.Combine(dir.Path, "does-not-exist");

        Assert.Throws<DirectoryNotFoundException>(() => new GitCliProvider().Read(missing));
    }
}
