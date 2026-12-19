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
            entity.ToTable("Payments", table => table.HasCheckConstraint(
                "CK_Payments_AmountUnlessAbandoned", "\"Amount\" IS NOT NULL OR \"Status\" = 'Abandoned'"));
            entity.HasKey(p => p.OrderId);
            entity.Property(p => p.OrderId).ValueGeneratedNever();
            entity.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(p => p.Reason).HasMaxLength(200);
            // The consumer and the sweeper can try to resolve the same row; the loser fails on save and sees the result.
            entity.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

            entity.ComplexProperty(p => p.Amount, price =>
            {
                price.Property(m => m.Amount).HasColumnName("Amount");
                price.Property(m => m.CurrencyCode).HasColumnName("Currency").HasConversion<string>().HasMaxLength(3);
            });
        });
    }
}
