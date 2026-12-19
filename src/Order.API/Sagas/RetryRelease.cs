namespace Order.API.Sagas;

/// <summary>
/// Scheduled by the saga (through Quartz) after a faulted <c>ReleaseInventory</c>. When it arrives, the saga sends
/// the command again. Internal to Order.API: nobody else sends or receives it.
/// </summary>
public record RetryRelease
{
    public required Guid OrderId { get; init; }
}
