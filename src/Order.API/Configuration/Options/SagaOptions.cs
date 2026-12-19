using System.ComponentModel.DataAnnotations;

namespace Order.API.Configuration.Options;

public class SagaOptions
{
    public const string SectionName = "Saga";

    /// <summary>How long the saga waits for the stock reservation before it cancels the order.</summary>
    [Range(typeof(TimeSpan), "00:00:00.001", "1.00:00:00")]
    public TimeSpan ReservationDeadline { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>How long the saga waits for the charge before it asks Payment to abandon it.</summary>
    [Range(typeof(TimeSpan), "00:00:00.001", "1.00:00:00")]
    public TimeSpan ChargeDeadline { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long the saga waits for Payment's answer to <c>AbandonCharge</c> before a person has to look.
    /// Longer than all of the charge sweeper's tries (3 min + 10 × 5 min).
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00.001", "7.00:00:00")]
    public TimeSpan AbandonChargeDeadline { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>How long a saga in <c>Confirmed</c> or <c>Failed</c> is kept before its row is deleted.</summary>
    [Range(typeof(TimeSpan), "00:00:00.001", "365.00:00:00")]
    public TimeSpan FinishedSagaRetention { get; init; } = TimeSpan.FromDays(7);

    /// <summary>How many times <c>ReleaseInventory</c> is sent again (after a fault or silence) before the saga gives up.</summary>
    [Range(0, 20)]
    public int ReleaseMaxRetries { get; init; } = 5;

    /// <summary>The first release attempt waits this long; each next one twice as long (1, 2, 4, 8, 16 min by default).</summary>
    [Range(typeof(TimeSpan), "00:00:00.001", "1.00:00:00")]
    public TimeSpan ReleaseRetryBaseDelay { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>How often the deadline sweeper looks for due deadlines. A deadline fires up to this much late.</summary>
    [Range(typeof(TimeSpan), "00:00:00.010", "00:10:00")]
    public TimeSpan DeadlineSweepInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The most deadlines one sweep fires; the rest wait for the next tick.</summary>
    [Range(1, 10_000)]
    public int DeadlineSweepBatchSize { get; init; } = 100;
}
