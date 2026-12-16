using MassTransit;
using Shared.Contracts.Commands;

namespace Notification.Worker.Consumers;

/// <summary>Tells the customer the order is confirmed, which is once the payment has gone through.</summary>
public class OrderConfirmedConsumer(ILogger<OrderConfirmedConsumer> logger) : IConsumer<NotifyCustomerAboutConfirmation>
{
    public async Task Consume(ConsumeContext<NotifyCustomerAboutConfirmation> context)
    {
        var message = context.Message;

        using (logger.BeginScope(new Dictionary<string, object> { { "OrderId", message.OrderId } }))
        {
            logger.LogInformation("Order confirmed: {OrderId}, paid {Amount}", message.OrderId, message.Amount.ToString());

            await Task.Delay(500, context.CancellationToken);

            logger.LogInformation("Notification sent for order {OrderId}", message.OrderId);
        }
    }
}
