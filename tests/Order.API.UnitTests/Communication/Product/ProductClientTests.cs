using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Order.API.Communication.Product;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Shared.Contracts.ProductModels;
using Shared.Contracts.SharedModels;

namespace Order.API.UnitTests.Communication.Product;

public class ProductClientTests
{
    private static readonly ProductDto Product = new(Guid.NewGuid(), "Keyboard", new Money(49.90m, CurrencyCode.EUR));

    private static ProductClient CreateClient(FakeHttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://product-api/") }, NullLogger<ProductClient>.Instance);

    [Fact]
    public async Task GetProduct_Ok_ReturnsFound()
    {
        var client = CreateClient(FakeHttpMessageHandler.Returning(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Product) }));

        var result = await client.GetProduct(Product.Id, TestContext.Current.CancellationToken);

        var found = Assert.IsType<ProductResult.Found>(result);
        Assert.Equal(Product, found.Product);
    }

    [Fact]
    public async Task GetProduct_Ok_RequestsProductsPath()
    {
        var handler = FakeHttpMessageHandler.Returning(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Product) });

        await CreateClient(handler).GetProduct(Product.Id, TestContext.Current.CancellationToken);

        var uri = Assert.Single(handler.RequestUris);
        Assert.Equal($"http://product-api/products/{Product.Id}", uri!.ToString());
    }

    [Fact]
    public async Task GetProduct_OkWithNullBody_ReturnsNotFound()
    {
        var client = CreateClient(FakeHttpMessageHandler.Returning(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create<ProductDto?>(null) }));

        var result = await client.GetProduct(Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.IsType<ProductResult.NotFound>(result);
    }

    [Fact]
    public async Task GetProduct_404_ReturnsNotFound()
    {
        var client = CreateClient(FakeHttpMessageHandler.Returning(new HttpResponseMessage(HttpStatusCode.NotFound)));

        var result = await client.GetProduct(Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.IsType<ProductResult.NotFound>(result);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task GetProduct_UnavailableStatus_ReturnsUnavailable(HttpStatusCode status)
    {
        var client = CreateClient(FakeHttpMessageHandler.Returning(new HttpResponseMessage(status)));

        var result = await client.GetProduct(Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.IsType<ProductResult.Unavailable>(result);
    }

    public static TheoryData<Exception> UnavailableExceptions => new()
    {
        new HttpRequestException("connection refused"),
        new TimeoutRejectedException("timed out", TimeSpan.FromSeconds(10)),
        new BrokenCircuitException("circuit open")
    };

    [Theory]
    [MemberData(nameof(UnavailableExceptions))]
    public async Task GetProduct_TransportOrResilienceFailure_ReturnsUnavailable(Exception exception)
    {
        var client = CreateClient(FakeHttpMessageHandler.Throwing(exception));

        var result = await client.GetProduct(Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.IsType<ProductResult.Unavailable>(result);
    }

    [Fact]
    public async Task GetProduct_OtherClientError_Throws()
    {
        // Documents current behaviour: a 4xx other than 404/408/429 is not mapped to any ProductResult.
        var client = CreateClient(FakeHttpMessageHandler.Returning(new HttpResponseMessage(HttpStatusCode.BadRequest)));

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetProduct(Guid.NewGuid(), TestContext.Current.CancellationToken));
    }
}
