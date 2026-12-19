using Payment.Worker.Data;
using Payment.Worker.IntegrationTests.Infrastructure;
using Payment.Worker.Messages;
using Payment.Worker.Models;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;
using Shared.Contracts.SharedModels;

namespace Payment.Worker.IntegrationTests.Consumers;

/// <summary>
/// In-doubt charges: the Charging status, the tombstone and the sweeper.
/// The fixture's sweeper looks at rows older than 2 s, every 0.5 s, at most 3 times.
/// </summary>
public class ChargeResolutionTests(PaymentFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Money Eur(decimal amount) => new(amount, CurrencyCode.EUR);

    /// <summary>A row the way a consumer leaves it when it dies during the gateway call.</summary>
    private Task InsertStuckAsync(Guid orderId) => fixture.InsertPaymentAsync(new PaymentRecord
    {
        OrderId = orderId,
        Amount = Eur(40m),
        Status = PaymentStatus.Charging,
        ChargingSince = DateTimeOffset.UtcNow.AddMinutes(-5)
    }, Ct);

    private Task WaitForStatusAsync(Guid orderId, PaymentStatus status) =>
        fixture.EventuallyAsync(async () => (await fixture.GetPaymentAsync(orderId, Ct))?.Status == status,
            $"payment {orderId} reaches {status}", Ct);

    [Fact]
    public async Task ExecuteCharge_CommitsChargingBeforeCallingTheGateway()
    {
        var command = new ChargePayment { OrderId = Guid.NewGuid(), Amount = Eur(10m) };
        var (entered, release) = fixture.Gateway.BlockCharge(command.OrderId);

        await fixture.Bus.SendAsync(QueueNames.ChargePayment, command);
        await entered.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        // Read from another connection while the consumer is still inside the gateway call.
        var during = await fixture.GetPaymentAsync(command.OrderId, Ct);
        Assert.Equal(PaymentStatus.Charging, during!.Status);
        Assert.NotNull(during.ChargingSince);

        release.SetResult();
        await fixture.Bus.WaitForAsync<PaymentCompletedEvent>(e => e.OrderId == command.OrderId, Ct);
        Assert.Equal(PaymentStatus.Completed, (await fixture.GetPaymentAsync(command.OrderId, Ct))!.Status);
    }

    [Fact]
    public async Task ChargedButTheConsumerKeepsCrashing_TheSweeperReportsTheChargeOnce()
    {
        var command = new ChargePayment { OrderId = Guid.NewGuid(), Amount = Eur(25m) };
        fixture.Gateway.CrashAfterCharging(command.OrderId);

        await fixture.Bus.SendAsync(QueueNames.ChargePayment, command);

        await fixture.Bus.WaitForAsync<PaymentCompletedEvent>(e => e.OrderId == command.OrderId, Ct);
        await WaitForStatusAsync(command.OrderId, PaymentStatus.Completed);
        await Task.Delay(TimeSpan.FromSeconds(20), Ct); // let the consumer's remaining retries run out
        Assert.Equal(1, fixture.Bus.Count<PaymentCompletedEvent>(e => e.OrderId == command.OrderId));
    }

    [Fact]
    public async Task Sweeper_GatewaySaysCompleted_CompletesThePayment()
    {
        var orderId = Guid.NewGuid();
        fixture.Gateway.AnswerStatus(orderId, ChargeStatus.Completed);
        await InsertStuckAsync(orderId);

        var completed = await fixture.Bus.WaitForAsync<PaymentCompletedEvent>(e => e.OrderId == orderId, Ct);

        Assert.Equal(Eur(40m), completed.Amount);
        await WaitForStatusAsync(orderId, PaymentStatus.Completed);
    }

    [Fact]
    public async Task Sweeper_GatewaySaysDeclined_FailsThePayment()
    {
        var orderId = Guid.NewGuid();
        fixture.Gateway.AnswerStatus(orderId, ChargeStatus.Declined);
        await InsertStuckAsync(orderId);

        await fixture.Bus.WaitForAsync<PaymentFailedEvent>(e => e.OrderId == orderId, Ct);
        await WaitForStatusAsync(orderId, PaymentStatus.Failed);
    }

    [Fact]
    public async Task Sweeper_GatewayNeverSawTheOrder_AbandonsIt_AndNothingChargesItLater()
    {
        var orderId = Guid.NewGuid();
        await InsertStuckAsync(orderId);

        var failed = await fixture.Bus.WaitForAsync<PaymentFailedEvent>(e => e.OrderId == orderId, Ct);
        Assert.Equal("Payment was never started", failed.Reason);
        await WaitForStatusAsync(orderId, PaymentStatus.Abandoned);

        // Like a message moved back from execute-charge_error after the order was given up.
        await fixture.Bus.SendAsync(ExecuteCharge.QueueName, new ExecuteCharge { OrderId = orderId, Amount = Eur(40m) });
        await fixture.EventuallyAsync(
            () => Task.FromResult(fixture.Logs.Count($"Order {orderId} is already Abandoned, skipping") == 1),
            "the ExecuteCharge for the abandoned order is skipped", Ct);

        Assert.Equal(0, fixture.Gateway.ChargeCalls(orderId));
        Assert.Equal(1, fixture.Bus.Count<PaymentFailedEvent>(e => e.OrderId == orderId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Sweeper_NoFinalAnswer_CountsTheLooks_ThenLogsAnError(bool gatewayReachable)
    {
        var orderId = Guid.NewGuid();
        fixture.Gateway.AnswerStatus(orderId, gatewayReachable ? ChargeStatus.InProgress : null);
        await InsertStuckAsync(orderId);

        await fixture.EventuallyAsync(async () => (await fixture.GetPaymentAsync(orderId, Ct))!.SweepAttempts == 3,
            "three looks by the sweeper", Ct);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct); // a fourth look would happen in this time

        var payment = await fixture.GetPaymentAsync(orderId, Ct);
        Assert.Equal(PaymentStatus.Charging, payment!.Status);
        Assert.Equal(3, payment.SweepAttempts);
        Assert.Equal(1, fixture.Logs.Count($"Payment for order {orderId} is still unresolved after 3 looks"));
        Assert.Equal(0, fixture.Bus.Count<PaymentCompletedEvent>(e => e.OrderId == orderId));
        Assert.Equal(0, fixture.Bus.Count<PaymentFailedEvent>(e => e.OrderId == orderId));
    }
}
