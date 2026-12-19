using MassTransit;
using Shared.Contracts.SharedModels;

namespace Order.API.Sagas;

public class OrderState : SagaStateMachineInstance
{
    /// <summary>Same value as the order id: there is one saga per order.</summary>
    public Guid CorrelationId { get; set; }

    public string CurrentState { get; set; } = string.Empty;

    /// <summary>Saved from <c>OrderCreatedEvent</c>, needed later to build <c>ChargePayment</c>.</summary>
    public Money TotalPrice { get; set; } = null!;

    /// <summary>How many times <c>ReleaseInventory</c> was sent again (after a fault or silence) since the release started.</summary>
    public int ReleaseRetryCount { get; set; }

    /// <summary>When the current state stops waiting. <c>null</c> when nothing is due (or the sweeper already fired it).</summary>
    public DateTimeOffset? DeadlineAt { get; set; }

    /// <summary>Identifies the current deadline. A <see cref="DeadlineReached"/> with another token is stale and ignored.</summary>
    public Guid? DeadlineToken { get; set; }
}
