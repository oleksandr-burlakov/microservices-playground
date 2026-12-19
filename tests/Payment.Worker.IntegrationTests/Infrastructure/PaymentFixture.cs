using Payment.Worker.Data;
using Payment.Worker.IntegrationTests.TestDoubles;
using Payment.Worker.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

[assembly: AssemblyFixture(typeof(Payment.Worker.IntegrationTests.Infrastructure.PaymentFixture))]

namespace Payment.Worker.IntegrationTests.Infrastructure;

/// <summary>
/// Real PostgreSQL and RabbitMQ containers, the worker's real registrations (<c>AddPaymentWorker</c>)
/// running in a generic host, and a <see cref="TestBus"/> that plays the other services.
/// </summary>
public sealed class PaymentFixture : IAsyncLifetime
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

    public ScriptedPaymentGateway Gateway => _host!.Services.GetRequiredService<ScriptedPaymentGateway>();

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
            ["Chaos:Enabled"] = "false",
            ["Payment:FailureRate"] = "0",
            ["Payment:DelayMilliseconds"] = "0",
            ["Payment:DeclineAbove"] = "100",
            // Short sweeper timings, so the tests don't wait minutes.
            ["Payment:SweeperMinAge"] = "00:00:02",
            ["Payment:SweeperInterval"] = "00:00:00.500",
            ["Payment:SweeperMaxAttempts"] = "3"
        });
        builder.Logging.AddProvider(Logs);
        builder.Services.AddPaymentWorker(builder.Configuration);
        // Registered after the worker's own gateway, so this one wins.
        builder.Services.AddSingleton<ScriptedPaymentGateway>();
        builder.Services.AddSingleton<IPaymentGateway>(sp => sp.GetRequiredService<ScriptedPaymentGateway>());
        _host = builder.Build();

        // Applies the real migrations, including the MassTransit inbox/outbox tables.
        using (var scope = _host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Database.MigrateAsync();
        }

        // Starting both before the tests means every queue and binding exists, so no event is lost.
        await _host.StartAsync();
        Bus = new TestBus(_rabbit.Hostname, rabbitPort, RabbitUser, RabbitPassword);
        await Bus.StartAsync();
    }

    public async Task<PaymentRecord?> GetPaymentAsync(Guid orderId, CancellationToken cancellationToken)
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.OrderId == orderId, cancellationToken);
    }

    /// <summary>Puts a payment row straight into the database, e.g. one a crashed consumer left in Charging.</summary>
    public async Task InsertPaymentAsync(PaymentRecord payment, CancellationToken cancellationToken)
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        db.Payments.Add(payment);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> PaymentCountAsync(Guid orderId, CancellationToken cancellationToken)
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        return await db.Payments.CountAsync(p => p.OrderId == orderId, cancellationToken);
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
