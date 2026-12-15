using Shared.Contracts.ProductModels;

namespace Order.API.Communication.Product;

public abstract record ProductResult
{
    // Private, so no other variants can be declared outside this type.
    private ProductResult() { }

    public sealed record Found(ProductDto Product) : ProductResult;

    public sealed record NotFound : ProductResult;

    public sealed record Unavailable : ProductResult;
}
