using Shared.Contracts.SharedModels;
using Microsoft.EntityFrameworkCore;

namespace Product.API.Data;

public static class ProductSeeder
{
    // Fixed ids so that requests.http and other services can rely on them across restarts.
    public static readonly Guid ChipsId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid CocaColaId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid FlourId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly Guid SunflowerOilId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static async Task SeedAsync(ProductDbContext db, CancellationToken cancellationToken = default)
    {
        if (await db.Products.AnyAsync(cancellationToken))
            return;

        db.Products.AddRange(
            new Models.Product { Id = ChipsId, Name = "Chips", Price = new Money(1.10m, CurrencyCode.EUR) },
            new Models.Product { Id = CocaColaId, Name = "Coca-Cola", Price = new Money(1.20m, CurrencyCode.EUR) },
            new Models.Product { Id = FlourId, Name = "Flour", Price = new Money(0.50m, CurrencyCode.EUR) },
            new Models.Product { Id = SunflowerOilId, Name = "Sunflower Oil", Price = new Money(0.98m, CurrencyCode.EUR) });

        await db.SaveChangesAsync(cancellationToken);
    }
}
