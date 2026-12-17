using MassTransit;
using Microsoft.EntityFrameworkCore;
using Payment.Worker.Data;
using Payment.Worker.Messages;
using Shared.Contracts.Commands;

namespace Payment.Worker.Consumers;

/// <summary>
/// First half of a charge: records the intent and hands over to <see cref="ExecuteChargeConsumer"/>.
/// The gateway is not called here, because nothing is committed until this consumer has finished.
/// </summary>
public class ProcessPaymentConsumer(
    PaymentDbContext db,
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
                logger.LogInformation("Payment for order {OrderId} was already requested, skipping", message.OrderId);
                return;
            }

            db.Payments.Add(new PaymentRecord
            {
                OrderId = message.OrderId,
                Amount = message.Amount,
                Status = PaymentStatus.Pending
            });

            var endpoint = await context.GetSendEndpoint(new Uri($"queue:{ExecuteCharge.QueueName}"));
            await endpoint.Send(new ExecuteCharge { OrderId = message.OrderId, Amount = message.Amount }, cancellationToken);

            logger.LogInformation("Payment requested for order {OrderId}", message.OrderId);
        }
    }
}
