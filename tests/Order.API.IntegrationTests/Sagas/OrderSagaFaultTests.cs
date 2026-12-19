using System.Net.Http.Json;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Order.API.Data;
using Order.API.IntegrationTests.Infrastructure;
using Order.API.IntegrationTests.TestDoubles;
using Order.API.Models;
using Order.API.Sagas;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;
using OrderEntity = Order.API.Models.Order;

namespace Order.API.IntegrationTests.Sagas;

/// <summary>
/// Faults: a worker kept throwing on a command. The listener plays the workers and throws on purpose, so the
/// faults are real ones published by MassTransit. The fixture's release retries wait 0.2, 0.4, 0.8, 1.6, 3.2 s (±20 %).
/// </summary>
public class OrderSagaFaultTests(OrderApiFixture fixture)
{
    private readonly HttpClient _client = fixture.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private CommandLog Commands => fixture.Events.Commands;

    private async Task<OrderEntity> CreateOrderAsync(Guid productId)
    {
        var response = await _client.PostAsJsonAsync("/orders", new CreateOrderRequest(productId, 3), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<OrderEntity>(Ct))!;
    }

    private async Task<OrderEntity> CreateAwaitingChargeAsync()
    {
        var order = await CreateOrderAsync(fixture.ProductApi.AddProduct().Id);
        await Commands.WaitForAsync<ReserveInventory>(c => c.OrderId == order.Id, Ct);
        await fixture.Events.PublishAsync(new StockReservedEvent { OrderId = order.Id, ProductId = order.ProductId, Quantity = order.Quantity });
        await Commands.WaitForAsync<ChargePayment>(c => c.OrderId == order.Id, Ct);
        return order;
    }

    /// <summary>Declines the charge, so the saga asks to release the stock, failing the release the given number of times.</summary>
    private async Task<OrderEntity> CreateAwaitingReleaseAsync(int releaseFailures)
    {
        var order = await CreateAwaitingChargeAsync();
        Commands.FailWhen<ReleaseInventory>(c => c.OrderId == order.Id, releaseFailures);
        await fixture.Events.PublishAsync(new PaymentFailedEvent { OrderId = order.Id, Reason = "Card declined" });
        return order;
    }

    private async Task DeliverAsync<T>(T message) where T : class
    {
        var messageId = Guid.NewGuid();
        await fixture.Events.PublishAsync(message, messageId);
        await fixture.WaitUntilConsumedAsync(messageId, Ct);
    }

    private async Task DeliverFaultAsync<T>(T command) where T : class
    {
        var messageId = Guid.NewGuid();
        await fixture.Events.PublishFaultAsync(command, messageId);
        await fixture.WaitUntilConsumedAsync(messageId, Ct);
    }

