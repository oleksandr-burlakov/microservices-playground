using Shared.Contracts.SharedModels;

namespace Shared.Contracts.Events;

public class OrderCreatedEvent
{
    public Guid OrderId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public Money TotalPrice { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
}