using System.Collections.Concurrent;
using MassTransit;
using Shared.Contracts.Events;

namespace Inventory.Worker.IntegrationTests.TestDoubles;

/// <summary>
/// A separate MassTransit bus on the same RabbitMQ. It plays the neighbouring services:
/// it sends the commands and publishes the events Inventory consumes, and records the events Inventory publishes.
/// </summary>
public sealed class TestBus : IAsyncDisposable
{
    private readonly ConcurrentQueue<object> _received = new();
    private readonly IBusControl _bus;

    public TestBus(string host, ushort port, string username, string password)
    {
        _bus = Bus.Factory.CreateUsingRabbitMq(cfg =>
        {
            cfg.Host(host, port, "/", h =>
            {
                h.Username(username);
                h.Password(password);
            });

            cfg.ReceiveEndpoint($"test-bus-{Guid.NewGuid():N}", endpoint =>
            {
                endpoint.AutoDelete = true;
                endpoint.Handler<StockReservedEvent>(Record);
                endpoint.Handler<StockReservationFailedEvent>(Record);
                endpoint.Handler<StockReleasedEvent>(Record);
            });
        });
    }

    public Task StartAsync() => _bus.StartAsync();

    public Task PublishAsync<T>(T message) where T : class => _bus.Publish(message);

    public async Task SendAsync<T>(string queue, T command) where T : class
    {
        var endpoint = await _bus.GetSendEndpoint(new Uri($"queue:{queue}"));
        await endpoint.Send(command);
    }

    public int Count<T>(Func<T, bool> predicate) where T : class => _received.OfType<T>().Count(predicate);

    public async Task<T> WaitForAsync<T>(Func<T, bool> predicate, CancellationToken cancellationToken) where T : class
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            while (true)
            {
                var match = _received.OfType<T>().FirstOrDefault(predicate);
                if (match is not null)
                    return match;

                await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"{typeof(T).Name} did not arrive from RabbitMQ in 30 s.");
        }
    }

    private Task Record<T>(ConsumeContext<T> context) where T : class
    {
        _received.Enqueue(context.Message);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _bus.StopAsync();
}
