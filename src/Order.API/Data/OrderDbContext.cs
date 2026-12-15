using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace Order.API.Data;

public class OrderDbContext(DbContextOptions<OrderDbContext> options) : DbContext(options)
{
    public DbSet<Models.Order> Orders => Set<Models.Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();

        modelBuilder.Entity<Models.Order>(entity =>
        {
            entity.HasKey(o => o.Id);
            entity.Property(o => o.Id).ValueGeneratedNever();

            entity.ComplexProperty(o => o.TotalPrice, price =>
            {
                price.Property(m => m.Amount).HasColumnName("TotalPriceAmount");
                price.Property(m => m.CurrencyCode).HasColumnName("TotalPriceCurrency").HasConversion<string>().HasMaxLength(3);
            });
        });
    }
}
