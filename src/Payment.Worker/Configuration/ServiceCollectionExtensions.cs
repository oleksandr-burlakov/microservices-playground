using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payment.Worker.Consumers;
using Payment.Worker.Data;
using Payment.Worker.Configuration.Options;
using Payment.Worker.Services;
using Shared.Chaos;
using Shared.Contracts.Commands;

namespace Payment.Worker;

public static class ServiceCollectionExtensions
{
    /// <summary>Everything the worker needs apart from telemetry: options, chaos, database, fake gateway and the MassTransit consumer.</summary>
    public static IServiceCollection AddPaymentWorker(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RabbitMqOptions>()
            .BindConfiguration(RabbitMqOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<PaymentOptions>()
            .BindConfiguration(PaymentOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddChaos(configuration);

        services.AddSingleton(Random.Shared);
        services.AddSingleton<IPaymentGateway, FakePaymentGateway>();

        var connectionString = configuration.GetConnectionString("Default")
                               ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");
        services.AddDbContext<PaymentDbContext>(options => options.UseNpgsql(connectionString));
        // For the short transaction that commits "Charging" before the gateway call, apart from the outbox transaction.
        services.AddDbContextFactory<PaymentDbContext>(options => options.UseNpgsql(connectionString), ServiceLifetime.Scoped);

        services.AddHostedService<ChargeSweeper>();

        services.AddMassTransit(x =>
        {
            x.AddEntityFrameworkOutbox<PaymentDbContext>(o =>
            {
                o.UsePostgres();
                o.IsolationLevel = System.Data.IsolationLevel.ReadCommitted;
                o.UseBusOutbox();
            });
            x.AddConfigureEndpointsCallback((context, _, endpoint) =>
            {
                endpoint.UseMessageRetry(r => r.Interval(3, TimeSpan.FromSeconds(5)));
                endpoint.UseEntityFrameworkOutbox<PaymentDbContext>(context, options =>
                {
                    options.MessageDeliveryLimit = 100;
                    options.MessageDeliveryTimeout = TimeSpan.FromSeconds(45);
                });
            });

            x.AddConsumer<ProcessPaymentConsumer>((context, consumer) => consumer.UseChaos(context))
                .Endpoint(e => e.Name = QueueNames.ChargePayment);
            x.AddConsumer<ExecuteChargeConsumer>((context, consumer) => consumer.UseChaos(context))
                .Endpoint(e => e.Name = Messages.ExecuteCharge.QueueName);
            x.AddConsumer<AbandonChargeConsumer>((context, consumer) => consumer.UseChaos(context))
                .Endpoint(e => e.Name = QueueNames.AbandonCharge);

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
