using Shared.Contracts.SharedModels;

namespace Payment.Worker.Data;

public enum PaymentStatus
{
    Pending,

    /// <summary>The gateway is being (or was) called. Committed before the call, so others can see a charge may be running.</summary>
    Charging,
    Completed,
    Failed,

    /// <summary>Tombstone: this order must never be charged. Written when the gateway never saw the order.</summary>
    Abandoned
}

public class PaymentRecord
{
    public Guid OrderId { get; set; }
    public required Money Amount { get; set; }
    public PaymentStatus Status { get; set; }
    public string? Reason { get; set; }

    /// <summary>When the row entered <see cref="PaymentStatus.Charging"/>. The sweeper measures the age from here.</summary>
    public DateTimeOffset? ChargingSince { get; set; }

    /// <summary>How many times the sweeper asked the gateway without getting a final answer.</summary>
    public int SweepAttempts { get; set; }
}