    private async Task WaitForSagaStateAsync(Guid id, string expected)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            while (await fixture.GetSagaStateAsync(id, timeout.Token) != expected)
                await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Saga {id} did not reach {expected} (it is {await fixture.GetSagaStateAsync(id, Ct)}).");
        }
    }

    private async Task<OrderEntity> GetOrderAsync(Guid id) =>
        (await _client.GetFromJsonAsync<OrderEntity>($"/orders/{id}", Ct))!;

    private Task WaitForReleaseCommandsAsync(Guid orderId, int count) =>
        Poll(() => Commands.Count<ReleaseInventory>(c => c.OrderId == orderId) >= count, $"{count} ReleaseInventory for {orderId}");

    private static async Task Poll(Func<bool> condition, string description)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            while (!condition())
                await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Not reached in 60 s: {description}");
        }
    }

    [Fact]
    public async Task ReserveInventoryFaulted_CancelsTheOrder_WithNothingToRelease()
    {
        // ReserveInventory is sent right after the order is created, so the failure is set up by product.
        var product = fixture.ProductApi.AddProduct();
        Commands.FailWhen<ReserveInventory>(c => c.ProductId == product.Id);

        var order = await CreateOrderAsync(product.Id);

        await Commands.WaitForAsync<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id, Ct);
        var cancelled = await GetOrderAsync(order.Id);
        Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
        Assert.Equal("Stock: reservation failed", cancelled.CancellationReason);
        Assert.Equal("Failed", await fixture.GetSagaStateAsync(order.Id, Ct));
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.False(Commands.Has<ReleaseInventory>(c => c.OrderId == order.Id));
    }

    [Fact]
    public async Task ChargePaymentFaulted_CancelsTheOrder_AndReleasesTheStock()
    {
        var product = fixture.ProductApi.AddProduct();
        var order = await CreateOrderAsync(product.Id);
        await Commands.WaitForAsync<ReserveInventory>(c => c.OrderId == order.Id, Ct);
        Commands.FailWhen<ChargePayment>(c => c.OrderId == order.Id);

        await fixture.Events.PublishAsync(new StockReservedEvent { OrderId = order.Id, ProductId = order.ProductId, Quantity = order.Quantity });

        await Commands.WaitForAsync<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id, Ct);
        await Commands.WaitForAsync<ReleaseInventory>(c => c.OrderId == order.Id, Ct);
        var cancelled = await GetOrderAsync(order.Id);
        Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
        Assert.Equal("Payment: charge failed", cancelled.CancellationReason);
        Assert.Equal("AwaitingInventoryRelease", await fixture.GetSagaStateAsync(order.Id, Ct));
    }

    [Fact]
    public async Task ReleaseFaultsTwice_IsSentAgain_ThenTheSagaEndsAsFailed()
    {
        var order = await CreateAwaitingReleaseAsync(releaseFailures: 2);

        await WaitForReleaseCommandsAsync(order.Id, 3);
        await fixture.Events.PublishAsync(new StockReleasedEvent { OrderId = order.Id });

        await WaitForSagaStateAsync(order.Id, "Failed");
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Equal(3, Commands.Count<ReleaseInventory>(c => c.OrderId == order.Id));
    }

    [Fact]
    public async Task ReleaseKeepsFaulting_GivesUpAfterFiveRetries_AndAManualReleaseEndsTheSaga()
    {
        var order = await CreateAwaitingReleaseAsync(releaseFailures: int.MaxValue);

        await WaitForSagaStateAsync(order.Id, "ReleaseFailed");
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Equal(6, Commands.Count<ReleaseInventory>(c => c.OrderId == order.Id)); // the first send + 5 retries
        Assert.Equal(1, fixture.Logs.Count($"Releasing the stock for order {order.Id} failed after 5 retries"));

        // Leftovers while in ReleaseFailed are ignored.
        await DeliverFaultAsync(new ReleaseInventory { OrderId = order.Id });
        await DeliverAsync(new RetryRelease { OrderId = order.Id });
        Assert.Equal("ReleaseFailed", await fixture.GetSagaStateAsync(order.Id, Ct));

        // A person moved the commands back from the error queue and one of them worked.
        await DeliverAsync(new StockReleasedEvent { OrderId = order.Id });
        Assert.Equal("Failed", await fixture.GetSagaStateAsync(order.Id, Ct));
    }

    [Fact]
    public async Task LateFaultsAndRetries_InFailed_AreIgnored()
    {
        var order = await CreateAwaitingReleaseAsync(releaseFailures: 0);
        await Commands.WaitForAsync<ReleaseInventory>(c => c.OrderId == order.Id, Ct);
        await DeliverAsync(new StockReleasedEvent { OrderId = order.Id });

        await DeliverFaultAsync(new ReleaseInventory { OrderId = order.Id });
        await DeliverAsync(new RetryRelease { OrderId = order.Id });
        await DeliverFaultAsync(new ChargePayment { OrderId = order.Id, Amount = order.TotalPrice });

        Assert.Equal("Failed", await fixture.GetSagaStateAsync(order.Id, Ct));
        Assert.Equal(1, Commands.Count<ReleaseInventory>(c => c.OrderId == order.Id));
    }

    [Fact]
    public async Task ScheduledMessages_AreStoredByQuartz_InTheOrdersDatabase()
    {
        using var scope = fixture.Services.CreateScope();
        var scheduler = scope.ServiceProvider.GetRequiredService<IMessageScheduler>();
        var orderId = Guid.NewGuid();

        // Far in the future, so it is still waiting when we look. Its order has no saga, so it would do nothing anyway.
        var scheduled = await scheduler.SchedulePublish(DateTime.UtcNow.AddHours(1), new RetryRelease { OrderId = orderId }, Ct);
        // Order.API uses the bus outbox: the schedule request leaves only when the DbContext is saved.
        await scope.ServiceProvider.GetRequiredService<OrderDbContext>().SaveChangesAsync(Ct);

        List<TriggerRow> triggers = [];
        await Poll(() =>
        {
            triggers = fixture.QueryAsync<TriggerRow>(
                $"SELECT t.sched_name AS \"SchedulerName\", t.misfire_instr AS \"MisfireInstruction\" FROM qrtz_triggers t WHERE t.trigger_name = {scheduled.TokenId.ToString("N")}",
                Ct).GetAwaiter().GetResult();
            return triggers.Count == 1;
        }, "the scheduled message to be stored as a Quartz trigger");

        Assert.Equal("order-api", triggers[0].SchedulerName);
        // 1 = fire now: a trigger that came due while every replica was down fires as soon as one is back (saga.md).
        Assert.Equal(1, triggers[0].MisfireInstruction);

        await scheduler.CancelScheduledPublish<RetryRelease>(scheduled.TokenId);
        await scope.ServiceProvider.GetRequiredService<OrderDbContext>().SaveChangesAsync(Ct);
    }

    public sealed record TriggerRow(string SchedulerName, int MisfireInstruction);
}
