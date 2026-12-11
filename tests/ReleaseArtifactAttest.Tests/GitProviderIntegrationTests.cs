using System.Diagnostics;

namespace ReleaseArtifactAttest.Tests;

public class GitProviderIntegrationTests
{
    [GitRequiredFact]
    public void Read_CleanRepository_ReportsNotDirty()
    {
        using var dir = new TempDir();
        InitRepository(dir);

        var info = new GitCliProvider().Read(dir.Path);

        Assert.NotNull(info.Commit);
        Assert.False(info.Dirty);
    }

    [GitRequiredFact]
    public void Read_UntrackedPublishDirectory_IsDirtyUnlessExcluded()
    {
        using var dir = new TempDir();
        InitRepository(dir);
        var publish = dir.Sub("publish");
        dir.Write("publish/app.dll", "binary");

        var provider = new GitCliProvider();

        Assert.True(provider.Read(dir.Path).Dirty);
        Assert.True(provider.Read(dir.Path, new GitReadOptions(IgnoreUntracked: false)).Dirty);
        Assert.False(provider.Read(dir.Path, new GitReadOptions(ExcludePaths: [publish])).Dirty);
    }

    [GitRequiredFact]
    public void Read_IgnoreUntracked_ModifiedTrackedFileIsDirty()
    {
        using var dir = new TempDir();
        InitRepository(dir);
        File.AppendAllText(Path.Combine(dir.Path, "app.txt"), "changed");

        var info = new GitCliProvider().Read(dir.Path, new GitReadOptions(IgnoreUntracked: true));

        Assert.True(info.Dirty);
    }

    [GitRequiredFact]
    public void Read_FromSubdirectory_ExcludePathsResolveFromRepositoryRoot()
    {
        using var dir = new TempDir();
        InitRepository(dir);
        var publish = dir.Sub("publish");
        var src = dir.Sub("src");
        dir.Write("publish/app.dll", "binary");
        dir.Write("src/Program.cs", "class P {}");
        var provider = new GitCliProvider();

        Assert.False(provider.Read(src, new GitReadOptions(ExcludePaths: [publish, src])).Dirty);
        Assert.True(provider.Read(src, new GitReadOptions(ExcludePaths: [publish])).Dirty);
    }

    private static void InitRepository(TempDir dir)
    {
        RunGit(dir.Path, "init", "-q");
        dir.Write("app.txt", "initial");
        RunGit(dir.Path, "add", "app.txt");
        RunGit(dir.Path, "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "initial");
    }

    private static void RunGit(string workingDirectory, params string[] arguments)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start git.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        stdout.GetAwaiter().GetResult();
        var error = stderr.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error}");
        }
    }
}

/// <summary>
/// A fact that is skipped when <c>git</c> cannot be started from the PATH.
/// </summary>
internal sealed class GitRequiredFactAttribute : FactAttribute
{
    public GitRequiredFactAttribute()
    {
        if (!IsGitAvailable())
        {
            Skip = "git is not available on PATH.";
        }
    }

    private static bool IsGitAvailable()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("git", "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (process is null)
            {
                return false;
            }

            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
