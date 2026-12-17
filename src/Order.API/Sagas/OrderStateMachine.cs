using MassTransit;
using Order.API.Data;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;

namespace Order.API.Sagas;

/// <summary>
/// Orchestrates the order process: reserve stock, charge, notify the customer, and compensate
/// when a step reports a business failure. See saga.md.
/// </summary>
public class OrderStateMachine : MassTransitStateMachine<OrderState>
{
    public State AwaitingReservation { get; private set; } = null!;
    public State AwaitingCharge { get; private set; } = null!;
    public State AwaitingInventoryRelease { get; private set; } = null!;
    public State Confirmed { get; private set; } = null!;
    public State Failed { get; private set; } = null!;

    public Event<OrderCreatedEvent> OrderCreated { get; private set; } = null!;
    public Event<StockReservedEvent> InventoryReserved { get; private set; } = null!;
    public Event<StockReservationFailedEvent> InventoryReserveFailed { get; private set; } = null!;
    public Event<PaymentCompletedEvent> ChargeSucceeded { get; private set; } = null!;
    public Event<PaymentFailedEvent> ChargeDeclined { get; private set; } = null!;
    public Event<StockReleasedEvent> InventoryReleased { get; private set; } = null!;

    public OrderStateMachine()
    {
        InstanceState(x => x.CurrentState);

        Event(() => OrderCreated, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => InventoryReserved, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => InventoryReserveFailed, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => ChargeSucceeded, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => ChargeDeclined, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => InventoryReleased, x => x.CorrelateById(context => context.Message.OrderId));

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

        // An event is ignored only in states where it should be nothing but a duplicate of a reply that was
        // already handled. Anywhere else it is unexpected and throws.
        DuringAny(
            Ignore(OrderCreated));

        During(AwaitingReservation,
            When(InventoryReserved)
                .ThenAsync(context => UpdateOrderAsync(context, order => order.MarkReserved()))
                .Send(Queue(QueueNames.ChargePayment), context => new ChargePayment
                {
                    OrderId = context.Saga.CorrelationId,
                    Amount = context.Saga.TotalPrice
                })
                .TransitionTo(AwaitingCharge),
            When(InventoryReserveFailed)
                .ThenAsync(context => UpdateOrderAsync(context, order => order.Cancel($"Stock: {context.Message.Reason}")))
                .Send(Queue(QueueNames.NotifyCustomerAboutFailure), context => new NotifyCustomerAboutFailure
                {
                    OrderId = context.Saga.CorrelationId
                })
                .TransitionTo(Failed));

        During(AwaitingCharge,
            Ignore(InventoryReserved),
            When(ChargeSucceeded)
                .ThenAsync(context => UpdateOrderAsync(context, order => order.MarkPaid()))
                .Send(Queue(QueueNames.NotifyCustomerAboutConfirmation), context => new NotifyCustomerAboutConfirmation
                {
                    OrderId = context.Saga.CorrelationId,
                    Amount = context.Message.Amount
                })
                .TransitionTo(Confirmed),
            // The customer is told right away. Releasing the stock is internal, but the saga waits for it.
            When(ChargeDeclined)
                .ThenAsync(context => UpdateOrderAsync(context, order => order.Cancel($"Payment: {context.Message.Reason}")))
                .Send(Queue(QueueNames.NotifyCustomerAboutFailure), context => new NotifyCustomerAboutFailure
                {
                    OrderId = context.Saga.CorrelationId
                })
                .Send(Queue(QueueNames.ReleaseInventory), context => new ReleaseInventory
                {
                    OrderId = context.Saga.CorrelationId
                })
                .TransitionTo(AwaitingInventoryRelease));

        During(AwaitingInventoryRelease,
            Ignore(InventoryReserved),
            Ignore(ChargeDeclined),
            When(InventoryReleased)
                .TransitionTo(Failed));

        During(Confirmed,
            Ignore(InventoryReserved),
            Ignore(ChargeSucceeded));

        // Failed is reached both from a failed reservation and from a declined charge, so for some of these
        // the reply could in theory contradict the first one instead of repeating it. That should not happen
        // while each command is sent once per order. ChargeSucceeded is left out on purpose: money may have moved.
        During(Failed,
            Ignore(InventoryReserved),
            Ignore(InventoryReserveFailed),
            Ignore(ChargeDeclined),
            Ignore(InventoryReleased));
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
