using System.ComponentModel.DataAnnotations;

namespace Order.API.Configuration.Options;

public class SagaOptions
{
    public const string SectionName = "Saga";

    /// <summary>How many times a faulted <c>ReleaseInventory</c> is sent again before the saga gives up.</summary>
    [Range(0, 20)]
    public int ReleaseMaxRetries { get; init; } = 5;

    /// <summary>Delay before the first retry; each next retry waits twice as long (1, 2, 4, 8, 16 min by default).</summary>
    public TimeSpan ReleaseRetryBaseDelay { get; init; } = TimeSpan.FromMinutes(1);
}
