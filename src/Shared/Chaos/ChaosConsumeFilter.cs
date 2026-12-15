using MassTransit;

namespace Shared.Chaos;

public class ChaosConsumeFilter<TConsumer>(ChaosMonkey chaos) : IFilter<ConsumerConsumeContext<TConsumer>>
    where TConsumer : class
{
    public async Task Send(ConsumerConsumeContext<TConsumer> context, IPipe<ConsumerConsumeContext<TConsumer>> next)
    {
        var target = $"consumer {typeof(TConsumer).Name}";

        if (await chaos.ApplyAsync(target, context.CancellationToken) == ChaosOutcome.Failure)
            throw new ChaosException(target);

        await next.Send(context);
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("chaos");
}
