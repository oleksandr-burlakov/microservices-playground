using MassTransit;
using Order.API.Data;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;

namespace Order.API.Sagas;

/// <summary>
/// Orchestrates the order process: reserve stock, charge, notify the customer. See saga.md.
/// Only the happy path lives here so far; failure events are still handled by choreography.
/// </summary>
public class OrderStateMachine : MassTransitStateMachine<OrderState>
{
    public State AwaitingReservation { get; private set; } = null!;
    public State AwaitingCharge { get; private set; } = null!;
    public State Confirmed { get; private set; } = null!;

    public Event<OrderCreatedEvent> OrderCreated { get; private set; } = null!;
    public Event<StockReservedEvent> InventoryReserved { get; private set; } = null!;
    public Event<PaymentCompletedEvent> ChargeSucceeded { get; private set; } = null!;

    public OrderStateMachine()
    {
        InstanceState(x => x.CurrentState);

        Event(() => OrderCreated, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => InventoryReserved, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => ChargeSucceeded, x => x.CorrelateById(context => context.Message.OrderId));

        Initially(
            When(OrderCreated)
                .Then(context => context.Saga.TotalPrice = context.Message.TotalPrice)
                .Send(Queue(QueueNames.ReserveInventory), context => new ReserveInventory
                {
                    OrderId = context.Saga.CorrelationId,
                    ProductId = context.Message.ProductId,
                    Quantity = context.Message.Quantity
                })
                .TransitionTo(AwaitingReservation));

        During(AwaitingReservation,
            When(InventoryReserved)
                .ThenAsync(context => UpdateOrderAsync(context, order => order.MarkReserved()))
                .Send(Queue(QueueNames.ChargePayment), context => new ChargePayment
                {
                    OrderId = context.Saga.CorrelationId,
                    Amount = context.Saga.TotalPrice
                })
                .TransitionTo(AwaitingCharge));

        During(AwaitingCharge,
            When(ChargeSucceeded)
                .ThenAsync(context => UpdateOrderAsync(context, order => order.MarkPaid()))
                .Send(Queue(QueueNames.NotifyCustomerAboutConfirmation), context => new NotifyCustomerAboutConfirmation
                {
                    OrderId = context.Saga.CorrelationId,
                    Amount = context.Message.Amount
                })
                .TransitionTo(Confirmed));
    }

    private static Uri Queue(string name) => new($"queue:{name}");

    /// <summary>
    /// Changes the order through the same DbContext the saga repository uses, so the order status,
    /// the saga row and the outgoing command are committed together. No SaveChanges here on purpose.
    /// </summary>
    private static async Task UpdateOrderAsync(BehaviorContext<OrderState> context, Func<Models.Order, bool> transition)
    {
        var services = context.GetPayload<IServiceProvider>();
        var db = services.GetRequiredService<OrderDbContext>();

        var order = await db.Orders.FindAsync([context.Saga.CorrelationId], context.CancellationToken)
                    ?? throw new InvalidOperationException($"Order {context.Saga.CorrelationId} not found.");

        var before = order.Status;
        var logger = services.GetRequiredService<ILogger<OrderStateMachine>>();
        if (transition(order))
            logger.LogInformation("Order {OrderId} moved {From} -> {To}", order.Id, before, order.Status);
        else
            logger.LogWarning("Order {OrderId} was not moved from {Status}", order.Id, before);
    }
}
