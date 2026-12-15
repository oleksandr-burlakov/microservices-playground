using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Shared.Chaos;

public static class ChaosExtensions
{
    public static IServiceCollection AddChaos(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ChaosOptions>()
            .Bind(configuration.GetSection(ChaosOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => o.DelayRate + o.FailureRate <= 1, "Chaos: DelayRate + FailureRate must not exceed 1.")
            .Validate(o => o.MinDelayMs <= o.MaxDelayMs, "Chaos: MinDelayMs must not exceed MaxDelayMs.")
            .ValidateOnStart();

        services.AddSingleton<ChaosMonkey>();
        services.AddTransient<ChaosHttpHandler>();

        return services;
    }

    /// <summary>Applies chaos before a MassTransit consumer handles a message.</summary>
    public static void UseChaos<TConsumer>(
        this IConsumerConfigurator<TConsumer> consumer,
        IRegistrationContext context)
        where TConsumer : class
    {
        consumer.UseFilter(new ChaosConsumeFilter<TConsumer>(context.GetRequiredService<ChaosMonkey>()));
    }

    /// <summary>Applies chaos to an endpoint or a route group.</summary>
    public static TBuilder WithChaos<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        return builder.AddEndpointFilter<TBuilder, ChaosEndpointFilter>();
    }

    /// <summary>Applies chaos to outgoing calls of a typed or named HttpClient.</summary>
    public static IHttpClientBuilder AddChaosHandler(this IHttpClientBuilder builder)
    {
        return builder.AddHttpMessageHandler<ChaosHttpHandler>();
    }
}
