using System.Collections.Concurrent;

namespace Order.API.IntegrationTests.TestDoubles;

/// <summary>Everything the saga sent to the workers' queues.</summary>
public sealed class CommandLog
{
    private readonly ConcurrentQueue<object> _received = new();

    public void Add(object command) => _received.Enqueue(command);

    public bool Has<T>(Func<T, bool> predicate) where T : class => _received.OfType<T>().Any(predicate);

    public int Count<T>(Func<T, bool> predicate) where T : class => _received.OfType<T>().Count(predicate);

    public async Task<T> WaitForAsync<T>(Func<T, bool> predicate, CancellationToken cancellationToken) where T : class
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            while (true)
            {
                var match = _received.OfType<T>().FirstOrDefault(predicate);
                if (match is not null)
                    return match;

                await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"{typeof(T).Name} was not sent by the saga in 30 s.");
        }
    }
}
