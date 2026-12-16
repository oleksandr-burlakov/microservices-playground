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
}
