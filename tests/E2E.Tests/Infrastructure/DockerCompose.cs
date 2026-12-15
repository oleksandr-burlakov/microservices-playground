using System.Diagnostics;

namespace E2E.Tests.Infrastructure;

/// <summary>
/// Thin wrapper around the <c>docker compose</c> CLI for the E2E stack.
/// Playwright can't control containers, and the tests need to stop services and read the worker's logs.
/// </summary>
public static class DockerCompose
{
    private const string ProjectName = "microservices-e2e";

    private static readonly string RepoRoot = FindRepoRoot();

    public static Task StopAsync(string service, CancellationToken cancellationToken) =>
        RunAsync(["stop", service], cancellationToken);

    public static Task StartAsync(string service, CancellationToken cancellationToken) =>
        RunAsync(["start", service], cancellationToken);

    /// <summary>All log lines of a service, from every replica.</summary>
    public static Task<string> LogsAsync(string service, CancellationToken cancellationToken) =>
        RunAsync(["logs", "--no-color", service], cancellationToken);

    private static async Task<string> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("docker")
        {
            WorkingDirectory = RepoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in new[] { "compose", "-p", ProjectName, "-f", "compose.yaml", "-f", "compose.e2e.yaml" }.Concat(args))
            startInfo.ArgumentList.Add(arg);

        using var process = Process.Start(startInfo)
                            ?? throw new InvalidOperationException("Could not start the docker CLI.");

        // Read both streams while the process runs, so a full pipe can't block it.
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                $"docker compose {string.Join(' ', args)} failed with exit code {process.ExitCode}: {await error}");

        // `docker compose logs` writes the log lines to stdout; stderr only carries progress messages.
        return await output;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "compose.e2e.yaml")))
            dir = dir.Parent;

        return dir?.FullName
               ?? throw new InvalidOperationException("compose.e2e.yaml was not found in any parent folder of the test output.");
    }
}
