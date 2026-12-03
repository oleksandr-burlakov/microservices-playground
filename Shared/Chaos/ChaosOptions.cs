using System.ComponentModel.DataAnnotations;

namespace Shared.Chaos;

public class ChaosOptions
{
    public const string SectionName = "Chaos";

    public bool Enabled { get; init; }

    [Range(0.0, 1.0)]
    public double DelayRate { get; init; } = 0.2;

    [Range(0.0, 1.0)]
    public double FailureRate { get; init; } = 0.1;

    [Range(0, 60_000)]
    public int MinDelayMs { get; init; } = 1000;

    [Range(0, 60_000)]
    public int MaxDelayMs { get; init; } = 5000;
}
