using E2E.Tests.Infrastructure;
using Shared.Contracts.SharedModels;

namespace E2E.Tests.Orders;

public class PlaceOrderTests(E2EFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Skip = E2EEnvironment.SkipReason, SkipUnless = nameof(E2EEnvironment.Enabled), SkipType = typeof(E2EEnvironment))]
    public async Task FullChain_OrderIsReservedPaidAndCustomerIsNotified()
    {
        // Product.API: a real seeded product.
        var product = await fixture.GetProductByNameAsync("Coca-Cola");

        // Order.API: calls Product.API over the compose network, saves, publishes through the outbox.
        var response = await fixture.PlaceOrderAsync(product.Id, quantity: 3);
        Assert.Equal(201, response.Status);
        var created = await fixture.ReadOrderAsync(response);
        Assert.Equal(new Money(3.60m, CurrencyCode.EUR), created.TotalPrice);
        Assert.Equal("Pending", created.Status);

        // The order can be read back. Its status is not compared: it moves on by itself.
        var fetched = await fixture.Order.GetAsync($"/orders/{created.Id}");
        Assert.Equal(200, fetched.Status);
        var read = await fixture.ReadOrderAsync(fetched);
        Assert.Equal((created.Id, created.ProductId, created.Quantity, created.TotalPrice),
            (read.Id, read.ProductId, read.Quantity, read.TotalPrice));

        // Inventory.Worker reserves the stock, Payment.Worker charges, and Order.API follows both events.
        var paid = await fixture.WaitForOrderStatusAsync(created.Id, "Paid", Ct);
        Assert.Null(paid.CancellationReason);

        // Notification.Worker reacts to the payment. Its log line is its only visible effect.
        await Poll.UntilAsync(
            async () => (await DockerCompose.LogsAsync("notification.worker", Ct)).Contains($"Notification sent for order {created.Id}"),
            TimeSpan.FromSeconds(60),
            $"notification.worker to log that it handled order {created.Id}",
            Ct);
    }

    [Fact(Skip = E2EEnvironment.SkipReason, SkipUnless = nameof(E2EEnvironment.Enabled), SkipType = typeof(E2EEnvironment))]
    public async Task UnknownProduct_Returns400()
    {
        var response = await fixture.PlaceOrderAsync(Guid.NewGuid(), quantity: 1);

        Assert.Equal(400, response.Status);
    }
}
