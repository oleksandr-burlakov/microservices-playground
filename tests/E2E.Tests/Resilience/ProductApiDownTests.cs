using E2E.Tests.Infrastructure;

namespace E2E.Tests.Resilience;

public class ProductApiDownTests(E2EFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Skip = E2EEnvironment.SkipReason, SkipUnless = nameof(E2EEnvironment.Enabled), SkipType = typeof(E2EEnvironment))]
    public async Task OrderFailsWith503_ThenRecoversWhenProductApiIsBack()
    {
        var product = await fixture.GetProductByNameAsync("Chips");

        await DockerCompose.StopAsync("product.api", Ct);
        try
        {
            // Order.API retries against the dead service, gives up and answers 503 instead of hanging or crashing.
            var response = await fixture.PlaceOrderAsync(product.Id, quantity: 1);
            Assert.Equal(503, response.Status);
        }
        finally
        {
            // Leave the stack healthy for the other tests, even if the assert above failed.
            await DockerCompose.StartAsync("product.api", CancellationToken.None);
            await E2EFixture.WaitUntilReadyAsync(fixture.Product, "Product.API", CancellationToken.None);
        }

        // Product.API is back: the next order goes through. It may take a moment until Order.API's
        // circuit breaker and connection pool notice, so retry the order itself.
        await Poll.UntilAsync(
            async () => (await fixture.PlaceOrderAsync(product.Id, quantity: 1)).Status == 201,
            TimeSpan.FromSeconds(60),
            "Order.API to accept orders again after Product.API returned",
            Ct);
    }
}
