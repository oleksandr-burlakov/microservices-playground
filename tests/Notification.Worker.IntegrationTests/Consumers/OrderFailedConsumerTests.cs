using Notification.Worker.Data;
using Notification.Worker.IntegrationTests.Infrastructure;
using Shared.Contracts.Commands;
using Shared.Contracts.SharedModels;

namespace Notification.Worker.IntegrationTests.Consumers;

public class OrderFailedConsumerTests(WorkerFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NotifyCustomerAboutFailure_IsConsumedAndRecordedInInbox()
    {
        var message = new NotifyCustomerAboutFailure { OrderId = Guid.NewGuid() };
        var messageId = Guid.NewGuid();

        await fixture.SendAsync(QueueNames.NotifyCustomerAboutFailure, message, messageId);
        await fixture.WaitUntilConsumedAsync(messageId, Ct);

        Assert.Equal(1, fixture.Logs.Count($"Failure notification sent for order {message.OrderId}"));
        Assert.Equal(1, await fixture.InboxRowCountAsync(messageId, Ct));
    }

    [Fact]
    public async Task SameOrderInTwoDifferentMessages_IsNotifiedOnce()
    {
        var message = new NotifyCustomerAboutFailure { OrderId = Guid.NewGuid() };
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();

        // Different MessageIds, so the inbox lets both through; the consumer has to catch the second one.
        await fixture.SendAsync(QueueNames.NotifyCustomerAboutFailure, message, first);
        await fixture.WaitUntilConsumedAsync(first, Ct);
        await fixture.SendAsync(QueueNames.NotifyCustomerAboutFailure, message, second);
        await fixture.WaitUntilConsumedAsync(second, Ct);

        Assert.Equal(1, fixture.Logs.Count($"Failure notification sent for order {message.OrderId}"));
        Assert.Equal([NotificationType.Failure], await fixture.SentNotificationsAsync(message.OrderId, Ct));
    }

    [Fact]
    public async Task SameOrderWithAnotherNotificationType_GetsBoth()
    {
        var orderId = Guid.NewGuid();
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();

        await fixture.SendAsync(QueueNames.NotifyCustomerAboutConfirmation,
            new NotifyCustomerAboutConfirmation { OrderId = orderId, Amount = new Money(2.20m, CurrencyCode.EUR) }, first);
        await fixture.WaitUntilConsumedAsync(first, Ct);
        await fixture.SendAsync(QueueNames.NotifyCustomerAboutFailure, new NotifyCustomerAboutFailure { OrderId = orderId }, second);
        await fixture.WaitUntilConsumedAsync(second, Ct);

        Assert.Equal(1, fixture.Logs.Count($"Notification sent for order {orderId}"));
        Assert.Equal(1, fixture.Logs.Count($"Failure notification sent for order {orderId}"));
        var sent = await fixture.SentNotificationsAsync(orderId, Ct);
        Assert.Equal(2, sent.Count);
        Assert.Contains(NotificationType.Confirmation, sent);
        Assert.Contains(NotificationType.Failure, sent);
    }
}
