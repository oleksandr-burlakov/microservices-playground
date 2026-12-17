using MassTransit;
using Notification.Worker.Data;
using Shared.Contracts.Commands;

namespace Notification.Worker.Consumers;

/// <summary>Tells the customer the order was cancelled, because the stock or the payment was not available.</summary>
public class OrderFailedConsumer(NotificationDbContext db, ILogger<OrderFailedConsumer> logger) : IConsumer<NotifyCustomerAboutFailure>
{
    public async Task Consume(ConsumeContext<NotifyCustomerAboutFailure> context)
    {
        var orderId = context.Message.OrderId;

        using (logger.BeginScope(new Dictionary<string, object> { { "OrderId", orderId } }))
        {
            if (await db.SentNotifications.FindAsync([orderId, NotificationType.Failure], context.CancellationToken) is not null)
            {
                logger.LogInformation("Failure notification for order {OrderId} was already sent, skipping", orderId);
                return;
            }

            db.SentNotifications.Add(new SentNotification
            {
                OrderId = orderId,
                Type = NotificationType.Failure,
                SentAt = DateTimeOffset.UtcNow
            });

            logger.LogInformation("Failure notification sent for order {OrderId}", orderId);
        }
    }
}
