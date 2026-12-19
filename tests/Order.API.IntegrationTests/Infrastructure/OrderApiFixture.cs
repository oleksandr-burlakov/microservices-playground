using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Order.API.Communication.Product;
using Order.API.Data;
using Order.API.IntegrationTests.TestDoubles;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

[assembly: AssemblyFixture(typeof(Order.API.IntegrationTests.Infrastructure.OrderApiFixture))]

namespace Order.API.IntegrationTests.Infrastructure;

/// <summary>
/// Real PostgreSQL and RabbitMQ containers plus an in-process Order.API for the whole test assembly.
/// Only Product.API is replaced, by <see cref="ProductApi"/>.
/// </summary>
public sealed class OrderApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string RabbitUser = "test";
    private const string RabbitPassword = "test";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18").Build();

    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder("rabbitmq:4-management")
        .WithUsername(RabbitUser)
        .WithPassword(RabbitPassword)
        .Build();

    private OrderEventListener? _events;

    public StubProductApi ProductApi { get; } = new();

    public CapturingLoggerProvider Logs { get; } = new();

    public OrderEventListener Events => _events ?? throw new InvalidOperationException("Fixture is not initialized.");

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _rabbit.StartAsync());

        // Listen before the API starts publishing, so the exchange binding exists when the first event is sent.
        _events = new OrderEventListener(_rabbit.Hostname, _rabbit.GetMappedPublicPort(5672), RabbitUser, RabbitPassword);
        await _events.StartAsync();

        // Applies the real migrations (outbox and Quartz tables included) before the API starts:
        // Quartz starts with the bus and needs its tables right away.
        var options = new DbContextOptionsBuilder<OrderDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options;
        await using (var db = new OrderDbContext(options))
        {
            await db.Database.MigrateAsync();
        }

        _ = Services; // starts the API
    }

    /// <summary>Runs a query against the orders database, e.g. to look at Quartz's tables.</summary>
    public async Task<List<T>> QueryAsync<T>(FormattableString sql, CancellationToken cancellationToken)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
        return await db.Database.SqlQuery<T>(sql).ToListAsync(cancellationToken);
    }

    public async Task<string?> GetSagaStateAsync(Guid orderId, CancellationToken cancellationToken)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
        return await db.OrderSagas.AsNoTracking()
            .Where(s => s.CorrelationId == orderId)
            .Select(s => s.CurrentState)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Waits until the saga has handled <c>OrderCreatedEvent</c>, so it is ready for the workers' replies.</summary>
    public async Task WaitForSagaAsync(Guid orderId, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            while (true)
            {
                using var scope = Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
                if (await db.OrderSagas.AnyAsync(s => s.CorrelationId == orderId, timeout.Token))
                    return;

                await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"No saga was created for order {orderId} in 30 s.");
        }
    }

    /// <summary>Waits until the API's inbox has marked the message as consumed. A message whose handling throws never is.</summary>
    public async Task WaitUntilConsumedAsync(Guid messageId, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            while (true)
            {
                using var scope = Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
                if (await db.Set<InboxState>().AnyAsync(i => i.MessageId == messageId && i.Consumed != null, timeout.Token))
                    return;

                await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Message {messageId} was not consumed by the API in 30 s.");
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString());
        builder.UseSetting("RabbitMq:Host", _rabbit.Hostname);
        builder.UseSetting("RabbitMq:Port", _rabbit.GetMappedPublicPort(5672).ToString());
        builder.UseSetting("RabbitMq:Username", RabbitUser);
        builder.UseSetting("RabbitMq:Password", RabbitPassword);
        builder.UseSetting("ProductApi:Url", "http://product-api.test"); // never called, the stub answers
        builder.UseSetting("Chaos:Enabled", "false");
        // Release retries after 0.2, 0.4, 0.8, 1.6, 3.2 s instead of minutes.
        builder.UseSetting("Saga:ReleaseRetryBaseDelay", "00:00:00.200");
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));

        builder.ConfigureTestServices(services =>
        {
            // The resilience and chaos handlers stay in place, only the real network call is replaced.
            services.AddHttpClient<ProductClient>()
                .ConfigurePrimaryHttpMessageHandler(ProductApi.CreateHandler);

            // Keep the real retry policy, but don't wait seconds between attempts.
            services.Configure<HttpStandardResilienceOptions>("ProductClient-standard",
                options => options.Retry.Delay = TimeSpan.Zero);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (_events is not null)
            await _events.DisposeAsync();
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _rabbit.DisposeAsync().AsTask());
    }
}
