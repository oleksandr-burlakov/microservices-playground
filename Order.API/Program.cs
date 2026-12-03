using MassTransit;
using MassTransit.Logging;
using MassTransit.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Order.API.Communication;
using Order.API.Data;
using Order.API.Endpoints;
using Order.API.Options;
using Shared.Chaos;

var builder = WebApplication.CreateBuilder(args);

const string serviceName = "order-service";

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(serviceName))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddSource(DiagnosticHeaders.DefaultListenerName)
        .AddOtlpExporter())
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddMeter(InstrumentationOptions.MeterName)
        .AddOtlpExporter())
    .WithLogging(logging => logging.AddOtlpExporter());

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

builder.Services.AddOptions<ProductApiOptions>()
    .BindConfiguration(ProductApiOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<RabbitMqOptions>()
    .BindConfiguration(RabbitMqOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddDbContext<OrderDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Default")
                      ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.")));

builder.Services.AddChaos(builder.Configuration);

var productClient = builder.Services.AddHttpClient<ProductClient>((sp, client) =>
    {
        client.BaseAddress = new Uri(sp.GetRequiredService<IOptions<ProductApiOptions>>().Value.Url);
    });
productClient.AddStandardResilienceHandler();
// Added after the resilience handler, so it runs inside it and retries/timeouts react to the chaos.
productClient.AddChaosHandler();

builder.Services.AddMassTransit(x =>
{
    x.UsingRabbitMq((context, cfg) =>
    {
        var rabbit = context.GetRequiredService<IOptions<RabbitMqOptions>>().Value;
        cfg.Host(rabbit.Host, "/", h =>
        {
            h.Username(rabbit.Username);
            h.Password(rabbit.Password);
        });
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
    await db.Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseHttpsRedirection();
}

app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapOrderEndpoints();

app.Run();
