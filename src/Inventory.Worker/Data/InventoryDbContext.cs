using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Worker.Data;

public class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<StockItem> StockItems => Set<StockItem>();
    public DbSet<StockReservation> Reservations => Set<StockReservation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();

        modelBuilder.Entity<StockItem>(entity =>
        {
            entity.HasKey(s => s.ProductId);
            entity.Property(s => s.ProductId).ValueGeneratedNever();
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_StockItems_Available_NonNegative", "\"Available\" >= 0");
                t.HasCheckConstraint("CK_StockItems_Reserved_NonNegative", "\"Reserved\" >= 0");
            });
        });

        modelBuilder.Entity<StockReservation>(entity =>
        {
            entity.HasKey(r => r.OrderId);
            entity.Property(r => r.OrderId).ValueGeneratedNever();
            entity.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        });
    }
}
