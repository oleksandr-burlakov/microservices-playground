using MassTransit;
using Microsoft.Extensions.Options;
using Order.API.Configuration.Options;
using Order.API.Data;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;

namespace Order.API.Sagas;

/// <summary>
/// Orchestrates the order process: reserve stock, charge, notify the customer, and compensate
/// when a step reports a business failure or faults. See saga.md.
/// </summary>
public class OrderStateMachine : MassTransitStateMachine<OrderState>
{
    private readonly SagaOptions _options;

    public State AwaitingReservation { get; private set; } = null!;
    public State AwaitingCharge { get; private set; } = null!;
    public State AwaitingInventoryRelease { get; private set; } = null!;
    public State Confirmed { get; private set; } = null!;
    public State Failed { get; private set; } = null!;

    /// <summary>Releasing the stock kept faulting. The stock stays held until someone fixes it (see saga.md).</summary>
    public State ReleaseFailed { get; private set; } = null!;

    public Event<OrderCreatedEvent> OrderCreated { get; private set; } = null!;
    public Event<StockReservedEvent> InventoryReserved { get; private set; } = null!;
    public Event<StockReservationFailedEvent> InventoryReserveFailed { get; private set; } = null!;
    public Event<PaymentCompletedEvent> ChargeSucceeded { get; private set; } = null!;
    public Event<PaymentFailedEvent> ChargeDeclined { get; private set; } = null!;
    public Event<StockReleasedEvent> InventoryReleased { get; private set; } = null!;

    // A worker kept throwing on the command until its retries ran out.
    public Event<Fault<ReserveInventory>> ReserveInventoryFaulted { get; private set; } = null!;
    public Event<Fault<ChargePayment>> ChargePaymentFaulted { get; private set; } = null!;
    public Event<Fault<ReleaseInventory>> ReleaseInventoryFaulted { get; private set; } = null!;

    /// <summary>Sends <c>ReleaseInventory</c> again after a delay, through Quartz.</summary>
    public Schedule<OrderState, RetryRelease> ReleaseRetry { get; private set; } = null!;

    public OrderStateMachine(IOptions<SagaOptions> options)
    {
        _options = options.Value;

        InstanceState(x => x.CurrentState);

        Event(() => OrderCreated, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => InventoryReserved, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => InventoryReserveFailed, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => ChargeSucceeded, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => ChargeDeclined, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => InventoryReleased, x => x.CorrelateById(context => context.Message.OrderId));

        // A fault carries the original command, so the order id is one level deeper.
        Event(() => ReserveInventoryFaulted, x => x.CorrelateById(context => context.Message.Message.OrderId));
        Event(() => ChargePaymentFaulted, x => x.CorrelateById(context => context.Message.Message.OrderId));
        Event(() => ReleaseInventoryFaulted, x => x.CorrelateById(context => context.Message.Message.OrderId));

        Schedule(() => ReleaseRetry, saga => saga.ReleaseRetryTokenId, schedule =>
        {
            schedule.DelayProvider = context => ReleaseRetryDelay(context.Saga.ReleaseRetryCount);
            schedule.Received = x => x.CorrelateById(context => context.Message.OrderId);
        });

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
        // already handled (or a scheduled message that is no longer needed). Anywhere else it is unexpected and throws.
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
            FailBeforeReservation(When(InventoryReserveFailed), context => $"Stock: {context.Message.Reason}"),
            // Nothing was reserved: the stock update was rolled back with the rest of the consumer's transaction.
            FailBeforeReservation(When(ReserveInventoryFaulted), _ => "Stock: reservation failed"));

        During(AwaitingCharge,
            Ignore(InventoryReserved),
            Ignore(ReserveInventoryFaulted),
            When(ChargeSucceeded)
                .ThenAsync(context => UpdateOrderAsync(context, order => order.MarkPaid()))
                .Send(Queue(QueueNames.NotifyCustomerAboutConfirmation), context => new NotifyCustomerAboutConfirmation
                {
                    OrderId = context.Saga.CorrelationId,
                    Amount = context.Message.Amount
                })
                .TransitionTo(Confirmed),
            FailAfterReservation(When(ChargeDeclined), context => $"Payment: {context.Message.Reason}"),
            // No money moved: the consumer of ChargePayment never calls the gateway. The stock is reserved, though.
            FailAfterReservation(When(ChargePaymentFaulted), _ => "Payment: charge failed"));

