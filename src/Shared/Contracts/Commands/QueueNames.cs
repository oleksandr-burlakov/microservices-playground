namespace Shared.Contracts.Commands;

/// <summary>A command has exactly one receiver. The sender and the receiving worker both take the queue name from here.</summary>
public static class QueueNames
{
    public const string ReserveInventory = "reserve-inventory";
    public const string ChargePayment = "charge-payment";
    public const string NotifyCustomerAboutConfirmation = "notify-customer-about-confirmation";
}
