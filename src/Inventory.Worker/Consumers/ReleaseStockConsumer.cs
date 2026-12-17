using Inventory.Worker.Data;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;

namespace Inventory.Worker.Consumers;

/// <summary>
/// Compensation: gives the reserved stock back. The saga waits for the answer,
/// so <see cref="StockReleasedEvent"/> is published on every path, also when there is nothing to release.
/// </summary>
public class ReleaseStockConsumer(InventoryDbContext db, ILogger<ReleaseStockConsumer> logger) : IConsumer<ReleaseInventory>
{
    public async Task Consume(ConsumeContext<ReleaseInventory> context)
    {
        var orderId = context.Message.OrderId;
        var cancellationToken = context.CancellationToken;

        using (logger.BeginScope(new Dictionary<string, object> { ["OrderId"] = orderId }))
        {
            var reservation = await db.Reservations.FirstOrDefaultAsync(r => r.OrderId == orderId, cancellationToken);
            if (reservation is null || reservation.Status != ReservationStatus.Reserved)
            {
                logger.LogInformation("Nothing to release for order {OrderId}", orderId);
                await context.Publish(new StockReleasedEvent { OrderId = orderId }, cancellationToken);
                return;
            }

            reservation.Status = ReservationStatus.Released;
            await db.StockItems
                .Where(s => s.ProductId == reservation.ProductId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Available, x => x.Available + reservation.Quantity)
                    .SetProperty(x => x.Reserved, x => x.Reserved - reservation.Quantity), cancellationToken);

            await context.Publish(new StockReleasedEvent { OrderId = orderId }, cancellationToken);
            logger.LogInformation("Stock released for order {OrderId}", orderId);
        }
    }
}
