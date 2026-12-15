using System.Net.Http.Json;
using Product.API.IntegrationTests.Infrastructure;
using Shared.Contracts.ProductModels;

namespace Product.API.IntegrationTests.Products;

public class GetProductsTests(ProductApiFixture fixture)
{
    private readonly HttpClient _client = fixture.CreateClient();

    [Fact]
    public async Task GetProducts_ReturnsSeededProductsSortedByName()
    {
        var products = await _client.GetFromJsonAsync<List<ProductDto>>(
            "/products", TestContext.Current.CancellationToken);

        Assert.NotNull(products);
        Assert.Equal(["Chips", "Coca-Cola", "Flour", "Sunflower Oil"], products.Select(p => p.Name));
    }
}
