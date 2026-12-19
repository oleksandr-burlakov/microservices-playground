using MassTransit;
using Microsoft.Extensions.Options;
using Order.API.Configuration.Options;
using Order.API.Data;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;

namespace Order.API.Sagas;

/// <summary>
/// Orchestrates the order process: reserve stock, charge, notify the customer, and compensate
/// when a step reports a business failure, faults, or stays silent past its deadline. See saga.md.
/// </summary>
public class OrderStateMachine : MassTransitStateMachine<OrderState>
{
    private readonly SagaOptions _options;

    public State AwaitingReservation { get; private set; } = null!;
    public State AwaitingCharge { get; private set; } = null!;

    /// <summary>The saga stopped waiting for the charge and asked Payment to abandon it. Payment's answer decides.</summary>
    public State AbandoningCharge { get; private set; } = null!;

    /// <summary>Payment never answered <c>AbandonCharge</c>. A person has to look; a late answer continues the flow.</summary>
    public State ChargeUnresolved { get; private set; } = null!;

    public State AwaitingInventoryRelease { get; private set; } = null!;
    public State Confirmed { get; private set; } = null!;
    public State Failed { get; private set; } = null!;

    /// <summary>Releasing the stock kept failing. The stock stays held until someone fixes it (see saga.md).</summary>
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

    /// <summary>The saga's <c>DeadlineAt</c> passed. Only the one carrying the current token counts.</summary>
    public Event<DeadlineReached> DeadlineReached { get; private set; } = null!;

