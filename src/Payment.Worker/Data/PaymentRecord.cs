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
    /// <summary>Empty only for a tombstone written by <c>AbandonCharge</c> before any charge was requested (a check constraint guards it).</summary>
    public Money? Amount { get; set; }
    public PaymentStatus Status { get; set; }
    public string? Reason { get; set; }

    /// <summary>When the row entered <see cref="PaymentStatus.Charging"/>. The sweeper measures the age from here.</summary>
    public DateTimeOffset? ChargingSince { get; set; }

    /// <summary>How many times the sweeper asked the gateway without getting a final answer.</summary>
    public int SweepAttempts { get; set; }

    /// <summary>The amount of a payment that was requested. Only a tombstone has none, and it is never charged.</summary>
    public Money RequireAmount() =>
        Amount ?? throw new InvalidOperationException($"Payment for order {OrderId} ({Status}) has no amount.");
}
