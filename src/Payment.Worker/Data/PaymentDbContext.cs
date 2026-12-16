using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace Payment.Worker.Data;

public class PaymentDbContext(DbContextOptions<PaymentDbContext> options) : DbContext(options)
{
    public DbSet<PaymentRecord> Payments => Set<PaymentRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();

        modelBuilder.Entity<PaymentRecord>(entity =>
        {
            entity.ToTable("Payments");
            entity.HasKey(p => p.OrderId);
            entity.Property(p => p.OrderId).ValueGeneratedNever();
            entity.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(p => p.Reason).HasMaxLength(200);

            entity.ComplexProperty(p => p.Amount, price =>
            {
                price.Property(m => m.Amount).HasColumnName("Amount");
                price.Property(m => m.CurrencyCode).HasColumnName("Currency").HasConversion<string>().HasMaxLength(3);
            });
        });
    }
}
