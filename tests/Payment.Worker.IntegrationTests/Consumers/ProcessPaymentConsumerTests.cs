using Payment.Worker.Data;
using Payment.Worker.IntegrationTests.Infrastructure;
using Shared.Contracts.Events;
using Shared.Contracts.SharedModels;

namespace Payment.Worker.IntegrationTests.Consumers;

/// <summary>The fixture sets FailureRate 0 and a 100 EUR limit, so the outcome only depends on the amount.</summary>
public class ProcessPaymentConsumerTests(PaymentFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static StockReservedEvent NewReservation(decimal amount) => new()
    {
        OrderId = Guid.NewGuid(),
        ProductId = Guid.NewGuid(),
        Quantity = 1,
        TotalPrice = new Money(amount, CurrencyCode.EUR)
    };

    [Fact]
    public async Task StockReserved_WithinTheLimit_CompletesThePayment()
    {
        var message = NewReservation(50m);

        await fixture.Bus.PublishAsync(message);
        var completed = await fixture.Bus.WaitForAsync<PaymentCompletedEvent>(e => e.OrderId == message.OrderId, Ct);

        Assert.Equal(message.TotalPrice, completed.Amount);
        var payment = await fixture.GetPaymentAsync(message.OrderId, Ct);
        Assert.Equal(PaymentStatus.Completed, payment!.Status);
        Assert.Equal(message.TotalPrice, payment.Amount);
    }

    [Fact]
    public async Task StockReserved_OverTheLimit_FailsThePayment()
    {
        var message = NewReservation(150m);

        await fixture.Bus.PublishAsync(message);
        var failed = await fixture.Bus.WaitForAsync<PaymentFailedEvent>(e => e.OrderId == message.OrderId, Ct);

        Assert.Equal("Amount over the limit", failed.Reason);
        var payment = await fixture.GetPaymentAsync(message.OrderId, Ct);
        Assert.Equal(PaymentStatus.Failed, payment!.Status);
        Assert.Equal("Amount over the limit", payment.Reason);
    }

    [Fact]
    public async Task StockReservedTwiceForTheSameOrder_ChargesOnce()
    {
        var message = NewReservation(20m);

        // Two separate messages (different MessageId), so the inbox does not catch the second one; the consumer must.
        await fixture.Bus.PublishAsync(message);
        await fixture.Bus.WaitForAsync<PaymentCompletedEvent>(e => e.OrderId == message.OrderId, Ct);
        await fixture.Bus.PublishAsync(message);
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);

        Assert.Equal(1, await fixture.PaymentCountAsync(message.OrderId, Ct));
        Assert.Equal(1, fixture.Bus.Count<PaymentCompletedEvent>(e => e.OrderId == message.OrderId));
    }
}
