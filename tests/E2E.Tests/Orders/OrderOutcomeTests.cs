using E2E.Tests.Infrastructure;

namespace E2E.Tests.Orders;

/// <summary>The unhappy ends of the chain: the order is cancelled, and the compensation runs.</summary>
public class OrderOutcomeTests(E2EFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Skip = E2EEnvironment.SkipReason, SkipUnless = nameof(E2EEnvironment.Enabled), SkipType = typeof(E2EEnvironment))]
    public async Task ProductWithoutStock_CancelsTheOrder()
    {
        // The seed has no Flour in stock.
        var product = await fixture.GetProductByNameAsync("Flour");

        var response = await fixture.PlaceOrderAsync(product.Id, quantity: 1);
        Assert.Equal(201, response.Status); // accepted first, rejected asynchronously
        var created = await fixture.ReadOrderAsync(response);

        var cancelled = await fixture.WaitForOrderStatusAsync(created.Id, "Cancelled", Ct);
        Assert.Equal("Stock: Out of stock", cancelled.CancellationReason);

        await Poll.UntilAsync(
            async () => (await DockerCompose.LogsAsync("notification.worker", Ct)).Contains($"Failure notification sent for order {created.Id}"),
            TimeSpan.FromSeconds(60),
            $"notification.worker to tell the customer that order {created.Id} failed",
            Ct);
    }

    [Fact(Skip = E2EEnvironment.SkipReason, SkipUnless = nameof(E2EEnvironment.Enabled), SkipType = typeof(E2EEnvironment))]
    public async Task DeclinedPayment_CancelsTheOrderAndReleasesTheStock()
    {
        // 100 x 1.20 EUR = 120 EUR, above the 100 EUR limit of the fake payment gateway.
        var product = await fixture.GetProductByNameAsync("Coca-Cola");

        var response = await fixture.PlaceOrderAsync(product.Id, quantity: 100);
        Assert.Equal(201, response.Status);
        var created = await fixture.ReadOrderAsync(response);

        var cancelled = await fixture.WaitForOrderStatusAsync(created.Id, "Cancelled", Ct);
        Assert.Equal("Payment: Amount over the limit", cancelled.CancellationReason);

        // Compensation: the stock reserved for this order was given back.
        await Poll.UntilAsync(
            async () => (await DockerCompose.LogsAsync("inventory.worker", Ct)).Contains($"Stock released for order {created.Id}"),
            TimeSpan.FromSeconds(60),
            $"inventory.worker to release the stock of order {created.Id}",
            Ct);

        // The customer was told about the failure.
        await Poll.UntilAsync(
            async () => (await DockerCompose.LogsAsync("notification.worker", Ct)).Contains($"Failure notification sent for order {created.Id}"),
            TimeSpan.FromSeconds(60),
            $"notification.worker to tell the customer that order {created.Id} failed",
            Ct);

        // And nobody was told the order was confirmed.
        Assert.DoesNotContain($"Notification sent for order {created.Id}", await DockerCompose.LogsAsync("notification.worker", Ct));
    }
}
