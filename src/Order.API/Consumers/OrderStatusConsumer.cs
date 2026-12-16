using MassTransit;
using Microsoft.EntityFrameworkCore;
using Order.API.Data;
using Shared.Contracts.Events;

namespace Order.API.Consumers;

/// <summary>
/// Moves the order along as the outcome events of the other services arrive.
/// Transition rules live on the order, so late or duplicate events are ignored.
/// </summary>
public class OrderStatusConsumer(OrderDbContext db, ILogger<OrderStatusConsumer> logger) :
    IConsumer<StockReservedEvent>,
    IConsumer<StockReservationFailedEvent>,
    IConsumer<PaymentCompletedEvent>,
    IConsumer<PaymentFailedEvent>
{
    public Task Consume(ConsumeContext<StockReservedEvent> context) =>
        Apply(context.Message.OrderId, "stock reserved", o => o.MarkReserved(), context.CancellationToken);

    public Task Consume(ConsumeContext<StockReservationFailedEvent> context) =>
        Apply(context.Message.OrderId, "stock reservation failed",
            o => o.Cancel($"Stock: {context.Message.Reason}"), context.CancellationToken);

    public Task Consume(ConsumeContext<PaymentCompletedEvent> context) =>
        Apply(context.Message.OrderId, "payment completed", o => o.MarkPaid(), context.CancellationToken);

    public Task Consume(ConsumeContext<PaymentFailedEvent> context) =>
        Apply(context.Message.OrderId, "payment failed",
            o => o.Cancel($"Payment: {context.Message.Reason}"), context.CancellationToken);

    private async Task Apply(Guid orderId, string what, Func<Models.Order, bool> transition, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null)
        {
            logger.LogWarning("Order {OrderId} not found for event: {Event}", orderId, what);
            return;
        }

        var before = order.Status;
        if (!transition(order))
        {
            logger.LogInformation("Order {OrderId} ignored event '{Event}' in status {Status}", orderId, what, before);
            return;
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Order {OrderId} moved {From} -> {To} on '{Event}'", orderId, before, order.Status, what);
    }
}
