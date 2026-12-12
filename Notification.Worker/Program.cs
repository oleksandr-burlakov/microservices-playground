using MassTransit;
using MassTransit.Logging;
using MassTransit.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notification.Worker.Consumers;
using Notification.Worker.Data;
using Notification.Worker.Options;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Shared.Chaos;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resourceBuilder =>
    {
        var otelServiceName = builder.Configuration["OTEL_SERVICE_NAME"] ?? "notification-worker";
        var serviceInstanceName = Environment.MachineName;
        resourceBuilder.AddService(otelServiceName, serviceInstanceId: serviceInstanceName);
    })
    .WithTracing(tracing => tracing
        .AddSource(DiagnosticHeaders.DefaultListenerName)
        .AddOtlpExporter())
    .WithMetrics(metrics => metrics
        .AddMeter(InstrumentationOptions.MeterName)
        .AddOtlpExporter())
    .WithLogging(logging => logging.AddOtlpExporter(),
        options =>
        {
            options.IncludeFormattedMessage  = true;
            options.IncludeScopes = true;
        });

builder.Services.AddOptions<RabbitMqOptions>()
    .BindConfiguration(RabbitMqOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddChaos(builder.Configuration);

builder.Services.AddDbContext<NotificationDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")
                      ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.")));

builder.Services.AddMassTransit(x =>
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

    x.AddConsumer<OrderCreatedConsumer>((context, consumer) => consumer.UseChaos(context));

    
    x.UsingRabbitMq((context, cfg) =>
    {
        var rabbit = context.GetRequiredService<IOptions<RabbitMqOptions>>().Value;
        cfg.Host(rabbit.Host, "/", h =>
        {
            h.Username(rabbit.Username);
            h.Password(rabbit.Password);
        });

        cfg.ConfigureEndpoints(context);
    });
});

var host = builder.Build();
host.Run();