        During(AwaitingInventoryRelease,
            Ignore(InventoryReserved),
            Ignore(ChargeDeclined),
            Ignore(ReserveInventoryFaulted),
            Ignore(ChargePaymentFaulted),
            // Compensation has to succeed eventually, so a fault means "not yet": try again later, then give up.
            When(ReleaseInventoryFaulted)
                .IfElse(context => context.Saga.ReleaseRetryCount < _options.ReleaseMaxRetries,
                    retry => retry
                        .Then(context => context.Saga.ReleaseRetryCount++)
                        .Schedule(ReleaseRetry, context => new RetryRelease { OrderId = context.Saga.CorrelationId }),
                    giveUp => giveUp
                        .Then(LogReleaseGivenUp)
                        .TransitionTo(ReleaseFailed)),
            When(ReleaseRetry.Received)
                .Send(Queue(QueueNames.ReleaseInventory), context => new ReleaseInventory
                {
                    OrderId = context.Saga.CorrelationId
                }),
            // Best effort: a retry already on its way is ignored in Failed.
            When(InventoryReleased)
                .Unschedule(ReleaseRetry)
                .TransitionTo(Failed));

        During(Confirmed,
            Ignore(InventoryReserved),
            Ignore(ChargeSucceeded),
            Ignore(ReserveInventoryFaulted));

        // Failed is reached both from a failed reservation and from a declined charge, so for some of these
        // the reply could in theory contradict the first one instead of repeating it. That should not happen
        // while each command is sent once per order. ChargeSucceeded is left out on purpose: money may have moved.
        During(Failed,
            Ignore(InventoryReserved),
            Ignore(InventoryReserveFailed),
            Ignore(ChargeDeclined),
            Ignore(InventoryReleased),
            Ignore(ReserveInventoryFaulted),
            Ignore(ChargePaymentFaulted),
            // Several release commands can be in flight (retries, or a person moving them back from the error queue).
            Ignore(ReleaseInventoryFaulted),
            Ignore(ReleaseRetry.AnyReceived));

        // A person can move the release commands back from release-inventory_error; a release that works ends the saga.
        During(ReleaseFailed,
            Ignore(InventoryReserved),
            Ignore(InventoryReserveFailed),
            Ignore(ChargeDeclined),
            Ignore(ReserveInventoryFaulted),
            Ignore(ChargePaymentFaulted),
            Ignore(ReleaseInventoryFaulted),
            Ignore(ReleaseRetry.AnyReceived),
            When(InventoryReleased)
                .TransitionTo(Failed));
    }

    private EventActivityBinder<OrderState, T> FailBeforeReservation<T>(
        EventActivityBinder<OrderState, T> binder, Func<BehaviorContext<OrderState, T>, string> reason) where T : class =>
        binder
            .ThenAsync(context => UpdateOrderAsync(context, order => order.Cancel(reason(context))))
            .Send(Queue(QueueNames.NotifyCustomerAboutFailure), context => new NotifyCustomerAboutFailure
            {
                OrderId = context.Saga.CorrelationId
            })
            .TransitionTo(Failed);

    private EventActivityBinder<OrderState, T> FailAfterReservation<T>(
        EventActivityBinder<OrderState, T> binder, Func<BehaviorContext<OrderState, T>, string> reason) where T : class =>
        binder
            .ThenAsync(context => UpdateOrderAsync(context, order => order.Cancel(reason(context))))
            .Send(Queue(QueueNames.NotifyCustomerAboutFailure), context => new NotifyCustomerAboutFailure
            {
                OrderId = context.Saga.CorrelationId
            })
            .Send(Queue(QueueNames.ReleaseInventory), context => new ReleaseInventory
            {
                OrderId = context.Saga.CorrelationId
            })
            .TransitionTo(AwaitingInventoryRelease);

    private TimeSpan ReleaseRetryDelay(int retry)
    {
        var exponential = _options.ReleaseRetryBaseDelay * Math.Pow(2, Math.Max(retry - 1, 0));
        var jitter = 0.8 + Random.Shared.NextDouble() * 0.4;
        return exponential * jitter;
    }

    private void LogReleaseGivenUp(BehaviorContext<OrderState, Fault<ReleaseInventory>> context)
    {
        var logger = context.GetPayload<IServiceProvider>().GetRequiredService<ILogger<OrderStateMachine>>();
        logger.LogError("Releasing the stock for order {OrderId} failed after {Retries} retries; the stock stays held until someone acts",
            context.Saga.CorrelationId, context.Saga.ReleaseRetryCount);
    }

    private static Uri Queue(string name) => new($"queue:{name}");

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
