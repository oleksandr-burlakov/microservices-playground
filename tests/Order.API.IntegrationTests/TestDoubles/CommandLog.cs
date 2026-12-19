using System.Collections.Concurrent;

namespace Order.API.IntegrationTests.TestDoubles;

/// <summary>Everything the saga sent to the workers' queues.</summary>
public sealed class CommandLog
{
    private readonly ConcurrentQueue<object> _received = new();
    private readonly ConcurrentQueue<FailRule> _failRules = new();

    public void Add(object command) => _received.Enqueue(command);

    /// <summary>The worker throws on matching commands, the given number of times, which makes MassTransit publish a real <c>Fault&lt;T&gt;</c>.</summary>
    public void FailWhen<T>(Func<T, bool> predicate, int times = int.MaxValue) where T : class =>
        _failRules.Enqueue(new FailRule(command => command is T typed && predicate(typed), times));

    /// <summary>Whether the worker should throw on this command; uses up one failure of the matching rule.</summary>
    public bool ShouldFail(object command)
    {
        foreach (var rule in _failRules)
        {
            if (rule.Matches(command) && rule.TryUse())
                return true;
        }

        return false;
    }

    private sealed class FailRule(Func<object, bool> matches, int times)
    {
        private int _remaining = times;

        public bool Matches(object command) => matches(command);

        public bool TryUse() => Interlocked.Decrement(ref _remaining) >= 0;
    }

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
