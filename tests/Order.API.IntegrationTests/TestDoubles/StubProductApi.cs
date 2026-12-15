using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Shared.Contracts.ProductModels;
using Shared.Contracts.SharedModels;

namespace Order.API.IntegrationTests.TestDoubles;

/// <summary>
/// Stands in for Product.API. Answers per product id, so tests can run in parallel with their own ids.
/// Unknown ids get a 404, like the real service.
/// </summary>
public sealed class StubProductApi
{
    private readonly ConcurrentDictionary<Guid, Func<HttpResponseMessage>> _responses = new();

    public void Returns(ProductDto product) =>
        _responses[product.Id] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(product) };

    /// <summary>Registers a new product with a unique id and name, so tests can run in parallel and assert by them.</summary>
    public ProductDto AddProduct(decimal price = 2.50m)
    {
        var product = new ProductDto(Guid.NewGuid(), $"Product-{Guid.NewGuid():N}", new Money(price, CurrencyCode.EUR));
        Returns(product);
        return product;
    }

    public void ReturnsStatus(Guid productId, HttpStatusCode status) =>
        _responses[productId] = () => new HttpResponseMessage(status);

    // HttpClientFactory disposes the primary handler when its lifetime ends, so every call gets a fresh one.
    public HttpMessageHandler CreateHandler() => new Handler(this);

    private sealed class Handler(StubProductApi owner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var id = Guid.Parse(request.RequestUri!.Segments[^1]);
            var response = owner._responses.TryGetValue(id, out var factory)
                ? factory()
                : new HttpResponseMessage(HttpStatusCode.NotFound);

            return Task.FromResult(response);
        }
    }
}
