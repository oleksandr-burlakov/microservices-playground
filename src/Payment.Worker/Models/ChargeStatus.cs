namespace Payment.Worker.Models;

/// <summary>What the gateway says about a charge it was asked about by idempotency key.</summary>
public enum ChargeStatus
{
    Completed,
    Declined,

    /// <summary>The gateway has never seen this key, and nothing is running for it.</summary>
    NotFound,
    InProgress
}
