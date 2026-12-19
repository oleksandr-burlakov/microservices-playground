using Payment.Worker.Data;
using Payment.Worker.IntegrationTests.Infrastructure;
using Payment.Worker.Messages;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;
using Shared.Contracts.SharedModels;

namespace Payment.Worker.IntegrationTests.Consumers;

/// <summary>The fixture sets FailureRate 0 and a 100 EUR limit, so the outcome only depends on the amount.</summary>
public class ProcessPaymentConsumerTests(PaymentFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ChargePayment NewCharge(decimal amount) => new()
    {
        OrderId = Guid.NewGuid(),
        Amount = new Money(amount, CurrencyCode.EUR)
    };

    [Fact]
    public async Task ChargePayment_WithinTheLimit_CompletesThePayment()
    {
        var message = NewCharge(50m);

        await fixture.Bus.SendAsync(QueueNames.ChargePayment, message);
        var completed = await fixture.Bus.WaitForAsync<PaymentCompletedEvent>(e => e.OrderId == message.OrderId, Ct);

        Assert.Equal(message.Amount, completed.Amount);
        var payment = await fixture.GetPaymentAsync(message.OrderId, Ct);
        Assert.Equal(PaymentStatus.Completed, payment!.Status);
        Assert.Equal(message.Amount, payment.Amount);
    }

    [Fact]
    public async Task ChargePayment_OverTheLimit_FailsThePayment()
    {
        var message = NewCharge(150m);

        await fixture.Bus.SendAsync(QueueNames.ChargePayment, message);
        var failed = await fixture.Bus.WaitForAsync<PaymentFailedEvent>(e => e.OrderId == message.OrderId, Ct);

        Assert.Equal("Amount over the limit", failed.Reason);
        var payment = await fixture.GetPaymentAsync(message.OrderId, Ct);
        Assert.Equal(PaymentStatus.Failed, payment!.Status);
        Assert.Equal("Amount over the limit", payment.Reason);
    }

    [Fact]
    public async Task ChargePaymentTwiceForTheSameOrder_ChargesOnce()
    {
        var message = NewCharge(20m);

        // Two separate messages (different MessageId), so the inbox does not catch the second one; the consumer must.
        await fixture.Bus.SendAsync(QueueNames.ChargePayment, message);
        await fixture.Bus.WaitForAsync<PaymentCompletedEvent>(e => e.OrderId == message.OrderId, Ct);
        await fixture.Bus.SendAsync(QueueNames.ChargePayment, message);
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);

        Assert.Equal(1, await fixture.PaymentCountAsync(message.OrderId, Ct));
        Assert.Equal(1, fixture.Bus.Count<PaymentCompletedEvent>(e => e.OrderId == message.OrderId));
    }

    [Fact]
    public async Task ExecuteChargeForAnAlreadyChargedOrder_PublishesNothingNew()
    {
        var message = NewCharge(30m);

        await fixture.Bus.SendAsync(QueueNames.ChargePayment, message);
        await fixture.Bus.WaitForAsync<PaymentCompletedEvent>(e => e.OrderId == message.OrderId, Ct);
        await fixture.Bus.SendAsync(ExecuteCharge.QueueName, new ExecuteCharge { OrderId = message.OrderId, Amount = message.Amount });

        await fixture.EventuallyAsync(
            () => Task.FromResult(fixture.Logs.Count($"Order {message.OrderId} is already Completed, skipping") == 1),
            "the second ExecuteCharge was skipped", Ct);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        Assert.Equal(PaymentStatus.Completed, (await fixture.GetPaymentAsync(message.OrderId, Ct))!.Status);
        Assert.Equal(1, fixture.Bus.Count<PaymentCompletedEvent>(e => e.OrderId == message.OrderId));
    }
}
