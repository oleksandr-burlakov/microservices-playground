using MassTransit;
using Payment.Worker.Data;
using Payment.Worker.Messages;
using Payment.Worker.Services;
using Shared.Contracts.Events;

namespace Payment.Worker.Consumers;

/// <summary>
/// Second half of a charge: calls the gateway and records the result. A retry calls the gateway
/// again with the same idempotency key (the order id), so it cannot charge twice.
/// </summary>
public class ExecuteChargeConsumer(
    PaymentDbContext db,
    IPaymentGateway gateway,
    ILogger<ExecuteChargeConsumer> logger) : IConsumer<ExecuteCharge>
{
    public async Task Consume(ConsumeContext<ExecuteCharge> context)
    {
        var message = context.Message;
        var cancellationToken = context.CancellationToken;

        using (logger.BeginScope(new Dictionary<string, object> { ["OrderId"] = message.OrderId }))
        {
            var payment = await db.Payments.FindAsync([message.OrderId], cancellationToken)
                          ?? throw new InvalidOperationException($"No payment was recorded for order {message.OrderId}.");

            if (payment.Status != PaymentStatus.Pending)
            {
                logger.LogInformation("Order {OrderId} was already charged, skipping", message.OrderId);
                return;
            }

            var outcome = await gateway.ChargeAsync(payment.OrderId, payment.Amount, cancellationToken);

            payment.Status = outcome.Succeeded ? PaymentStatus.Completed : PaymentStatus.Failed;
            payment.Reason = outcome.Reason;

            if (outcome.Succeeded)
            {
                await context.Publish(new PaymentCompletedEvent { OrderId = payment.OrderId, Amount = payment.Amount }, cancellationToken);
                logger.LogInformation("Payment completed for order {OrderId}", message.OrderId);
            }
            else
            {
                await context.Publish(new PaymentFailedEvent { OrderId = payment.OrderId, Reason = outcome.Reason ?? "Unknown" }, cancellationToken);
                logger.LogWarning("Payment failed for order {OrderId}: {Reason}", message.OrderId, outcome.Reason);
            }
        }
    }
}
