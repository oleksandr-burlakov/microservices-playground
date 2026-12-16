using Shared.Contracts.SharedModels;

namespace Shared.Contracts.Events;

public class PaymentCompletedEvent
{
    public Guid OrderId { get; set; }
    public Money Amount { get; set; } = null!;
}
