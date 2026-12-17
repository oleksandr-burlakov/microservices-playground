using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notification.Worker.Consumers;
using Notification.Worker.Data;
using Notification.Worker.Configuration.Options;
using Shared.Chaos;
using Shared.Contracts.Commands;

namespace Notification.Worker;

public static class ServiceCollectionExtensions
{
    /// <summary>Everything the worker needs apart from telemetry: options, chaos, database and the MassTransit consumer.</summary>
    public static IServiceCollection AddNotificationWorker(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RabbitMqOptions>()
            .BindConfiguration(RabbitMqOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddChaos(configuration);

        services.AddDbContext<NotificationDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default")
                              ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.")));

        services.AddMassTransit(x =>
        {
            x.AddEntityFrameworkOutbox<NotificationDbContext>(o => o.UsePostgres());
            x.AddConfigureEndpointsCallback((context, _, endpoint) =>
            {
                endpoint.UseMessageRetry(r => r.Interval(3, TimeSpan.FromSeconds(5)));
                endpoint.UseEntityFrameworkOutbox<NotificationDbContext>(context, options =>
                {
                    options.MessageDeliveryLimit = 100;
                    options.MessageDeliveryTimeout = TimeSpan.FromSeconds(45);
                });
            });

            x.AddConsumer<OrderConfirmedConsumer>((context, consumer) => consumer.UseChaos(context))
                .Endpoint(e => e.Name = QueueNames.NotifyCustomerAboutConfirmation);
            x.AddConsumer<OrderFailedConsumer>((context, consumer) => consumer.UseChaos(context))
                .Endpoint(e => e.Name = QueueNames.NotifyCustomerAboutFailure);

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
