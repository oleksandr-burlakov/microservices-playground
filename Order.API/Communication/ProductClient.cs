using System.Net;
using Shared.Contracts.ProductModels;

namespace Order.API.Communication;

public class ProductClient(HttpClient httpClient)
{
    public async Task<ProductDto?> GetProduct(Guid id, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"products/{id}", cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProductDto>(cancellationToken: cancellationToken);
    }
}