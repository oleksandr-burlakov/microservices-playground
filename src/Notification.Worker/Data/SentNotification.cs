namespace Notification.Worker.Data;

public enum NotificationType
{
    Confirmation,
    Failure
}

/// <summary>Marks that the customer already got this type of notification for this order.</summary>
public class SentNotification
{
    public Guid OrderId { get; set; }
    public NotificationType Type { get; set; }
    public DateTimeOffset SentAt { get; set; }
}
