using System.Diagnostics;

namespace ReleaseArtifactAttest.IntegrationTests;

/// <summary>
/// A fact that runs only when the <c>ATTEST_INTEGRATION</c> environment variable is set to <c>1</c>.
/// </summary>
internal sealed class IntegrationFactAttribute : FactAttribute
{
    public IntegrationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("ATTEST_INTEGRATION") != "1")
        {
            Skip = "Set ATTEST_INTEGRATION=1 to run the publish integration tests.";
        }
    }
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "attest-integration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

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

internal static class Dotnet
{
    /// <summary>
    /// Runs <c>dotnet</c> with the given arguments and throws with its output when the exit code is not zero.
    /// </summary>
    public static void Run(string workingDirectory, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"dotnet {string.Join(' ', arguments)} failed with exit code {process.ExitCode}.\n{stdout.Result}\n{stderr}");
        }
    }
}

internal static class SampleApp
{
    /// <summary>
    /// Writes a minimal framework-dependent console project into <paramref name="directory"/>.
    /// </summary>
    public static void Write(string directory, bool deterministic)
    {
        File.WriteAllText(Path.Combine(directory, "SampleApp.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">

              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <Deterministic>{(deterministic ? "true" : "false")}</Deterministic>
              </PropertyGroup>

            </Project>
            """);
        File.WriteAllText(Path.Combine(directory, "Program.cs"), """
            System.Console.WriteLine("hello");
            """);
    }
}
