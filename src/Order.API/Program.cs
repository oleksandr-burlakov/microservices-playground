using Carter;
using FluentValidation;
using MassTransit;
using MassTransit.Logging;
using MassTransit.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Order.API.Communication.Product;
using Order.API.Constants;
using Order.API.Data;
using Order.API.Endpoints;
using Order.API.Models;
using Order.API.Configuration.Options;
using Order.API.Sagas;
using Order.API.Services;
using Order.API.Validators;
using Shared.Chaos;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation(options => 
            options.Filter = httpContext =>
            {
                var path = httpContext.Request.Path;
                return !path.StartsWithSegments("/health");
            })
        .AddHttpClientInstrumentation()
        .AddSource(DiagnosticHeaders.DefaultListenerName)
        .AddOtlpExporter())
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddMeter(InstrumentationOptions.MeterName, TelemetryConstants.ProjectMeterName)
        .AddOtlpExporter())
    .WithLogging(logging => logging.AddOtlpExporter(), options =>
    {
        options.IncludeScopes = true;
        options.IncludeFormattedMessage = true;
    });

builder.Services.AddSingleton<IMetricService, MetricService>();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<OrderDbContext>();

builder.Services.AddOptions<ProductApiOptions>()
    .BindConfiguration(ProductApiOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<RabbitMqOptions>()
    .BindConfiguration(RabbitMqOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<SagaOptions>()
    .BindConfiguration(SagaOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

var ordersConnectionString = builder.Configuration.GetConnectionString("Default")
                             ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");
builder.Services.AddDbContext<OrderDbContext>(options => options.UseNpgsql(ordersConnectionString));

// The saga's deadlines live in its own row (DeadlineAt); this job publishes DeadlineReached when one is due.
// Every replica runs it; FOR UPDATE SKIP LOCKED shares the due rows between them.
builder.Services.AddHostedService<DeadlineSweeper>();

builder.Services.AddChaos(builder.Configuration);

var productClient = builder.Services.AddHttpClient<ProductClient>((sp, client) =>
{
    client.BaseAddress = new Uri(sp.GetRequiredService<IOptions<ProductApiOptions>>().Value.Url);
});
productClient.AddStandardResilienceHandler();
// Added after the resilience handler, so it runs inside it and retries/timeouts react to the chaos.
productClient.AddChaosHandler();

builder.Services.AddCarter();
builder.Services.AddScoped<IValidator<CreateOrderRequest>, CreateOrderRequestValidator>();
builder.Services.AddMassTransit(x =>
{
    x.ConfigureHealthCheckOptions(cfg => cfg.MinimalFailureStatus = HealthStatus.Degraded);
    x.AddEntityFrameworkOutbox<OrderDbContext>(o =>
    {
        o.UsePostgres();
        o.UseBusOutbox();
    });
    x.AddConfigureEndpointsCallback((context, _, endpoint) =>
    {
        endpoint.UseMessageRetry(r => r.Interval(3, TimeSpan.FromSeconds(2)));
        endpoint.UseEntityFrameworkOutbox<OrderDbContext>(context);
    });
    x.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .EntityFrameworkRepository(r =>
        {
            r.ConcurrencyMode = ConcurrencyMode.Optimistic;
            r.ExistingDbContext<OrderDbContext>();
            r.UsePostgres();
        });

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

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseHttpsRedirection();
}

app.MapHealthChecks("/health/live", new() { Predicate = _ => false }).DisableHttpMetrics();
app.MapHealthChecks("/health/ready").DisableHttpMetrics();
app.MapCarter();

app.Run();
public partial class Program;
