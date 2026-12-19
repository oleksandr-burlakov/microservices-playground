using System.Net.Http.Json;
using MassTransit;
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
/// faults are real ones published by MassTransit. Release attempts are driven by fast-forwarding their deadlines.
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

    /// <summary>Lets the current release attempt's deadline pass and waits for the release to be sent again.</summary>
    private async Task ExpireAndWaitForReleaseAsync(Guid orderId, int sent)
    {
        await fixture.ExpireDeadlineAsync(orderId, Ct);
        await WaitForReleaseCommandsAsync(orderId, sent);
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
    public async Task ChargePaymentFaulted_AsksPaymentToAbandonTheCharge_AndWaitsForTheAnswer()
    {
        var product = fixture.ProductApi.AddProduct();
        var order = await CreateOrderAsync(product.Id);
        await Commands.WaitForAsync<ReserveInventory>(c => c.OrderId == order.Id, Ct);
        Commands.FailWhen<ChargePayment>(c => c.OrderId == order.Id);

        await fixture.Events.PublishAsync(new StockReservedEvent { OrderId = order.Id, ProductId = order.ProductId, Quantity = order.Quantity });

        // A ChargePayment moved back from the error queue could still charge, so the saga doesn't cancel on its own.
        await Commands.WaitForAsync<AbandonCharge>(c => c.OrderId == order.Id, Ct);
        await fixture.WaitForSagaStateAsync(order.Id, "AbandoningCharge", Ct);
        Assert.Equal(OrderStatus.Reserved, (await GetOrderAsync(order.Id)).Status);
        Assert.False(Commands.Has<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id));
        Assert.False(Commands.Has<ReleaseInventory>(c => c.OrderId == order.Id));

        // Payment wrote the tombstone and reports that no money moved.
        await fixture.Events.PublishAsync(new PaymentFailedEvent { OrderId = order.Id, Reason = "Payment abandoned" });

        await Commands.WaitForAsync<ReleaseInventory>(c => c.OrderId == order.Id, Ct);
        await Commands.WaitForAsync<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id, Ct);
        var cancelled = await GetOrderAsync(order.Id);
        Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
        Assert.Equal("Payment: Payment abandoned", cancelled.CancellationReason);
        Assert.Equal("AwaitingInventoryRelease", await fixture.GetSagaStateAsync(order.Id, Ct));
    }

    [Fact]
    public async Task ReleaseFault_AloneSendsNothing_TheAttemptsDeadlineDoes()
    {
        var order = await CreateAwaitingReleaseAsync(releaseFailures: 1);

        await Poll(() => fixture.Logs.Count($"Releasing the stock for order {order.Id} faulted") == 1, "the fault is handled");
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.Equal(1, Commands.Count<ReleaseInventory>(c => c.OrderId == order.Id));

        await ExpireAndWaitForReleaseAsync(order.Id, 2);
        await fixture.Events.PublishAsync(new StockReleasedEvent { OrderId = order.Id });

        await fixture.WaitForSagaStateAsync(order.Id, "Failed", Ct);
    }

    [Fact]
    public async Task ReleaseFaultsOrStaysSilent_IsSentAgainOnEachDeadline_ThenTheSagaEndsAsFailed()
    {
        // The first attempt faults, the second gets no answer at all, the third works.
        var order = await CreateAwaitingReleaseAsync(releaseFailures: 1);
        await WaitForReleaseCommandsAsync(order.Id, 1);

        await ExpireAndWaitForReleaseAsync(order.Id, 2);
        await ExpireAndWaitForReleaseAsync(order.Id, 3);
        await fixture.Events.PublishAsync(new StockReleasedEvent { OrderId = order.Id });

        await fixture.WaitForSagaStateAsync(order.Id, "Failed", Ct);
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.Equal(3, Commands.Count<ReleaseInventory>(c => c.OrderId == order.Id));
    }

    [Fact]
    public async Task ReleaseKeepsFailing_GivesUpAfterFiveRetries_AndAManualReleaseEndsTheSaga()
    {
        var order = await CreateAwaitingReleaseAsync(releaseFailures: int.MaxValue);
        await WaitForReleaseCommandsAsync(order.Id, 1);

        for (var sent = 2; sent <= 6; sent++)
            await ExpireAndWaitForReleaseAsync(order.Id, sent); // the first send + 5 retries
        await fixture.ExpireDeadlineAsync(order.Id, Ct);

        await fixture.WaitForSagaStateAsync(order.Id, "ReleaseFailed", Ct);
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.Equal(6, Commands.Count<ReleaseInventory>(c => c.OrderId == order.Id));
        Assert.Equal(1, fixture.Logs.Count($"Releasing the stock for order {order.Id} failed after 5 retries"));

        // Leftovers while in ReleaseFailed are ignored.
        await DeliverFaultAsync(new ReleaseInventory { OrderId = order.Id });
        await DeliverAsync(new DeadlineReached { OrderId = order.Id, Token = Guid.NewGuid() });
        Assert.Equal("ReleaseFailed", await fixture.GetSagaStateAsync(order.Id, Ct));

        // A person moved the commands back from the error queue and one of them worked.
        await DeliverAsync(new StockReleasedEvent { OrderId = order.Id });
        Assert.Equal("Failed", await fixture.GetSagaStateAsync(order.Id, Ct));
    }

    [Fact]
    public async Task LateFaultsAndDeadlines_InFailed_AreIgnored()
    {
        var order = await CreateAwaitingReleaseAsync(releaseFailures: 0);
        await Commands.WaitForAsync<ReleaseInventory>(c => c.OrderId == order.Id, Ct);
        await DeliverAsync(new StockReleasedEvent { OrderId = order.Id });

        await DeliverFaultAsync(new ReleaseInventory { OrderId = order.Id });
        await DeliverAsync(new DeadlineReached { OrderId = order.Id, Token = Guid.NewGuid() });
        await DeliverFaultAsync(new ChargePayment { OrderId = order.Id, Amount = order.TotalPrice });

        Assert.Equal("Failed", await fixture.GetSagaStateAsync(order.Id, Ct));
        Assert.Equal(1, Commands.Count<ReleaseInventory>(c => c.OrderId == order.Id));
    }
}
