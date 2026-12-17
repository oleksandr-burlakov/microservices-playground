using Notification.Worker.IntegrationTests.Infrastructure;
using Shared.Contracts.Commands;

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
}
