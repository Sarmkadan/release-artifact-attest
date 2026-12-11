using System.Diagnostics;

namespace ReleaseArtifactAttest;

/// <summary>
/// Git state of the source tree a release was built from.
/// </summary>
public sealed record GitInfo(string? Commit, string? Tag, bool? Dirty);

/// <summary>
/// Supplies git metadata. Abstracted so tests never shell out.
/// </summary>
public interface IGitProvider
{
    GitInfo Read(string workingDirectory);
}

/// <summary>
/// Reads git metadata by invoking the local <c>git</c> executable. Returns empty info when git or a repository is unavailable.
/// </summary>
public sealed class GitCliProvider : IGitProvider
{
    private readonly string _executable;
    private readonly TimeSpan _timeout;

    /// <summary>
    /// Uses <c>git</c> from the PATH, allowing 30 seconds per invocation before it is killed.
    /// </summary>
    public GitCliProvider() : this("git", TimeSpan.FromSeconds(30))
    {
    }

    /// <summary>
    /// When <paramref name="timeout"/> elapses, the git process tree is killed and that query is treated as unavailable.
    /// </summary>
    internal GitCliProvider(string executable, TimeSpan timeout)
    {
        _executable = executable;
        _timeout = timeout;
    }

    /// <exception cref="DirectoryNotFoundException"><paramref name="workingDirectory"/> does not exist.</exception>
    public GitInfo Read(string workingDirectory)
    {
        if (!Directory.Exists(workingDirectory))
        {
            throw new DirectoryNotFoundException($"Source directory not found: {workingDirectory}");
        }

        var commit = Run(workingDirectory, "rev-parse", "HEAD");
        if (commit is null)
        {
            return new GitInfo(null, null, null);
        }

        var tag = Run(workingDirectory, "describe", "--tags", "--exact-match", "HEAD");
        var status = Run(workingDirectory, "--no-optional-locks", "status", "--porcelain");
        return new GitInfo(commit, string.IsNullOrEmpty(tag) ? null : tag, status is null ? null : status.Length > 0);
    }

    private string? Run(string workingDirectory, params string[] arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(_executable)
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = false,
                UseShellExecute = false,
            };
            foreach (var argument in arguments)
            {
                psi.ArgumentList.Add(argument);
            }

            psi.Environment["GIT_TERMINAL_PROMPT"] = "0";

            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            // Drain both pipes concurrently so a full stderr buffer cannot block git while stdout is being read.
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(_timeout))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }

            var output = stdout.GetAwaiter().GetResult();
            stderr.GetAwaiter().GetResult();
            return process.ExitCode == 0 ? output.Trim() : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
