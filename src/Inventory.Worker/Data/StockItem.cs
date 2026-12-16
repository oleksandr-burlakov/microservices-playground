namespace Inventory.Worker.Data;

public class StockItem
{
    public Guid ProductId { get; set; }
    public int Available { get; set; }
    public int Reserved { get; set; }
}
