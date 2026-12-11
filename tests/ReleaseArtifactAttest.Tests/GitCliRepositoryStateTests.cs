using System.Diagnostics;

namespace ReleaseArtifactAttest.Tests;

public class GitCliRepositoryStateTests
{
    private static readonly string[] TagsOnHead = ["v1.0.0", "v1.0.1"];

    [GitRequiredFact]
    public void Read_NotARepository_ReturnsAllNulls()
    {
        using var dir = new TempDir();

        var info = new GitCliProvider().Read(dir.Path);

        Assert.Equal(new GitInfo(null, null, null), info);
    }

    [GitRequiredFact]
    public void Read_RepositoryWithoutCommits_ReturnsNullCommit()
    {
        using var dir = new TempDir();
        Git(dir.Path, "init", "-q");

        var info = new GitCliProvider().Read(dir.Path);

        Assert.Equal(new GitInfo(null, null, null), info);
    }

    [GitRequiredFact]
    public void Read_CleanCommit_ReturnsFortyHexCommitNoTagNotDirty()
    {
        using var dir = new TempDir();
        InitWithCommit(dir);

        var info = new GitCliProvider().Read(dir.Path);

        Assert.NotNull(info.Commit);
        Assert.Matches("^[0-9a-f]{40}$", info.Commit);
        Assert.Equal(Git(dir.Path, "rev-parse", "HEAD"), info.Commit);
        Assert.Null(info.Tag);
        Assert.False(info.Dirty);
    }

    [GitRequiredFact]
    public void Read_ExactTag_ReturnsTag()
    {
        using var dir = new TempDir();
        InitWithCommit(dir);
        Git(dir.Path, "tag", "v1.0.0");

        var info = new GitCliProvider().Read(dir.Path);

        Assert.Equal("v1.0.0", info.Tag);
    }

    [GitRequiredFact]
    public void Read_AnnotatedTag_ReturnsTag()
    {
        using var dir = new TempDir();
        InitWithCommit(dir);
        Git(dir.Path, "tag", "-a", "v1.0.0", "-m", "release 1.0.0");

        var info = new GitCliProvider().Read(dir.Path);

        Assert.Equal("v1.0.0", info.Tag);
    }

    [GitRequiredFact]
    public void Read_TwoTagsOnHead_ReturnsOneOfThem()
    {
        using var dir = new TempDir();
        InitWithCommit(dir);
        Git(dir.Path, "tag", "v1.0.0");
        Git(dir.Path, "tag", "v1.0.1");

        var info = new GitCliProvider().Read(dir.Path);

        // "git describe --exact-match" picks one of the tags on HEAD; the choice is git's, so only membership is asserted.
        Assert.Contains(info.Tag, TagsOnHead);
    }

    [GitRequiredFact]
    public void Read_TagOnPreviousCommitOnly_ReturnsNullTag()
    {
        using var dir = new TempDir();
        InitWithCommit(dir);
        Git(dir.Path, "tag", "v1.0.0");
        dir.Write("app.txt", "second");
        Git(dir.Path, "commit", "-q", "-am", "second");

        var info = new GitCliProvider().Read(dir.Path);

        Assert.NotNull(info.Commit);
        Assert.Null(info.Tag);
    }

    [GitRequiredFact]
    public void Read_ModifiedTrackedFile_IsDirty()
    {
        using var dir = new TempDir();
        InitWithCommit(dir);
        dir.Write("app.txt", "changed");

        var info = new GitCliProvider().Read(dir.Path);

        Assert.True(info.Dirty);
    }

    [GitRequiredFact]
    public void Read_UntrackedFileOnly_IsDirty()
    {
        using var dir = new TempDir();
        InitWithCommit(dir);
        dir.Write("build/output.bin", "untracked");

        var info = new GitCliProvider().Read(dir.Path);

        // Current behaviour: with default options, untracked files count as dirty.
        // A queued task may change this default; update this assertion together with that change.
        Assert.True(info.Dirty);
    }

    [GitRequiredFact]
    public void Read_SubdirectoryOfRepo_ReadsRepoState()
    {
        using var dir = new TempDir();
        InitWithCommit(dir);
        dir.Write("src/Program.cs", "class P {}");
        Git(dir.Path, "add", "src/Program.cs");
        Git(dir.Path, "commit", "-q", "-m", "add program");
        var src = System.IO.Path.Combine(dir.Path, "src");
        var provider = new GitCliProvider();

        var clean = provider.Read(src);

        Assert.Equal(Git(dir.Path, "rev-parse", "HEAD"), clean.Commit);
        Assert.False(clean.Dirty);

        dir.Write("src/Program.cs", "class Q {}");

        var modified = provider.Read(src);

        Assert.Equal(clean.Commit, modified.Commit);
        Assert.True(modified.Dirty);
    }

    private static void InitWithCommit(TempDir dir)
    {
        Git(dir.Path, "init", "-q");
        dir.Write("app.txt", "initial");
        Git(dir.Path, "add", "app.txt");
        Git(dir.Path, "commit", "-q", "-m", "initial");
    }

    /// <summary>
    /// Runs git with fixed identity and signing settings; fails the test with git's stderr on a non-zero exit code.
    /// </summary>
    private static string Git(string workingDirectory, params string[] arguments)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        string[] configuration = ["-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false"];
        foreach (var argument in configuration.Concat(arguments))
        {
            psi.ArgumentList.Add(argument);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start git.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        var output = stdout.GetAwaiter().GetResult();
        var error = stderr.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            Assert.Fail($"git {string.Join(' ', arguments)} exited with {process.ExitCode}: {error}");
        }

        return output.Trim();
    }
}
