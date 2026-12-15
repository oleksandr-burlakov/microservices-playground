using Notification.Worker.IntegrationTests.Infrastructure;
using Shared.Contracts.Events;
using Shared.Contracts.SharedModels;

namespace Notification.Worker.IntegrationTests.Consumers;

public class OrderCreatedConsumerTests(WorkerFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static OrderCreatedEvent NewEvent() => new()
    {
        OrderId = Guid.NewGuid(),
        ProductName = "Chips",
        Quantity = 2,
        TotalPrice = new Money(2.20m, CurrencyCode.EUR),
        CreatedAt = DateTime.UtcNow
    };

    [Fact]
    public async Task OrderCreatedEvent_IsConsumedAndRecordedInInbox()
    {
        var message = NewEvent();
        var messageId = Guid.NewGuid();

        await fixture.PublishAsync(message, messageId);
        await fixture.WaitUntilConsumedAsync(messageId, Ct);

        Assert.Equal(1, fixture.Logs.Count($"Notification sent for order {message.OrderId}"));
        Assert.Equal(1, await fixture.InboxRowCountAsync(messageId, Ct));
    }

    [Fact]
    public async Task SameMessageDeliveredTwice_IsHandledOnce()
    {
        var message = NewEvent();
        var messageId = Guid.NewGuid();

        await fixture.PublishAsync(message, messageId);
        await fixture.PublishAsync(message, messageId);
        await fixture.WaitUntilConsumedAsync(messageId, Ct);

        // Give the duplicate time to be picked up and (correctly) skipped by the inbox before counting.
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);

        Assert.Equal(1, fixture.Logs.Count($"Notification sent for order {message.OrderId}"));
        Assert.Equal(1, await fixture.InboxRowCountAsync(messageId, Ct));
    }
}
