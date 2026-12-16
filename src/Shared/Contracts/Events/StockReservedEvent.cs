using Shared.Contracts.SharedModels;

namespace Shared.Contracts.Events;

public class StockReservedEvent
{
    public Guid OrderId { get; set; }
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
    public Money TotalPrice { get; set; } = null!;
}
