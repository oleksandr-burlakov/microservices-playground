using Inventory.Worker.Data;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Shared.Contracts.Events;

namespace Inventory.Worker.Consumers;

public class ReserveStockConsumer(InventoryDbContext db, ILogger<ReserveStockConsumer> logger) : IConsumer<OrderCreatedEvent>
{
    public async Task Consume(ConsumeContext<OrderCreatedEvent> context)
    {
        var message = context.Message;
        var cancellationToken = context.CancellationToken;

        using (logger.BeginScope(new Dictionary<string, object> { ["OrderId"] = message.OrderId }))
        {
            if (await db.Reservations.AnyAsync(r => r.OrderId == message.OrderId, cancellationToken))
            {
                logger.LogInformation("Stock for order {OrderId} was already reserved, skipping", message.OrderId);
                return;
            }

            // One atomic statement: it only succeeds while enough stock is left, so concurrent orders cannot oversell.
            var updated = await db.StockItems
                .Where(s => s.ProductId == message.ProductId && s.Available >= message.Quantity)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Available, x => x.Available - message.Quantity)
                    .SetProperty(x => x.Reserved, x => x.Reserved + message.Quantity), cancellationToken);

            if (updated == 0)
            {
                logger.LogWarning("Not enough stock of product {ProductId} for order {OrderId}", message.ProductId, message.OrderId);
                await context.Publish(new StockReservationFailedEvent
                {
                    OrderId = message.OrderId,
                    Reason = "Out of stock"
                }, cancellationToken);
                return;
            }

            db.Reservations.Add(new StockReservation
            {
                OrderId = message.OrderId,
                ProductId = message.ProductId,
                Quantity = message.Quantity,
                Status = ReservationStatus.Reserved
            });
            await context.Publish(new StockReservedEvent
            {
                OrderId = message.OrderId,
                ProductId = message.ProductId,
                Quantity = message.Quantity,
                TotalPrice = message.TotalPrice
            }, cancellationToken);

            logger.LogInformation("Stock reserved for order {OrderId}", message.OrderId);
        }
    }
}
