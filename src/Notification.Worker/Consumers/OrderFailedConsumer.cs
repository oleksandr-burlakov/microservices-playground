using MassTransit;
using Shared.Contracts.Commands;

namespace Notification.Worker.Consumers;

/// <summary>Tells the customer the order was cancelled, because the stock or the payment was not available.</summary>
public class OrderFailedConsumer(ILogger<OrderFailedConsumer> logger) : IConsumer<NotifyCustomerAboutFailure>
{
    public Task Consume(ConsumeContext<NotifyCustomerAboutFailure> context)
    {
        var orderId = context.Message.OrderId;

        using (logger.BeginScope(new Dictionary<string, object> { { "OrderId", orderId } }))
        {
            logger.LogInformation("Failure notification sent for order {OrderId}", orderId);
        }

        return Task.CompletedTask;
    }
}
