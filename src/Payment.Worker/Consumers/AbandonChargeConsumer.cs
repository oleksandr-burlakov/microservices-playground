using MassTransit;
using Microsoft.EntityFrameworkCore;
using Payment.Worker.Data;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;

namespace Payment.Worker.Consumers;

/// <summary>
/// The saga gave up waiting for a charge. The payment row decides what really happened: a charge that has not
/// started yet is stopped for good (tombstone), one that is running is left to finish, and a final result is repeated.
/// The saga never cancels a charge on its own, so this answer is the one it acts on. See saga.md.
/// </summary>
public class AbandonChargeConsumer(
    PaymentDbContext db,
    ILogger<AbandonChargeConsumer> logger) : IConsumer<AbandonCharge>
{
    private const string AbandonedReason = "Payment abandoned";

    public async Task Consume(ConsumeContext<AbandonCharge> context)
    {
        var orderId = context.Message.OrderId;
        var cancellationToken = context.CancellationToken;

        using (logger.BeginScope(new Dictionary<string, object> { ["OrderId"] = orderId }))
        {
            var payment = await LoadAsync(orderId, cancellationToken);

            if (payment is null)
            {
                // ChargePayment hasn't been consumed yet (queues have no order between them). The tombstone stops it.
                var inserted = await db.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                     INSERT INTO "Payments" ("OrderId", "Status", "Reason", "SweepAttempts")
                     VALUES ({orderId}, {nameof(PaymentStatus.Abandoned)}, {AbandonedReason}, 0)
                     ON CONFLICT ("OrderId") DO NOTHING
                     """, cancellationToken);

                if (inserted == 1)
                {
                    logger.LogInformation("Order {OrderId} was never charged; abandoned before the charge was requested", orderId);
                    await context.Publish(new PaymentFailedEvent { OrderId = orderId, Reason = AbandonedReason }, cancellationToken);
                    return;
                }

                // ChargePayment created the row a moment earlier: continue as for that row.
                payment = await LoadAsync(orderId, cancellationToken)
                          ?? throw new InvalidOperationException($"Payment for order {orderId} disappeared.");
            }

            if (payment.Status == PaymentStatus.Pending)
            {
                var claimed = await db.Payments
                    .Where(p => p.OrderId == orderId && p.Status == PaymentStatus.Pending)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.Status, PaymentStatus.Abandoned)
                        .SetProperty(p => p.Reason, AbandonedReason), cancellationToken);

                if (claimed == 1)
                {
                    logger.LogInformation("Order {OrderId} was never charged; abandoned before the gateway was called", orderId);
                    await context.Publish(new PaymentFailedEvent { OrderId = orderId, Reason = AbandonedReason }, cancellationToken);
                    return;
                }

                // ExecuteCharge claimed it first.
                payment = await LoadAsync(orderId, cancellationToken)
                          ?? throw new InvalidOperationException($"Payment for order {orderId} disappeared.");
            }

            switch (payment.Status)
            {
                case PaymentStatus.Charging:
                    logger.LogInformation("Order {OrderId} is being charged and can't be stopped; the result follows when it is known", orderId);
                    break;

                case PaymentStatus.Completed:
                    logger.LogInformation("Order {OrderId} was already charged; repeating the result", orderId);
                    await context.Publish(new PaymentCompletedEvent { OrderId = orderId, Amount = payment.RequireAmount() }, cancellationToken);
                    break;

                case PaymentStatus.Failed or PaymentStatus.Abandoned:
                    logger.LogInformation("Order {OrderId} is already {Status}; repeating the result", orderId, payment.Status);
                    await context.Publish(new PaymentFailedEvent { OrderId = orderId, Reason = payment.Reason ?? "Unknown" }, cancellationToken);
                    break;

                default:
                    throw new InvalidOperationException($"Payment for order {orderId} is in an unexpected status {payment.Status}.");
            }
        }
    }

    private Task<PaymentRecord?> LoadAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.OrderId == orderId, cancellationToken);
}
