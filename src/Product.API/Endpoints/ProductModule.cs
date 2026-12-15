using Carter;
using Shared.Contracts.ProductModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Product.API.Data;
using Shared.Chaos;

namespace Product.API.Endpoints;

public class ProductModule : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/products").WithTags("Products");

        group.MapGet("/", GetAll).WithName("GetProducts");
        group.MapGet("/{id:guid}", GetById).WithName("GetProduct").WithChaos();
    }

    private static async Task<Results<Ok<List<ProductDto>>, ProblemHttpResult>> GetAll(
        ProductDbContext db,
        CancellationToken cancellationToken)
    {
        var products = await db.Products.AsNoTracking()
            .OrderBy(p => p.Name)
            .Select(p => new ProductDto(p.Id, p.Name, p.Price))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(products);
    }

    private static async Task<Results<Ok<ProductDto>, NotFound>> GetById(
        Guid id,
        ProductDbContext db,
        ILogger<ProductModule> logger,
        CancellationToken cancellationToken)
    {
        var product = await db.Products.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new ProductDto(p.Id, p.Name, p.Price))
            .FirstOrDefaultAsync(cancellationToken);

        if (product is null)
        {
            logger.LogInformation("Product with id: {id} not found", id);
            return TypedResults.NotFound();
        }
        return TypedResults.Ok(product);
    }
}
