using Shared.Contracts.SharedModels;

namespace Order.API.Models;

public class Order
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
    public required Money TotalPrice { get; set; }
}
