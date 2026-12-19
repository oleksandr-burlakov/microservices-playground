using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payment.Worker.Configuration.Options;
using Payment.Worker.Data;
using Payment.Worker.Models;
using Shared.Contracts.Events;

namespace Payment.Worker.Services;

public class ChargeSweeper(
    IServiceScopeFactory scopeFactory,
    IOptions<PaymentOptions> options,
    ILogger<ChargeSweeper> logger) : BackgroundService
{
    private readonly PaymentOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.SweeperInterval);
        do
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Sweeping the stuck payments failed");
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

    public async Task SweepAsync(CancellationToken cancellationToken)
    {
        List<Guid> stuck;
        using (var scope = scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
            var olderThan = DateTimeOffset.UtcNow - _options.SweeperMinAge;
            stuck = await db.Payments.AsNoTracking()
                .Where(p => p.Status == PaymentStatus.Charging
                            && p.ChargingSince <= olderThan
                            && p.SweepAttempts < _options.SweeperMaxAttempts)
                .Select(p => p.OrderId)
                .ToListAsync(cancellationToken);
        }

        foreach (var orderId in stuck)
        {
            try
            {
                await ResolveAsync(orderId, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                logger.LogInformation("Payment for order {OrderId} was resolved by someone else meanwhile", orderId);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Resolving the payment for order {OrderId} failed", orderId);
            }
        }
    }

    private async Task ResolveAsync(Guid orderId, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGateway>();
        var publisher = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();

        var payment = await db.Payments.FirstOrDefaultAsync(p => p.OrderId == orderId && p.Status == PaymentStatus.Charging, cancellationToken);
        if (payment is null)
            return;

        ChargeStatus? status = null;
        try
        {
            status = await gateway.GetChargeStatusAsync(orderId, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "The gateway could not tell what happened to order {OrderId}", orderId);
        }

        switch (status)
        {
            case ChargeStatus.Completed:
                payment.Status = PaymentStatus.Completed;
                await publisher.Publish(new PaymentCompletedEvent { OrderId = orderId, Amount = payment.RequireAmount() }, cancellationToken);
                logger.LogInformation("Payment for order {OrderId} was completed at the gateway", orderId);
                break;

            case ChargeStatus.Declined:
                payment.Status = PaymentStatus.Failed;
                payment.Reason = "Card declined";
                await publisher.Publish(new PaymentFailedEvent { OrderId = orderId, Reason = payment.Reason }, cancellationToken);
                logger.LogWarning("Payment for order {OrderId} was declined at the gateway", orderId);
                break;

            case ChargeStatus.NotFound:
                // Tombstone: from now on nothing may charge this order, also not a message moved back from an error queue.
                payment.Status = PaymentStatus.Abandoned;
                payment.Reason = "Payment was never started";
                await publisher.Publish(new PaymentFailedEvent { OrderId = orderId, Reason = payment.Reason }, cancellationToken);
                logger.LogWarning("Payment for order {OrderId} never reached the gateway, abandoned", orderId);
                break;

            default:
                payment.SweepAttempts++;
                if (payment.SweepAttempts >= _options.SweeperMaxAttempts)
                    logger.LogError("Payment for order {OrderId} is still unresolved after {Attempts} looks, a person has to check it",
                        orderId, payment.SweepAttempts);
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
