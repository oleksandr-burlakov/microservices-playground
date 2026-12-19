namespace Shared.Contracts.Commands;

/// <summary>A command has exactly one receiver. The sender and the receiving worker both take the queue name from here.</summary>
public static class QueueNames
{
    public const string ReserveInventory = "reserve-inventory";
    public const string ChargePayment = "charge-payment";
    public const string AbandonCharge = "abandon-charge";
    public const string ReleaseInventory = "release-inventory";
    public const string NotifyCustomerAboutConfirmation = "notify-customer-about-confirmation";
    public const string NotifyCustomerAboutFailure = "notify-customer-about-failure";
}
