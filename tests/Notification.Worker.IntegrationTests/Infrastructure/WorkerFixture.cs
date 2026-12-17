using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Notification.Worker.Data;
using Notification.Worker.IntegrationTests.TestDoubles;
using Shared.Contracts.Commands;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

[assembly: AssemblyFixture(typeof(Notification.Worker.IntegrationTests.Infrastructure.WorkerFixture))]

namespace Notification.Worker.IntegrationTests.Infrastructure;

/// <summary>
/// Real PostgreSQL and RabbitMQ containers, the worker's real registrations (<c>AddNotificationWorker</c>)
/// running in a generic host, and a separate bus that plays Order.API by sending commands.
/// </summary>
public sealed class WorkerFixture : IAsyncLifetime
{
    private const string RabbitUser = "test";
    private const string RabbitPassword = "test";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();

    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder("rabbitmq:4-management")
        .WithUsername(RabbitUser)
        .WithPassword(RabbitPassword)
        .Build();

    private IHost? _host;
    private IBusControl? _publisher;

    public CapturingLoggerProvider Logs { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _rabbit.StartAsync());
        var rabbitPort = _rabbit.GetMappedPublicPort(5672);

        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = _postgres.GetConnectionString(),
            ["RabbitMq:Host"] = _rabbit.Hostname,
            ["RabbitMq:Port"] = rabbitPort.ToString(),
            ["RabbitMq:Username"] = RabbitUser,
            ["RabbitMq:Password"] = RabbitPassword,
            ["Chaos:Enabled"] = "false"
        });
        builder.Logging.AddProvider(Logs);
        builder.Services.AddNotificationWorker(builder.Configuration);
        _host = builder.Build();

        // Applies the real migrations, including the MassTransit inbox/outbox tables.
        using (var scope = _host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().Database.MigrateAsync();
        }

        // Starting the host creates the queue and its binding, so published events are not lost.
        await _host.StartAsync();

        _publisher = Bus.Factory.CreateUsingRabbitMq(cfg => cfg.Host(_rabbit.Hostname, rabbitPort, "/", h =>
        {
            h.Username(RabbitUser);
            h.Password(RabbitPassword);
        }));
        await _publisher.StartAsync();
    }

    public async Task SendAsync<T>(string queue, T command, Guid messageId) where T : class
    {
        var endpoint = await _publisher!.GetSendEndpoint(new Uri($"queue:{queue}"));
        await endpoint.Send(command, context => context.MessageId = messageId);
    }

    /// <summary>Waits until the worker's inbox has marked the message as consumed.</summary>
    public async Task WaitUntilConsumedAsync(Guid messageId, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            while (true)
            {
                using var scope = _host!.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
                if (await db.Set<InboxState>().AnyAsync(i => i.MessageId == messageId && i.Consumed != null, timeout.Token))
                    return;

                await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Message {messageId} was not consumed by the worker in 30 s.");
        }
    }

    public async Task<int> InboxRowCountAsync(Guid messageId, CancellationToken cancellationToken)
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        return await db.Set<InboxState>().CountAsync(i => i.MessageId == messageId, cancellationToken);
    }

    public async Task<List<NotificationType>> SentNotificationsAsync(Guid orderId, CancellationToken cancellationToken)
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        return await db.SentNotifications
            .Where(n => n.OrderId == orderId)
            .Select(n => n.Type)
            .ToListAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_publisher is not null)
            await _publisher.StopAsync();
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _rabbit.DisposeAsync().AsTask());
    }
}
