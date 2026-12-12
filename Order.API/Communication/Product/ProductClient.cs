using System.Net;
using Polly;
using Shared.Contracts.ProductModels;

namespace Order.API.Communication.Product;

public class ProductClient(HttpClient httpClient, ILogger<ProductClient> logger)
{
    public async Task<ProductResult> GetProduct(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await httpClient.GetAsync($"products/{id}", cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
                return new ProductResult.NotFound();

            response.EnsureSuccessStatusCode();
            var product = await response.Content.ReadFromJsonAsync<ProductDto>(cancellationToken: cancellationToken);

            return product is null ? new ProductResult.NotFound() : new ProductResult.Found(product);
        }
        catch (Exception ex) when (IsUnavailable(ex))
        {
            logger.LogWarning(ex, "Product API is unavailable, product {ProductId}", id);
            return new ProductResult.Unavailable();
        }
    }

    private static bool IsUnavailable(Exception exception) => exception switch
    {
        ExecutionRejectedException => true,
        HttpRequestException { StatusCode: null } => true,
        HttpRequestException { StatusCode: { } status } => (int)status >= 500
            || status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests,
        _ => false
    };
}
