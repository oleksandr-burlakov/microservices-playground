using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Shared.Chaos;

public class ChaosMonkey(IOptions<ChaosOptions> options, ILogger<ChaosMonkey> logger)
{
    private readonly ChaosOptions _options = options.Value;

    /// <summary>One random roll, so failure, delay and normal processing are mutually exclusive.</summary>
    public ChaosOutcome Roll()
    {
        if (!_options.Enabled)
            return ChaosOutcome.None;

        var roll = Random.Shared.NextDouble();

        if (roll < _options.FailureRate)
            return ChaosOutcome.Failure;

        return roll < _options.FailureRate + _options.DelayRate ? ChaosOutcome.Delay : ChaosOutcome.None;
    }

    /// <summary>
    /// Rolls and waits if the outcome is a delay. A failure is only reported: each caller turns it into
    /// its own kind of error.
    /// </summary>
    public async Task<ChaosOutcome> ApplyAsync(string target, CancellationToken cancellationToken)
    {
        var outcome = Roll();

        switch (outcome)
        {
            case ChaosOutcome.Delay:
                var delayMs = Random.Shared.Next(_options.MinDelayMs, _options.MaxDelayMs + 1);
                logger.LogWarning("Chaos: delaying {Target} by {DelayMs} ms", target, delayMs);
                await Task.Delay(delayMs, cancellationToken);
                break;
            case ChaosOutcome.Failure:
                logger.LogWarning("Chaos: failing {Target}", target);
                break;
        }

        return outcome;
    }
}