    public OrderStateMachine(IOptions<SagaOptions> options)
    {
        _options = options.Value;

        InstanceState(x => x.CurrentState);

        Event(() => OrderCreated, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => InventoryReserved, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => InventoryReserveFailed, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => ChargeSucceeded, x =>
        {
            x.CorrelateById(context => context.Message.OrderId);
            // MassTransit drops a message whose saga is gone (deleted after FinishedSagaRetention). Fine for the
            // other replies, but a success means money moved: it faults instead, so it reaches a person.
            x.OnMissingInstance(m => m.Fault());
        });
        Event(() => ChargeDeclined, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => InventoryReleased, x => x.CorrelateById(context => context.Message.OrderId));
        Event(() => DeadlineReached, x => x.CorrelateById(context => context.Message.OrderId));

        // A fault carries the original command, so the order id is one level deeper.
        Event(() => ReserveInventoryFaulted, x => x.CorrelateById(context => context.Message.Message.OrderId));
        Event(() => ChargePaymentFaulted, x => x.CorrelateById(context => context.Message.Message.OrderId));
        Event(() => ReleaseInventoryFaulted, x => x.CorrelateById(context => context.Message.Message.OrderId));

        Initially(
            When(OrderCreated)
                .Then(context => context.Saga.TotalPrice = context.Message.TotalPrice)
                .Send(Queue(QueueNames.ReserveInventory), context => new ReserveInventory
                {
                    OrderId = context.Saga.CorrelationId,
                    ProductId = context.Message.ProductId,
                    Quantity = context.Message.Quantity
                })
                .Then(context => SetDeadline(context.Saga, _options.ReservationDeadline))
                .TransitionTo(AwaitingReservation));

        // An event is ignored only in states where it should be nothing but a duplicate of a reply that was
        // already handled. Anywhere else it is unexpected and throws.
        DuringAny(
            Ignore(OrderCreated),
            // A deadline that is no longer current: the saga moved on (and maybe set a new one) after it was fired.
            When(DeadlineReached, context => !IsCurrent(context))
                .Then(context => Logger(context).LogDebug("Stale deadline for order {OrderId} ignored", context.Saga.CorrelationId)));

        During(AwaitingReservation,
            When(InventoryReserved)
                .ThenAsync(context => UpdateOrderAsync(context, order => order.MarkReserved()))
                .Send(Queue(QueueNames.ChargePayment), context => new ChargePayment
                {
                    OrderId = context.Saga.CorrelationId,
                    Amount = context.Saga.TotalPrice
                })
                .Then(context => SetDeadline(context.Saga, _options.ChargeDeadline))
                .TransitionTo(AwaitingCharge),
            FailBeforeReservation(When(InventoryReserveFailed), context => $"Stock: {context.Message.Reason}"),
            // Nothing was reserved: the stock update was rolled back with the rest of the consumer's transaction.
            FailBeforeReservation(When(ReserveInventoryFaulted), _ => "Stock: reservation failed"),
            // No re-send: the command is still in the queue if the worker is down. A late reservation is released (Failed).
            FailBeforeReservation(WhenDeadline(), _ => "Stock: no answer"));

        During(AwaitingCharge,
            Ignore(InventoryReserved),
            Ignore(ReserveInventoryFaulted),
            Confirm(When(ChargeSucceeded)),
            FailAfterReservation(When(ChargeDeclined), context => $"Payment: {context.Message.Reason}"),
            // The saga never cancels a charge on its own: Payment's row decides what really happened.
            AbandonCharge(When(ChargePaymentFaulted)),
            AbandonCharge(WhenDeadline()));

        During(AbandoningCharge,
            Ignore(InventoryReserved),
            Ignore(ReserveInventoryFaulted),
            Ignore(ChargePaymentFaulted),
            // The customer wanted it and paid; only our timing was off.
            Confirm(When(ChargeSucceeded)),
            FailAfterReservation(When(ChargeDeclined), context => $"Payment: {context.Message.Reason}"),
            WhenDeadline()
                .Then(context => Logger(context).LogError(
                    "Payment did not answer for order {OrderId} after the charge was abandoned; a person has to check it",
                    context.Saga.CorrelationId))
                .TransitionTo(ChargeUnresolved));

        During(ChargeUnresolved,
            Ignore(InventoryReserved),
            Ignore(ReserveInventoryFaulted),
            Ignore(ChargePaymentFaulted),
            Confirm(When(ChargeSucceeded)),
            FailAfterReservation(When(ChargeDeclined), context => $"Payment: {context.Message.Reason}"));

        During(AwaitingInventoryRelease,
            Ignore(InventoryReserved),
            Ignore(ChargeDeclined),
            Ignore(ReserveInventoryFaulted),
            Ignore(ChargePaymentFaulted),
            // A fault and silence get the same policy: the attempt's deadline sends the release again.
            When(ReleaseInventoryFaulted)
                .Then(context => Logger(context).LogWarning(
                    "Releasing the stock for order {OrderId} faulted; it is sent again when the attempt's deadline passes",
                    context.Saga.CorrelationId)),
            WhenDeadline()
                .IfElse(context => context.Saga.ReleaseRetryCount < _options.ReleaseMaxRetries,
                    retry => retry
                        .Then(context => context.Saga.ReleaseRetryCount++)
                        .Send(Queue(QueueNames.ReleaseInventory), context => new ReleaseInventory
                        {
                            OrderId = context.Saga.CorrelationId
                        })
                        .Then(context => SetDeadline(context.Saga, ReleaseAttemptDelay(context.Saga.ReleaseRetryCount + 1))),
                    giveUp => giveUp
                        .Then(context => Logger(context).LogError(
                            "Releasing the stock for order {OrderId} failed after {Retries} retries; the stock stays held until someone acts",
                            context.Saga.CorrelationId, context.Saga.ReleaseRetryCount))
                        .TransitionTo(ReleaseFailed)),
            Finish(When(InventoryReleased), Failed));

        During(Confirmed,
            Ignore(InventoryReserved),
            Ignore(ChargeSucceeded),
            Ignore(ReserveInventoryFaulted),
            Ignore(ChargePaymentFaulted),
            WhenDeadline().Finalize());

        // ChargeSucceeded is left out on purpose: the saga only cancels after Payment said no money moved,
        // so a success here is a bug, and it goes to the error queue for a person.
        During(Failed,
            Ignore(InventoryReserveFailed),
            Ignore(ChargeDeclined),
            Ignore(InventoryReleased),
            Ignore(ReserveInventoryFaulted),
            Ignore(ChargePaymentFaulted),
            // Several release commands can be in flight (retries, or a person moving them back from the error queue).
            Ignore(ReleaseInventoryFaulted),
            // The reservation went through after the saga stopped waiting for it: give the stock back.
            StartRelease(When(InventoryReserved)),
            WhenDeadline().Finalize());

        // A person can move the release commands back from release-inventory_error; a release that works ends the saga.
        During(ReleaseFailed,
            Ignore(InventoryReserved),
            Ignore(InventoryReserveFailed),
            Ignore(ChargeDeclined),
            Ignore(ReserveInventoryFaulted),
            Ignore(ChargePaymentFaulted),
            Ignore(ReleaseInventoryFaulted),
            Finish(When(InventoryReleased), Failed));

        // Finalize() after FinishedSagaRetention moves the saga to Final, and the repository deletes its row.
        SetCompletedWhenFinalized();
    }

