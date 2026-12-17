using Shared.Contracts.SharedModels;

namespace Payment.Worker.Data;

public enum PaymentStatus
{
    Pending,
    Completed,
    Failed
}

public class PaymentRecord
{
    public Guid OrderId { get; set; }
    public required Money Amount { get; set; }
    public PaymentStatus Status { get; set; }
    public string? Reason { get; set; }
}
