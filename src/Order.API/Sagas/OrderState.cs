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

    /// <summary>How many times a faulted <c>ReleaseInventory</c> was scheduled to be sent again.</summary>
    public int ReleaseRetryCount { get; set; }

    /// <summary>Token of the pending scheduled <see cref="RetryRelease"/>, so it can be cancelled.</summary>
    public Guid? ReleaseRetryTokenId { get; set; }
}
