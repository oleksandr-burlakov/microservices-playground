using Inventory.Worker.Consumers;
using Inventory.Worker.Data;
using Inventory.Worker.Configuration.Options;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shared.Chaos;
using Shared.Contracts.Commands;

namespace Inventory.Worker;

public static class ServiceCollectionExtensions
{
    /// <summary>Everything the worker needs apart from telemetry: options, chaos, database and the MassTransit consumers.</summary>
    public static IServiceCollection AddInventoryWorker(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RabbitMqOptions>()
            .BindConfiguration(RabbitMqOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddChaos(configuration);

        services.AddDbContext<InventoryDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default")
                              ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured."))
                .UseSeeding((context, _) => InventorySeeder.Seed(context))
                .UseAsyncSeeding((context, _, cancellationToken) => InventorySeeder.SeedAsync(context, cancellationToken)));

        services.AddMassTransit(x =>
        {
            x.AddEntityFrameworkOutbox<InventoryDbContext>(o => o.UsePostgres());
            x.AddConfigureEndpointsCallback((context, _, endpoint) =>
            {
                endpoint.UseMessageRetry(r => r.Interval(3, TimeSpan.FromSeconds(5)));
                endpoint.UseEntityFrameworkOutbox<InventoryDbContext>(context, options =>
                {
                    options.MessageDeliveryLimit = 100;
                    options.MessageDeliveryTimeout = TimeSpan.FromSeconds(45);
                });
            });

            x.AddConsumer<ReserveStockConsumer>((context, consumer) => consumer.UseChaos(context))
                .Endpoint(e => e.Name = QueueNames.ReserveInventory);
            x.AddConsumer<ReleaseStockConsumer>((context, consumer) => consumer.UseChaos(context))
                .Endpoint(e => e.Name = QueueNames.ReleaseInventory);

            x.UsingRabbitMq((context, cfg) =>
            {
                var rabbit = context.GetRequiredService<IOptions<RabbitMqOptions>>().Value;
                cfg.Host(rabbit.Host, rabbit.Port, "/", h =>
                {
                    h.Username(rabbit.Username);
                    h.Password(rabbit.Password);
                });

                cfg.ConfigureEndpoints(context);
            });
        });

        return services;
    }
}
