namespace E2E.Tests.Infrastructure;

public static class Poll
{
    /// <summary>Repeats <paramref name="condition"/> every second until it is true, or fails after <paramref name="timeout"/>.</summary>
    public static async Task UntilAsync(
        Func<Task<bool>> condition,
        TimeSpan timeout,
        string description,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (await condition())
                return;

            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException($"Gave up after {timeout.TotalSeconds:0} s waiting for: {description}");

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
    }
}
