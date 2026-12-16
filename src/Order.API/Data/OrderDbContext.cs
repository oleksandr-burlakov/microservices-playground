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
            entity.Property(o => o.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(Models.OrderStatus.Pending);
            entity.Property(o => o.CancellationReason).HasMaxLength(200);
            // Two events for the same order can be handled by different replicas at once; the loser retries.
            entity.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

            entity.ComplexProperty(o => o.TotalPrice, price =>
            {
                price.Property(m => m.Amount).HasColumnName("TotalPriceAmount");
                price.Property(m => m.CurrencyCode).HasColumnName("TotalPriceCurrency").HasConversion<string>().HasMaxLength(3);
            });
        });
    }
}
