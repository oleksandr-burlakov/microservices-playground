namespace E2E.Tests.Infrastructure;

/// <summary>
/// The E2E tests need the whole stack running, so they only run when asked: <c>E2E=true dotnet test ...</c>.
/// Otherwise they show up as skipped and a normal <c>dotnet test</c> stays green without Docker.
/// </summary>
public static class E2EEnvironment
{
    public const string SkipReason = "E2E tests need the compose stack. Set E2E=true to run them (see compose.e2e.yaml).";

    public static bool Enabled =>
        string.Equals(Environment.GetEnvironmentVariable("E2E"), "true", StringComparison.OrdinalIgnoreCase);
}
