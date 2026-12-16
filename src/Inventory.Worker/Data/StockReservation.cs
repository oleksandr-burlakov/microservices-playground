namespace Inventory.Worker.Data;

public enum ReservationStatus
{
    Reserved,
    Released
}

public class StockReservation
{
    public Guid OrderId { get; set; }
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
    public ReservationStatus Status { get; set; }
}
