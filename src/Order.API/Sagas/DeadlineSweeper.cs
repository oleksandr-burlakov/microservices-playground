using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Order.API.Configuration.Options;
using Order.API.Data;

namespace Order.API.Sagas;

/// <summary>
/// Fires the saga's deadlines. Each tick takes the due rows (locked with SKIP LOCKED, so the replicas share them),
/// clears their <c>DeadlineAt</c> and publishes <see cref="DeadlineReached"/> through the bus outbox, all in one transaction.
/// Replaces Quartz: the deadline is a column, and a stale one is caught by the token check in the saga. See saga.md.
/// </summary>
public class DeadlineSweeper(
    IServiceScopeFactory scopeFactory,
    IOptions<SagaOptions> options,
    ILogger<DeadlineSweeper> logger) : BackgroundService
{
    private readonly SagaOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.DeadlineSweepInterval);
        do
        {
            try
            {
                // A full batch means more may be due: keep going without waiting for the next tick.
                while (await SweepAsync(stoppingToken) == _options.DeadlineSweepBatchSize)
                {
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Firing the saga deadlines failed");
            }
        } while (await WaitForNextTickAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitForNextTickAsync(PeriodicTimer timer, CancellationToken cancellationToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Fires one batch of due deadlines and returns how many it fired.</summary>
    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
        var publisher = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var due = await db.Database.SqlQuery<DueDeadline>(
                $"""
                 SELECT "CorrelationId", "DeadlineToken"
                 FROM "OrderSagas"
                 WHERE "DeadlineAt" <= now() AND "DeadlineToken" IS NOT NULL
                 ORDER BY "DeadlineAt"
                 LIMIT {_options.DeadlineSweepBatchSize}
                 FOR UPDATE SKIP LOCKED
                 """)
            .ToListAsync(cancellationToken);

        if (due.Count == 0)
            return 0;

        var ids = due.Select(d => d.CorrelationId).ToArray();
        // The saga may be handling another message for one of these rows right now: its xmin check makes it retry.
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "OrderSagas" SET "DeadlineAt" = NULL WHERE "CorrelationId" = ANY({ids})""", cancellationToken);

        foreach (var deadline in due)
            await publisher.Publish(new DeadlineReached { OrderId = deadline.CorrelationId, Token = deadline.DeadlineToken }, cancellationToken);

        // The bus outbox writes the messages to the outbox tables here, in the same transaction.
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Fired {Count} saga deadlines", due.Count);
        return due.Count;
    }

    private sealed class DueDeadline
    {
        public Guid CorrelationId { get; set; }
        public Guid DeadlineToken { get; set; }
    }
}
