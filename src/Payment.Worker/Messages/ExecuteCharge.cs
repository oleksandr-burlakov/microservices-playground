using Shared.Contracts.SharedModels;

namespace Payment.Worker.Messages;

/// <summary>
/// Internal to Payment. Sent through the outbox by the consumer that recorded the intent,
/// so it is only delivered once the pending payment is committed.
/// </summary>
public record ExecuteCharge
{
    public const string QueueName = "execute-charge";

    public required Guid OrderId { get; init; }
    public required Money Amount { get; init; }
}
