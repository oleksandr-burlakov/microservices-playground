using Inventory.Worker.Data;
using Inventory.Worker.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

[assembly: AssemblyFixture(typeof(Inventory.Worker.IntegrationTests.Infrastructure.InventoryFixture))]

namespace Inventory.Worker.IntegrationTests.Infrastructure;

/// <summary>
/// Real PostgreSQL and RabbitMQ containers, the worker's real registrations (<c>AddInventoryWorker</c>)
/// running in a generic host, and a <see cref="TestBus"/> that plays the other services.
/// </summary>
public sealed class InventoryFixture : IAsyncLifetime
{
    private const string RabbitUser = "test";
    private const string RabbitPassword = "test";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();

    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder("rabbitmq:4-management")
        .WithUsername(RabbitUser)
        .WithPassword(RabbitPassword)
        .Build();

    private IHost? _host;

    public CapturingLoggerProvider Logs { get; } = new();
    public TestBus Bus { get; private set; } = null!;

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
        builder.Services.AddInventoryWorker(builder.Configuration);
        _host = builder.Build();

        // Applies the real migrations and, through UseAsyncSeeding, the stock seed.
        using (var scope = _host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.MigrateAsync();
        }

        // Starting both before the tests means every queue and binding exists, so no event is lost.
        await _host.StartAsync();
        Bus = new TestBus(_rabbit.Hostname, rabbitPort, RabbitUser, RabbitPassword);
        await Bus.StartAsync();
    }

    public async Task<(int Available, int Reserved)> GetStockAsync(Guid productId, CancellationToken cancellationToken)
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var item = await db.StockItems.AsNoTracking().SingleAsync(s => s.ProductId == productId, cancellationToken);
        return (item.Available, item.Reserved);
    }

    public async Task<StockReservation?> GetReservationAsync(Guid orderId, CancellationToken cancellationToken)
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        return await db.Reservations.AsNoTracking().FirstOrDefaultAsync(r => r.OrderId == orderId, cancellationToken);
    }

    /// <summary>Polls the database until the condition holds (30 s at most).</summary>
    public async Task EventuallyAsync(Func<Task<bool>> condition, string description, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            while (!await condition())
                await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Condition not met in 30 s: {description}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Bus is not null)
            await Bus.DisposeAsync();
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _rabbit.DisposeAsync().AsTask());
    }
}
