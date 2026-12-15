using Carter;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Product.API.Data;
using Product.API.Endpoints;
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
        .AddOtlpExporter())
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddOtlpExporter())
    .WithLogging(logging => logging.AddOtlpExporter(),
        options =>
        {
            options.IncludeFormattedMessage = true;
            options.IncludeScopes = true;
        });

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<ProductDbContext>();
builder.Services.AddChaos(builder.Configuration);
builder.Services.AddDbContext<ProductDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")
                      ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured."))
        .UseSeeding((context, _) => ProductSeeder.Seed(context))
        .UseAsyncSeeding((context, _, cancellationToken) => ProductSeeder.SeedAsync(context, cancellationToken)));
builder.Services.AddCarter();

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
