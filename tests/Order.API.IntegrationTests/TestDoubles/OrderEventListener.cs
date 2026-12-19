using System.Collections.Concurrent;
using MassTransit;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;

namespace Order.API.IntegrationTests.TestDoubles;

/// <summary>
/// A second, independent MassTransit bus connected to the same RabbitMQ.
/// It plays the role of the workers: it records every <see cref="OrderCreatedEvent"/> that really arrives,
/// and every command the saga sends to the workers' queues.
/// </summary>
public sealed class OrderEventListener : IAsyncDisposable
{
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource<OrderCreatedEvent>> _byOrderId = new();
    private readonly ConcurrentBag<OrderCreatedEvent> _all = [];
    private readonly IBusControl _bus;

    public CommandLog Commands { get; } = new();

    public OrderEventListener(string host, ushort port, string username, string password)
    {
        _bus = Bus.Factory.CreateUsingRabbitMq(cfg =>
        {
            cfg.Host(host, port, "/", h =>
            {
                h.Username(username);
                h.Password(password);
            });

            cfg.ReceiveEndpoint($"test-listener-{Guid.NewGuid():N}", endpoint =>
            {
                endpoint.AutoDelete = true;
                endpoint.Handler<OrderCreatedEvent>(context =>
                {
                    _all.Add(context.Message);
                    Slot(context.Message.OrderId).TrySetResult(context.Message);
                    return Task.CompletedTask;
                });
                endpoint.Handler<Fault<PaymentCompletedEvent>>(context => Record(context.Message));
            });

            cfg.ReceiveEndpoint(QueueNames.ReserveInventory, endpoint =>
                endpoint.Handler<ReserveInventory>(context => Record(context.Message)));
            cfg.ReceiveEndpoint(QueueNames.ChargePayment, endpoint =>
                endpoint.Handler<ChargePayment>(context => Record(context.Message)));
            cfg.ReceiveEndpoint(QueueNames.AbandonCharge, endpoint =>
                endpoint.Handler<AbandonCharge>(context => Record(context.Message)));
            cfg.ReceiveEndpoint(QueueNames.NotifyCustomerAboutConfirmation, endpoint =>
                endpoint.Handler<NotifyCustomerAboutConfirmation>(context => Record(context.Message)));
            cfg.ReceiveEndpoint(QueueNames.ReleaseInventory, endpoint =>
                endpoint.Handler<ReleaseInventory>(context => Record(context.Message)));
            cfg.ReceiveEndpoint(QueueNames.NotifyCustomerAboutFailure, endpoint =>
                endpoint.Handler<NotifyCustomerAboutFailure>(context => Record(context.Message)));
        });
    }

    private Task Record(object command)
    {
        Commands.Add(command);
        // The listener's endpoints have no retries, so MassTransit publishes Fault<T> right away.
        if (Commands.ShouldFail(command))
            throw new InvalidOperationException("Simulated worker failure");

        return Task.CompletedTask;
    }

    public Task StartAsync() => _bus.StartAsync();

    /// <summary>Plays another service: publishes an event the Order API consumes.</summary>
    public Task PublishAsync<T>(T message) where T : class => _bus.Publish(message);

    /// <summary>Publishes with a chosen MessageId, so a test can wait until the API has consumed exactly this message.</summary>
    public Task PublishAsync<T>(T message, Guid messageId) where T : class =>
        _bus.Publish(message, context => context.MessageId = messageId);

    /// <summary>Publishes a fault for a command by hand, e.g. a late one that arrives after the saga moved on.</summary>
    public Task PublishFaultAsync<T>(T command, Guid messageId) where T : class =>
        _bus.Publish<Fault<T>>(new
        {
            Message = command,
            FaultId = Guid.NewGuid(),
            FaultedMessageId = Guid.NewGuid(),
            Timestamp = DateTime.UtcNow,
            Exceptions = Array.Empty<ExceptionInfo>(),
            FaultMessageTypes = Array.Empty<string>()
        }, context => context.MessageId = messageId);

    public async Task<OrderCreatedEvent> WaitForAsync(Guid orderId, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            return await Slot(orderId).Task.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"OrderCreatedEvent for order {orderId} did not arrive from RabbitMQ in 30 s.");
        }
    }

    public bool HasReceived(Func<OrderCreatedEvent, bool> predicate) => _all.Any(predicate);

    private TaskCompletionSource<OrderCreatedEvent> Slot(Guid orderId) =>
        _byOrderId.GetOrAdd(orderId, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

    public async ValueTask DisposeAsync() => await _bus.StopAsync();
}
