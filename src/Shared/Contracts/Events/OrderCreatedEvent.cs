using Shared.Contracts.SharedModels;

namespace Shared.Contracts.Events;

public class OrderCreatedEvent
{
    public Guid OrderId { get; set; }
    public string ProductName { get; set; }
    public int Quantity { get; set; }
    public Money TotalPrice { get; set; }
    public DateTime CreatedAt { get; set; }
}