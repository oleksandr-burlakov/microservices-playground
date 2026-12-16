using E2E.Tests.Infrastructure;

namespace E2E.Tests.Resilience;

public class RabbitMqDownTests(E2EFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Skip = E2EEnvironment.SkipReason, SkipUnless = nameof(E2EEnvironment.Enabled), SkipType = typeof(E2EEnvironment))]
    public async Task OrderIsAcceptedWhileRabbitMqIsDown_AndDeliveredAfterItReturns()
    {
        var product = await fixture.GetProductByNameAsync("Chips");
        Guid orderId;

        await DockerCompose.StopAsync("rabbitmq", Ct);
        try
        {
            // The event goes to the outbox table in the same transaction as the order, so RabbitMQ isn't needed.
            var response = await fixture.PlaceOrderAsync(product.Id, quantity: 2);
            Assert.Equal(201, response.Status);
            orderId = (await fixture.ReadOrderAsync(response)).Id;

            // Nothing can have been delivered yet.
            var logs = await DockerCompose.LogsAsync("notification.worker", Ct);
            Assert.DoesNotContain($"Notification sent for order {orderId}", logs);
        }
        finally
        {
            await DockerCompose.StartAsync("rabbitmq", CancellationToken.None);
        }

        // RabbitMQ is back: the outbox delivers the stored event and the worker handles it.
        // Both sides reconnect with a backoff, so give it more time than the normal path.
        await Poll.UntilAsync(
            async () => (await DockerCompose.LogsAsync("notification.worker", Ct)).Contains($"Notification sent for order {orderId}"),
            TimeSpan.FromSeconds(120),
            $"notification.worker to handle order {orderId} after RabbitMQ returned",
            Ct);

        // And the whole chain (stock, payment) ran after the outage.
        await fixture.WaitForOrderStatusAsync(orderId, "Paid", Ct);
    }
}
