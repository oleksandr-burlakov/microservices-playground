using Shared.Contracts.SharedModels;

namespace Shared.Contracts.Commands;

public class NotifyCustomerAboutConfirmation
{
    public Guid OrderId { get; set; }
    public Money Amount { get; set; } = null!;
}
