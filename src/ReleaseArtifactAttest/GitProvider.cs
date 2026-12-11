using System.Diagnostics;

namespace ReleaseArtifactAttest;

/// <summary>
/// Git state of the source tree a release was built from.
/// </summary>
public sealed record GitInfo(string? Commit, string? Tag, bool? Dirty);

/// <summary>
/// Controls which working-tree changes count towards <see cref="GitInfo.Dirty"/>.
/// </summary>
/// <param name="IgnoreUntracked">When true, files that git does not track do not make the tree dirty.</param>
/// <param name="ExcludePaths">
/// Files or directories whose changes are ignored, absolute or relative to the process working directory.
/// Paths outside the repository and the repository root itself are ignored. Null or empty excludes nothing.
/// </param>
public sealed record GitReadOptions(bool IgnoreUntracked = false, IReadOnlyList<string>? ExcludePaths = null);

/// <summary>
/// Supplies git metadata. Abstracted so tests never shell out.
/// </summary>
public interface IGitProvider
{
    GitInfo Read(string workingDirectory);

    /// <summary>
    /// Implementations that cannot apply <paramref name="options"/> fall back to <see cref="Read(string)"/>.
    /// </summary>
    GitInfo Read(string workingDirectory, GitReadOptions options) => Read(workingDirectory);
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
    public GitInfo Read(string workingDirectory) => Read(workingDirectory, new GitReadOptions());

    /// <exception cref="DirectoryNotFoundException"><paramref name="workingDirectory"/> does not exist.</exception>
    public GitInfo Read(string workingDirectory, GitReadOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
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
        var excludes = ExcludePathspecs(workingDirectory, options.ExcludePaths);
        string? status = null;
        if (excludes is not null)
        {
            var arguments = new List<string> { "--no-optional-locks", "status", "--porcelain" };
            if (options.IgnoreUntracked)
            {
                arguments.Add("--untracked-files=no");
            }

            if (excludes.Count > 0)
            {
                arguments.Add("--");
                arguments.AddRange(excludes);
            }

            status = Run(workingDirectory, arguments.ToArray());
        }

        return new GitInfo(commit, string.IsNullOrEmpty(tag) ? null : tag, status is null ? null : status.Length > 0);
    }

    /// <summary>
    /// Returns one <c>:(exclude)</c> pathspec per path inside the repository, an empty list when there is nothing to exclude,
    /// or null when the repository root cannot be determined.
    /// </summary>
    private List<string>? ExcludePathspecs(string workingDirectory, IReadOnlyList<string>? paths)
    {
        var pathspecs = new List<string>();
        if (paths is null || paths.Count == 0)
        {
            return pathspecs;
        }

        var top = Run(workingDirectory, "rev-parse", "--show-toplevel");
        if (top is null)
        {
            return null;
        }

        foreach (var path in paths)
        {
            var relative = Path.GetRelativePath(top, Path.GetFullPath(path));
            if (relative == "." || relative == ".." || Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            // "top" resolves the pattern from the repository root whatever the working directory; "literal" stops glob characters in names from matching.
            pathspecs.Add(":(top,exclude,literal)" + relative.Replace(Path.DirectorySeparatorChar, '/'));
        }

        return pathspecs;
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
