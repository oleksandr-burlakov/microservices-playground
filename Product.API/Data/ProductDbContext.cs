using Microsoft.EntityFrameworkCore;

namespace Product.API.Data;

public class ProductDbContext(DbContextOptions<ProductDbContext> options) : DbContext(options)
{
    public DbSet<Models.Product> Products => Set<Models.Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Models.Product>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).ValueGeneratedNever();
            entity.Property(p => p.Name).IsRequired().HasMaxLength(200);

            entity.ComplexProperty(p => p.Price, price =>
            {
                price.Property(m => m.Amount).HasColumnName("PriceAmount");
                price.Property(m => m.CurrencyCode).HasColumnName("PriceCurrency").HasConversion<string>().HasMaxLength(3);
            });
        });
    }
}