    /// <summary>The current deadline. Handling it consumes the token, so the same deadline can't act twice.</summary>
    private EventActivityBinder<OrderState, DeadlineReached> WhenDeadline() =>
        When(DeadlineReached, IsCurrent)
            .Then(context => ClearDeadline(context.Saga));

    private static bool IsCurrent(BehaviorContext<OrderState, DeadlineReached> context) =>
        context.Saga.DeadlineToken == context.Message.Token;

    private static void SetDeadline(OrderState saga, TimeSpan delay)
    {
        saga.DeadlineAt = DateTimeOffset.UtcNow + delay;
        saga.DeadlineToken = Guid.NewGuid();
    }

    private static void ClearDeadline(OrderState saga)
    {
        saga.DeadlineAt = null;
        saga.DeadlineToken = null;
    }

    /// <summary>Enters a finished state; the saga row is deleted when the retention deadline passes.</summary>
    private EventActivityBinder<OrderState, T> Finish<T>(EventActivityBinder<OrderState, T> binder, State state) where T : class =>
        binder
            .Then(context => SetDeadline(context.Saga, _options.FinishedSagaRetention))
            .TransitionTo(state);

    private EventActivityBinder<OrderState, PaymentCompletedEvent> Confirm(EventActivityBinder<OrderState, PaymentCompletedEvent> binder) =>
        Finish(binder
            .ThenAsync(context => UpdateOrderAsync(context, order => order.MarkPaid()))
            .Send(Queue(QueueNames.NotifyCustomerAboutConfirmation), context => new NotifyCustomerAboutConfirmation
            {
                OrderId = context.Saga.CorrelationId,
                Amount = context.Message.Amount
            }), Confirmed);

    private EventActivityBinder<OrderState, T> AbandonCharge<T>(EventActivityBinder<OrderState, T> binder) where T : class =>
        binder
            .Send(Queue(QueueNames.AbandonCharge), context => new AbandonCharge
            {
                OrderId = context.Saga.CorrelationId
            })
            .Then(context => SetDeadline(context.Saga, _options.AbandonChargeDeadline))
            .TransitionTo(AbandoningCharge);

    private EventActivityBinder<OrderState, T> FailBeforeReservation<T>(
        EventActivityBinder<OrderState, T> binder, Func<BehaviorContext<OrderState, T>, string> reason) where T : class =>
        Finish(binder
            .ThenAsync(context => UpdateOrderAsync(context, order => order.Cancel(reason(context))))
            .Send(Queue(QueueNames.NotifyCustomerAboutFailure), context => new NotifyCustomerAboutFailure
            {
                OrderId = context.Saga.CorrelationId
            }), Failed);

    private EventActivityBinder<OrderState, T> FailAfterReservation<T>(
        EventActivityBinder<OrderState, T> binder, Func<BehaviorContext<OrderState, T>, string> reason) where T : class =>
        StartRelease(binder
            .ThenAsync(context => UpdateOrderAsync(context, order => order.Cancel(reason(context))))
            .Send(Queue(QueueNames.NotifyCustomerAboutFailure), context => new NotifyCustomerAboutFailure
            {
                OrderId = context.Saga.CorrelationId
            }));

    /// <summary>Sends the first release attempt; its deadline sends the next one (see <see cref="ReleaseAttemptDelay"/>).</summary>
    private EventActivityBinder<OrderState, T> StartRelease<T>(EventActivityBinder<OrderState, T> binder) where T : class =>
        binder
            .Then(context => context.Saga.ReleaseRetryCount = 0)
            .Send(Queue(QueueNames.ReleaseInventory), context => new ReleaseInventory
            {
                OrderId = context.Saga.CorrelationId
            })
            .Then(context => SetDeadline(context.Saga, ReleaseAttemptDelay(1)))
            .TransitionTo(AwaitingInventoryRelease);

    /// <summary>How long attempt <paramref name="attempt"/> (1-based) waits: base × 2^(attempt-1), ± 20 % jitter.</summary>
    private TimeSpan ReleaseAttemptDelay(int attempt)
    {
        var exponential = _options.ReleaseRetryBaseDelay * Math.Pow(2, Math.Max(attempt - 1, 0));
        var jitter = 0.8 + Random.Shared.NextDouble() * 0.4;
        return exponential * jitter;
    }

    private static ILogger Logger(BehaviorContext<OrderState> context) =>
        context.GetPayload<IServiceProvider>().GetRequiredService<ILogger<OrderStateMachine>>();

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
