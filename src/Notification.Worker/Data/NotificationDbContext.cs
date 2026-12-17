using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace Notification.Worker.Data;

public class NotificationDbContext(DbContextOptions<NotificationDbContext> options) : DbContext(options)
{
    public DbSet<SentNotification> SentNotifications => Set<SentNotification>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();

        modelBuilder.Entity<SentNotification>(entity =>
        {
            entity.ToTable("SentNotifications");
            // Two copies handled at the same time collide on this key at commit; the retry then skips.
            entity.HasKey(n => new { n.OrderId, n.Type });
            entity.Property(n => n.Type).HasConversion<string>().HasMaxLength(20);
        });
    }
}
