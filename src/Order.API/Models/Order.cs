using System.Text.Json.Serialization;
using Shared.Contracts.SharedModels;

namespace Order.API.Models;

public class Order
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
    public required Money TotalPrice { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter<OrderStatus>))]
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public string? CancellationReason { get; set; }

    /// <summary>Stock was reserved. Only valid from <see cref="OrderStatus.Pending"/>; returns false if ignored.</summary>
    public bool MarkReserved()
    {
        if (Status != OrderStatus.Pending)
            return false;

        Status = OrderStatus.Reserved;
        return true;
    }

    /// <summary>
    /// Payment succeeded. Valid from Pending or Reserved, because the payment event can overtake the stock event.
    /// Returns false if ignored.
    /// </summary>
    public bool MarkPaid()
    {
        if (Status is OrderStatus.Paid or OrderStatus.Cancelled)
            return false;

        Status = OrderStatus.Paid;
        return true;
    }

    /// <summary>Cancels the order unless it is already paid or cancelled; returns false if ignored.</summary>
    public bool Cancel(string reason)
    {
        if (Status is OrderStatus.Paid or OrderStatus.Cancelled)
            return false;

        Status = OrderStatus.Cancelled;
        CancellationReason = reason;
        return true;
    }
}
