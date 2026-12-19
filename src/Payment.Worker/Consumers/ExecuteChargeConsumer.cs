using MassTransit;
using Microsoft.EntityFrameworkCore;
using Payment.Worker.Data;
using Payment.Worker.Messages;
using Payment.Worker.Services;
using Shared.Contracts.Events;

namespace Payment.Worker.Consumers;

/// <summary>
/// Second half of a charge: marks the payment as <c>Charging</c>, calls the gateway and records the result.
/// A retry calls the gateway again with the same idempotency key (the order id), so it cannot charge twice.
/// If this consumer faults, the row stays <c>Charging</c> and <see cref="ChargeSweeper"/> finds out what happened.
/// </summary>
public class ExecuteChargeConsumer(
    PaymentDbContext db,
    IDbContextFactory<PaymentDbContext> claimFactory,
    IPaymentGateway gateway,
    ILogger<ExecuteChargeConsumer> logger) : IConsumer<ExecuteCharge>
{
    public async Task Consume(ConsumeContext<ExecuteCharge> context)
    {
        var message = context.Message;
        var cancellationToken = context.CancellationToken;

        using (logger.BeginScope(new Dictionary<string, object> { ["OrderId"] = message.OrderId }))
        {
            var payment = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.OrderId == message.OrderId, cancellationToken)
                          ?? throw new InvalidOperationException($"No payment was recorded for order {message.OrderId}.");

            if (payment.Status is PaymentStatus.Completed or PaymentStatus.Failed or PaymentStatus.Abandoned)
            {
                logger.LogInformation("Order {OrderId} is already {Status}, skipping", message.OrderId, payment.Status);
                return;
            }

            if (payment.Status == PaymentStatus.Pending && !await TryMarkChargingAsync(message.OrderId, cancellationToken))
            {
                logger.LogInformation("Order {OrderId} is already being charged by another consumer, skipping", message.OrderId);
                return;
            }

            // Status is Charging here: either just claimed, or left behind by an attempt that did not finish.
            var outcome = await gateway.ChargeAsync(message.OrderId, message.Amount, cancellationToken);

            var tracked = await db.Payments.FindAsync([message.OrderId], cancellationToken)
                          ?? throw new InvalidOperationException($"Payment for order {message.OrderId} disappeared.");
            if (tracked.Status != PaymentStatus.Charging)
            {
                // The sweeper resolved it while the gateway was answering.
                logger.LogInformation("Order {OrderId} was resolved meanwhile as {Status}, skipping", message.OrderId, tracked.Status);
                return;
            }

            tracked.Status = outcome.Succeeded ? PaymentStatus.Completed : PaymentStatus.Failed;
            tracked.Reason = outcome.Reason;

            if (outcome.Succeeded)
            {
                await context.Publish(new PaymentCompletedEvent { OrderId = message.OrderId, Amount = message.Amount }, cancellationToken);
                logger.LogInformation("Payment completed for order {OrderId}", message.OrderId);
            }
            else
            {
                await context.Publish(new PaymentFailedEvent { OrderId = message.OrderId, Reason = outcome.Reason ?? "Unknown" }, cancellationToken);
                logger.LogWarning("Payment failed for order {OrderId}: {Reason}", message.OrderId, outcome.Reason);
            }
        }
    }

    private async Task<bool> TryMarkChargingAsync(Guid orderId, CancellationToken cancellationToken)
    {
        await using var claimDb = await claimFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var claimed = await claimDb.Payments
            .Where(p => p.OrderId == orderId && p.Status == PaymentStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Status, PaymentStatus.Charging)
                .SetProperty(p => p.ChargingSince, now), cancellationToken);
        return claimed == 1;
    }
}
