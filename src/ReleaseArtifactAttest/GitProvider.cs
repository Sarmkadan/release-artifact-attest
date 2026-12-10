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
    public GitInfo Read(string workingDirectory)
    {
        var commit = Run(workingDirectory, "rev-parse HEAD");
        if (commit is null)
        {
            return new GitInfo(null, null, null);
        }

        var tag = Run(workingDirectory, "describe --tags --exact-match HEAD");
        var status = Run(workingDirectory, "status --porcelain");
        return new GitInfo(commit, string.IsNullOrEmpty(tag) ? null : tag, status is null ? null : status.Length > 0);
    }

    private static string? Run(string workingDirectory, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 ? output.Trim() : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
