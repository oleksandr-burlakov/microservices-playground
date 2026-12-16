using MassTransit;
using Microsoft.EntityFrameworkCore;
using Payment.Worker.Data;
using Payment.Worker.Services;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;

namespace Payment.Worker.Consumers;

public class ProcessPaymentConsumer(
    PaymentDbContext db,
    IPaymentGateway gateway,
    ILogger<ProcessPaymentConsumer> logger) : IConsumer<ChargePayment>
{
    public async Task Consume(ConsumeContext<ChargePayment> context)
    {
        var message = context.Message;
        var cancellationToken = context.CancellationToken;

        using (logger.BeginScope(new Dictionary<string, object> { ["OrderId"] = message.OrderId }))
        {
            if (await db.Payments.AnyAsync(p => p.OrderId == message.OrderId, cancellationToken))
            {
                logger.LogInformation("Order {OrderId} was already charged, skipping", message.OrderId);
                return;
            }

            var outcome = await gateway.ChargeAsync(message.Amount, cancellationToken);

            db.Payments.Add(new PaymentRecord
            {
                OrderId = message.OrderId,
                Amount = message.Amount,
                Status = outcome.Succeeded ? PaymentStatus.Completed : PaymentStatus.Failed,
                Reason = outcome.Reason
            });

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
}
