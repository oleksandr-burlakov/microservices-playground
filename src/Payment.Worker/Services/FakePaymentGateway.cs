using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Payment.Worker.Models;
using Payment.Worker.Configuration.Options;
using Shared.Contracts.SharedModels;

namespace Payment.Worker.Services;

public interface IPaymentGateway
{
    /// <summary>Calling again with the same <paramref name="idempotencyKey"/> returns the first outcome instead of charging again.</summary>
    Task<PaymentOutcome> ChargeAsync(Guid idempotencyKey, Money amount, CancellationToken cancellationToken);

    /// <summary>Asks what happened to the charge made with this key. Throws when the gateway cannot be reached.</summary>
    Task<ChargeStatus> GetChargeStatusAsync(Guid idempotencyKey, CancellationToken cancellationToken);
}

public class FakePaymentGateway(IOptions<PaymentOptions> options, Random random) : IPaymentGateway
{
    private readonly PaymentOptions _options = options.Value;

    // Stands in for what a real provider stores per idempotency key. In memory only: a restart forgets it.
    private readonly ConcurrentDictionary<Guid, PaymentOutcome> _outcomes = new();

    public async Task<PaymentOutcome> ChargeAsync(Guid idempotencyKey, Money amount, CancellationToken cancellationToken)
    {
        if (_options.DelayMilliseconds > 0)
            await Task.Delay(_options.DelayMilliseconds, cancellationToken);

        return _outcomes.GetOrAdd(idempotencyKey, _ => Decide(amount));
    }

    public Task<ChargeStatus> GetChargeStatusAsync(Guid idempotencyKey, CancellationToken cancellationToken)
    {
        var status = _outcomes.TryGetValue(idempotencyKey, out var outcome)
            ? outcome.Succeeded ? ChargeStatus.Completed : ChargeStatus.Declined
            : ChargeStatus.NotFound;
        return Task.FromResult(status);
    }

    private PaymentOutcome Decide(Money amount)
    {
        if (amount.Amount > _options.DeclineAbove)
            return new PaymentOutcome(false, "Amount over the limit");

        if (random.NextDouble() < _options.FailureRate)
            return new PaymentOutcome(false, "Card declined");

        return new PaymentOutcome(true);
    }
}
