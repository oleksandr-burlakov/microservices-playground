using MassTransit;
using Notification.Worker.Data;
using Shared.Contracts.Commands;

namespace Notification.Worker.Consumers;

/// <summary>Tells the customer the order is confirmed, which is once the payment has gone through.</summary>
public class OrderConfirmedConsumer(NotificationDbContext db, ILogger<OrderConfirmedConsumer> logger) : IConsumer<NotifyCustomerAboutConfirmation>
{
    public async Task Consume(ConsumeContext<NotifyCustomerAboutConfirmation> context)
    {
        var message = context.Message;

        using (logger.BeginScope(new Dictionary<string, object> { { "OrderId", message.OrderId } }))
        {
            if (await db.SentNotifications.FindAsync([message.OrderId, NotificationType.Confirmation], context.CancellationToken) is not null)
            {
                logger.LogInformation("Confirmation for order {OrderId} was already sent, skipping", message.OrderId);
                return;
            }

            db.SentNotifications.Add(new SentNotification
            {
                OrderId = message.OrderId,
                Type = NotificationType.Confirmation,
                SentAt = DateTimeOffset.UtcNow
            });

            logger.LogInformation("Order confirmed: {OrderId}, paid {Amount}", message.OrderId, message.Amount.ToString());

            await Task.Delay(500, context.CancellationToken);

            logger.LogInformation("Notification sent for order {OrderId}", message.OrderId);
        }
    }
}
