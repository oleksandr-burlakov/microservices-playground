using Microsoft.EntityFrameworkCore;

namespace Inventory.Worker.Data;

/// <summary>Seeds one stock row per catalog product. The ids are the fixed ids from Product.API's seeder.</summary>
public static class InventorySeeder
{
    public static readonly Guid ChipsId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid CocaColaId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid FlourId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly Guid SunflowerOilId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static void Seed(DbContext context)
    {
        var items = context.Set<StockItem>();
        if (items.Any())
            return;

        items.AddRange(CreateItems());
        context.SaveChanges();
    }

    public static async Task SeedAsync(DbContext context, CancellationToken cancellationToken = default)
    {
        var items = context.Set<StockItem>();
        if (await items.AnyAsync(cancellationToken))
            return;

        items.AddRange(CreateItems());
        await context.SaveChangesAsync(cancellationToken);
    }

    // Flour is always out of stock, so the "no stock" path can be tested deterministically.
    private static StockItem[] CreateItems() =>
    [
        new() { ProductId = ChipsId, Available = 100 },
        new() { ProductId = CocaColaId, Available = 1000 },
        new() { ProductId = FlourId, Available = 0 },
        new() { ProductId = SunflowerOilId, Available = 10 }
    ];
}
