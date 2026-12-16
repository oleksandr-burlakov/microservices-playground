using Microsoft.Extensions.Options;
using Payment.Worker.Models;
using Payment.Worker.Configuration.Options;
using Shared.Contracts.SharedModels;

namespace Payment.Worker.Services;

public interface IPaymentGateway
{
    Task<PaymentOutcome> ChargeAsync(Money amount, CancellationToken cancellationToken);
}

public class FakePaymentGateway(IOptions<PaymentOptions> options, Random random) : IPaymentGateway
{
    private readonly PaymentOptions _options = options.Value;

    public async Task<PaymentOutcome> ChargeAsync(Money amount, CancellationToken cancellationToken)
    {
        if (_options.DelayMilliseconds > 0)
            await Task.Delay(_options.DelayMilliseconds, cancellationToken);

        if (amount.Amount > _options.DeclineAbove)
            return new PaymentOutcome(false, "Amount over the limit");

        if (random.NextDouble() < _options.FailureRate)
            return new PaymentOutcome(false, "Card declined");

        return new PaymentOutcome(true);
    }
}
