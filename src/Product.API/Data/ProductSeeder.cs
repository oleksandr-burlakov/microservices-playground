using Shared.Contracts.SharedModels;
using Microsoft.EntityFrameworkCore;

namespace Product.API.Data;

public static class ProductSeeder
{
    public static readonly Guid ChipsId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid CocaColaId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid FlourId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly Guid SunflowerOilId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static void Seed(DbContext context)
    {
        var products = context.Set<Models.Product>();
        if (products.Any())
            return;

        products.AddRange(CreateProducts());
        context.SaveChanges();
    }

    public static async Task SeedAsync(DbContext context, CancellationToken cancellationToken = default)
    {
        var products = context.Set<Models.Product>();
        if (await products.AnyAsync(cancellationToken))
            return;

        products.AddRange(CreateProducts());
        await context.SaveChangesAsync(cancellationToken);
    }

    private static Models.Product[] CreateProducts() =>
    [
        new() { Id = ChipsId, Name = "Chips", Price = new Money(1.10m, CurrencyCode.EUR) },
        new() { Id = CocaColaId, Name = "Coca-Cola", Price = new Money(1.20m, CurrencyCode.EUR) },
        new() { Id = FlourId, Name = "Flour", Price = new Money(0.50m, CurrencyCode.EUR) },
        new() { Id = SunflowerOilId, Name = "Sunflower Oil", Price = new Money(0.98m, CurrencyCode.EUR) }
    ];
}
