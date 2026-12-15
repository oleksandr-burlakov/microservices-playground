using System.Net;
using System.Net.Http.Json;
using Product.API.Data;
using Product.API.IntegrationTests.Infrastructure;
using Shared.Contracts.ProductModels;
using Shared.Contracts.SharedModels;

namespace Product.API.IntegrationTests.Products;

public class GetProductByIdTests(ProductApiFixture fixture)
{
    private readonly HttpClient _client = fixture.CreateClient();

    [Fact]
    public async Task GetProduct_ReturnsProductWithPrice()
    {
        var product = await _client.GetFromJsonAsync<ProductDto>(
            $"/products/{ProductSeeder.ChipsId}", TestContext.Current.CancellationToken);

        Assert.Equal(new ProductDto(ProductSeeder.ChipsId, "Chips", new Money(1.10m, CurrencyCode.EUR)), product);
    }

    [Fact]
    public async Task GetProduct_UnknownId_Returns404()
    {
        var response = await _client.GetAsync($"/products/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetProduct_NonGuidId_Returns404()
    {
        var response = await _client.GetAsync("/products/not-a-guid", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
