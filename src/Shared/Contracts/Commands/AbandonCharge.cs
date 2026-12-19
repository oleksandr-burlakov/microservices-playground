namespace Shared.Contracts.Commands;

/// <summary>
/// The saga gave up waiting for a charge. Payment makes sure the order is never charged from now on, if it still can,
/// and answers with the outcome that stands: <c>PaymentFailedEvent</c> or <c>PaymentCompletedEvent</c>.
/// </summary>
public class AbandonCharge
{
    public Guid OrderId { get; set; }
}
