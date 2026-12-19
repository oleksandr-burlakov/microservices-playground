using Microsoft.Extensions.Options;
using Payment.Worker.Configuration.Options;
using Payment.Worker.Models;
using Payment.Worker.Services;
using Shared.Contracts.SharedModels;

namespace Payment.Worker.UnitTests.Services;

public class FakePaymentGatewayTests
{
    private static FakePaymentGateway CreateGateway(double failureRate, double nextRandom = 0.5, decimal declineAbove = 100m) =>
        CreateGateway(failureRate, new FixedRandom(nextRandom), declineAbove);

    private static FakePaymentGateway CreateGateway(double failureRate, Random random, decimal declineAbove = 100m) =>
        new(Microsoft.Extensions.Options.Options.Create(new PaymentOptions
        {
            DeclineAbove = declineAbove,
            FailureRate = failureRate,
            DelayMilliseconds = 0
        }), random);

    private static Money Eur(decimal amount) => new(amount, CurrencyCode.EUR);

    [Fact]
    public async Task Charge_AmountAtTheLimit_Succeeds()
    {
        var outcome = await CreateGateway(failureRate: 0).ChargeAsync(Guid.NewGuid(), Eur(100m), CancellationToken.None);

        Assert.True(outcome.Succeeded);
    }

    [Fact]
    public async Task Charge_AmountAboveTheLimit_IsDeclinedEvenWithoutRandomFailures()
    {
        var outcome = await CreateGateway(failureRate: 0).ChargeAsync(Guid.NewGuid(), Eur(100.01m), CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Equal("Amount over the limit", outcome.Reason);
    }

    [Fact]
    public async Task Charge_FailureRateOne_AlwaysDeclines()
    {
        var outcome = await CreateGateway(failureRate: 1, nextRandom: 0.999).ChargeAsync(Guid.NewGuid(), Eur(1m), CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Equal("Card declined", outcome.Reason);
    }

    [Fact]
    public async Task Charge_FailureRateZero_NeverDeclines()
    {
        var outcome = await CreateGateway(failureRate: 0, nextRandom: 0).ChargeAsync(Guid.NewGuid(), Eur(1m), CancellationToken.None);

        Assert.True(outcome.Succeeded);
    }

    [Theory]
    [InlineData(0.09, false)]
    [InlineData(0.10, true)]
    [InlineData(0.50, true)]
    public async Task Charge_RandomBelowFailureRate_Declines(double random, bool expectedSuccess)
    {
        var outcome = await CreateGateway(failureRate: 0.1, nextRandom: random).ChargeAsync(Guid.NewGuid(), Eur(1m), CancellationToken.None);

        Assert.Equal(expectedSuccess, outcome.Succeeded);
    }

    [Fact]
    public async Task Charge_SameKeyAgain_ReturnsTheFirstOutcome()
    {
        var random = new FixedRandom(0.9);
        var gateway = CreateGateway(failureRate: 0.5, random);
        var key = Guid.NewGuid();

        var first = await gateway.ChargeAsync(key, Eur(1m), CancellationToken.None);
        random.Value = 0.1;
        var retry = await gateway.ChargeAsync(key, Eur(1m), CancellationToken.None);
        var otherKey = await gateway.ChargeAsync(Guid.NewGuid(), Eur(1m), CancellationToken.None);

        Assert.True(first.Succeeded);
        Assert.Equal(first, retry);
        Assert.False(otherKey.Succeeded);
    }

    [Fact]
    public async Task ChargeStatus_ReportsWhatHappenedForTheKey()
    {
        var gateway = CreateGateway(failureRate: 0);
        Guid charged = Guid.NewGuid(), declined = Guid.NewGuid();
        await gateway.ChargeAsync(charged, Eur(1m), CancellationToken.None);
        await gateway.ChargeAsync(declined, Eur(500m), CancellationToken.None);

        Assert.Equal(ChargeStatus.Completed, await gateway.GetChargeStatusAsync(charged, CancellationToken.None));
        Assert.Equal(ChargeStatus.Declined, await gateway.GetChargeStatusAsync(declined, CancellationToken.None));
        Assert.Equal(ChargeStatus.NotFound, await gateway.GetChargeStatusAsync(Guid.NewGuid(), CancellationToken.None));
    }

    private sealed class FixedRandom(double value) : Random
    {
        public double Value { get; set; } = value;

        public override double NextDouble() => Value;
    }
}
