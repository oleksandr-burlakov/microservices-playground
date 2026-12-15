using Notification.Worker;
using MassTransit.Logging;
using MassTransit.Monitoring;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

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

builder.Services.AddNotificationWorker(builder.Configuration);

var host = builder.Build();
host.Run();
