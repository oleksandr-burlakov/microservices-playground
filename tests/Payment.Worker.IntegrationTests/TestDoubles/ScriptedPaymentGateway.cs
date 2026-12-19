using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Payment.Worker.Configuration.Options;
using Payment.Worker.Models;
using Payment.Worker.Services;
using Shared.Contracts.SharedModels;

namespace Payment.Worker.IntegrationTests.TestDoubles;

/// <summary>
/// The real fake gateway, plus per-order scripts: crash after charging, block mid-call, or answer a status lookup.
/// Orders without a script behave exactly like <see cref="FakePaymentGateway"/>.
/// </summary>
public sealed class ScriptedPaymentGateway(IOptions<PaymentOptions> options) : IPaymentGateway
{
    private readonly FakePaymentGateway _real = new(options, new Random(0));
    private readonly ConcurrentDictionary<Guid, int> _chargeCalls = new();
    private readonly ConcurrentDictionary<Guid, bool> _crashAfterCharging = new();
    private readonly ConcurrentDictionary<Guid, (TaskCompletionSource Entered, TaskCompletionSource Release)> _blocked = new();
    private readonly ConcurrentDictionary<Guid, ChargeStatus?> _statusAnswers = new();

    public int ChargeCalls(Guid orderId) => _chargeCalls.GetValueOrDefault(orderId);

    /// <summary>Every charge for the order goes through at the gateway, and then the caller sees an exception.</summary>
    public void CrashAfterCharging(Guid orderId) => _crashAfterCharging[orderId] = true;

    /// <summary>The next charge for the order waits inside the gateway until <c>Release</c> is completed.</summary>
    public (Task Entered, TaskCompletionSource Release) BlockCharge(Guid orderId)
    {
        var slot = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
                    new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        _blocked[orderId] = slot;
        return (slot.Item1.Task, slot.Item2);
    }

    /// <summary>What a status lookup for the order answers. <c>null</c> means the gateway can't be reached.</summary>
    public void AnswerStatus(Guid orderId, ChargeStatus? status) => _statusAnswers[orderId] = status;

    public async Task<PaymentOutcome> ChargeAsync(Guid idempotencyKey, Money amount, CancellationToken cancellationToken)
    {
        _chargeCalls.AddOrUpdate(idempotencyKey, 1, (_, n) => n + 1);

        if (_blocked.TryRemove(idempotencyKey, out var slot))
        {
            slot.Entered.TrySetResult();
            await slot.Release.Task.WaitAsync(cancellationToken);
        }

        var outcome = await _real.ChargeAsync(idempotencyKey, amount, cancellationToken);

        if (_crashAfterCharging.ContainsKey(idempotencyKey))
            throw new InvalidOperationException("Simulated crash after the gateway charged");

        return outcome;
    }

    public Task<ChargeStatus> GetChargeStatusAsync(Guid idempotencyKey, CancellationToken cancellationToken)
    {
        if (!_statusAnswers.TryGetValue(idempotencyKey, out var answer))
            return _real.GetChargeStatusAsync(idempotencyKey, cancellationToken);

        return answer is { } status
            ? Task.FromResult(status)
            : throw new HttpRequestException("Simulated: the gateway cannot be reached");
    }
}
