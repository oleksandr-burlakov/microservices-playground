namespace Shared.Contracts.Commands;

public class ReserveInventory
{
    public Guid OrderId { get; set; }
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
}
