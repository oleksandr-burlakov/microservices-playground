using System.ComponentModel.DataAnnotations;

namespace Payment.Worker.Configuration.Options;

public class PaymentOptions
{
    public const string SectionName = "Payment";

    /// <summary>Payments above this amount are always declined (a deterministic "card declined").</summary>
    [Range(0, double.MaxValue)]
    public decimal DeclineAbove { get; init; } = 100m;

    /// <summary>Probability (0-1) that an otherwise valid payment is declined at random.</summary>
    [Range(0.0, 1.0)]
    public double FailureRate { get; init; } = 0.1;

    /// <summary>Simulated time the payment provider takes to answer.</summary>
    [Range(0, 60_000)]
    public int DelayMilliseconds { get; init; } = 300;
}
