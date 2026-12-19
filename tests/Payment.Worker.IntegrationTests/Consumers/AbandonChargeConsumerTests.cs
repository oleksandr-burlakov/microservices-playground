using Microsoft.EntityFrameworkCore;
using Payment.Worker.Data;
using Payment.Worker.IntegrationTests.Infrastructure;
using Payment.Worker.Messages;
using Payment.Worker.Models;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;
using Shared.Contracts.SharedModels;

namespace Payment.Worker.IntegrationTests.Consumers;

/// <summary>
/// The saga gave up waiting for a charge and asks Payment to abandon it. The payment row decides the answer.
/// </summary>
public class AbandonChargeConsumerTests(PaymentFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Money Eur(decimal amount) => new(amount, CurrencyCode.EUR);

    private Task AbandonAsync(Guid orderId) =>
        fixture.Bus.SendAsync(QueueNames.AbandonCharge, new AbandonCharge { OrderId = orderId });

    private Task InsertAsync(Guid orderId, PaymentStatus status, string? reason = null) => fixture.InsertPaymentAsync(new PaymentRecord
    {
        OrderId = orderId,
        Amount = Eur(30m),
        Status = status,
        Reason = reason,
        // Fresh, so the sweeper leaves a Charging row alone during the test.
        ChargingSince = status == PaymentStatus.Charging ? DateTimeOffset.UtcNow : null
    }, Ct);

    [Fact]
    public async Task NoPaymentYet_WritesATombstoneWithoutAmount_AndReportsFailure()
    {
        var orderId = Guid.NewGuid();

        await AbandonAsync(orderId);

        var failed = await fixture.Bus.WaitForAsync<PaymentFailedEvent>(e => e.OrderId == orderId, Ct);
        Assert.Equal("Payment abandoned", failed.Reason);
        var payment = await fixture.GetPaymentAsync(orderId, Ct);
        Assert.Equal(PaymentStatus.Abandoned, payment!.Status);
        Assert.Null(payment.Amount);
    }

    [Fact]
    public async Task Pending_IsAbandoned_AndReportsFailure()
    {
        var orderId = Guid.NewGuid();
        await InsertAsync(orderId, PaymentStatus.Pending);

        await AbandonAsync(orderId);

        await fixture.Bus.WaitForAsync<PaymentFailedEvent>(e => e.OrderId == orderId, Ct);
        var payment = await fixture.GetPaymentAsync(orderId, Ct);
        Assert.Equal(PaymentStatus.Abandoned, payment!.Status);
        Assert.Equal(Eur(30m), payment.Amount);
    }

    [Fact]
    public async Task Charging_IsLeftToFinish_AndNothingIsReported()
    {
        var orderId = Guid.NewGuid();
        fixture.Gateway.AnswerStatus(orderId, ChargeStatus.InProgress);
        await InsertAsync(orderId, PaymentStatus.Charging);

        await AbandonAsync(orderId);

        await fixture.EventuallyAsync(
            () => Task.FromResult(fixture.Logs.Count($"Order {orderId} is being charged and can't be stopped") == 1),
            "the abandon request is handled", Ct);
        Assert.Equal(PaymentStatus.Charging, (await fixture.GetPaymentAsync(orderId, Ct))!.Status);
        Assert.Equal(0, fixture.Bus.Count<PaymentCompletedEvent>(e => e.OrderId == orderId));
        Assert.Equal(0, fixture.Bus.Count<PaymentFailedEvent>(e => e.OrderId == orderId));
    }

    [Fact]
    public async Task Completed_RepeatsTheSuccess()
    {
        var orderId = Guid.NewGuid();
        await InsertAsync(orderId, PaymentStatus.Completed);

        await AbandonAsync(orderId);

        var completed = await fixture.Bus.WaitForAsync<PaymentCompletedEvent>(e => e.OrderId == orderId, Ct);
        Assert.Equal(Eur(30m), completed.Amount);
        Assert.Equal(PaymentStatus.Completed, (await fixture.GetPaymentAsync(orderId, Ct))!.Status);
    }

    [Theory]
    [InlineData(PaymentStatus.Failed, "Card declined")]
    [InlineData(PaymentStatus.Abandoned, "Payment was never started")]
    public async Task FinalFailure_RepeatsTheStoredResult(PaymentStatus status, string reason)
    {
        var orderId = Guid.NewGuid();
        await InsertAsync(orderId, status, reason);

        await AbandonAsync(orderId);

        var failed = await fixture.Bus.WaitForAsync<PaymentFailedEvent>(e => e.OrderId == orderId, Ct);
        Assert.Equal(reason, failed.Reason);
        Assert.Equal(status, (await fixture.GetPaymentAsync(orderId, Ct))!.Status);
    }

    [Fact]
    public async Task AbandonArrivesBeforeTheCharge_TheGatewayIsNeverCalled()
    {
        var orderId = Guid.NewGuid();

        await AbandonAsync(orderId);
        await fixture.Bus.WaitForAsync<PaymentFailedEvent>(e => e.OrderId == orderId, Ct);

        // The charge that was still in its queue, and an ExecuteCharge moved back from an error queue.
        await fixture.Bus.SendAsync(QueueNames.ChargePayment, new ChargePayment { OrderId = orderId, Amount = Eur(30m) });
        await fixture.Bus.SendAsync(ExecuteCharge.QueueName, new ExecuteCharge { OrderId = orderId, Amount = Eur(30m) });
        await fixture.EventuallyAsync(
            () => Task.FromResult(fixture.Logs.Count($"Payment for order {orderId} was already requested, skipping") == 1
                                  && fixture.Logs.Count($"Order {orderId} is already Abandoned, skipping") == 1),
            "both commands are skipped", Ct);

        Assert.Equal(0, fixture.Gateway.ChargeCalls(orderId));
        Assert.Equal(1, fixture.Bus.Count<PaymentFailedEvent>(e => e.OrderId == orderId));
        Assert.Equal(0, fixture.Bus.Count<PaymentCompletedEvent>(e => e.OrderId == orderId));
    }

    [Fact]
    public async Task OnlyATombstoneMayHaveNoAmount()
    {
        var payment = new PaymentRecord { OrderId = Guid.NewGuid(), Amount = null, Status = PaymentStatus.Pending };

        await Assert.ThrowsAsync<DbUpdateException>(() => fixture.InsertPaymentAsync(payment, Ct));
    }
}
