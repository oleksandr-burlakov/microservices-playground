using Notification.Worker.IntegrationTests.Infrastructure;
using Shared.Contracts.Commands;
using Shared.Contracts.SharedModels;

namespace Notification.Worker.IntegrationTests.Consumers;

public class OrderConfirmedConsumerTests(WorkerFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NotifyCustomerAboutConfirmation NewCommand() => new()
    {
        OrderId = Guid.NewGuid(),
        Amount = new Money(2.20m, CurrencyCode.EUR)
    };

    [Fact]
    public async Task NotifyCustomerAboutConfirmation_IsConsumedAndRecordedInInbox()
    {
        var message = NewCommand();
        var messageId = Guid.NewGuid();

        await fixture.SendAsync(QueueNames.NotifyCustomerAboutConfirmation, message, messageId);
        await fixture.WaitUntilConsumedAsync(messageId, Ct);

        Assert.Equal(1, fixture.Logs.Count($"Notification sent for order {message.OrderId}"));
        Assert.Equal(1, await fixture.InboxRowCountAsync(messageId, Ct));
    }

    [Fact]
    public async Task SameOrderInTwoDifferentMessages_IsNotifiedOnce()
    {
        var message = NewCommand();
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();

        await fixture.SendAsync(QueueNames.NotifyCustomerAboutConfirmation, message, first);
        await fixture.WaitUntilConsumedAsync(first, Ct);
        await fixture.SendAsync(QueueNames.NotifyCustomerAboutConfirmation, message, second);
        await fixture.WaitUntilConsumedAsync(second, Ct);

        Assert.Equal(1, fixture.Logs.Count($"Notification sent for order {message.OrderId}"));
    }

    [Fact]
    public async Task SameMessageDeliveredTwice_IsHandledOnce()
    {
        var message = NewCommand();
        var messageId = Guid.NewGuid();

        await fixture.SendAsync(QueueNames.NotifyCustomerAboutConfirmation, message, messageId);
        await fixture.SendAsync(QueueNames.NotifyCustomerAboutConfirmation, message, messageId);
        await fixture.WaitUntilConsumedAsync(messageId, Ct);

        // Give the duplicate time to be picked up and (correctly) skipped by the inbox before counting.
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);

        Assert.Equal(1, fixture.Logs.Count($"Notification sent for order {message.OrderId}"));
        Assert.Equal(1, await fixture.InboxRowCountAsync(messageId, Ct));
    }
}
