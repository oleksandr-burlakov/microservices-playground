using System.Net.Http.Json;
using MassTransit;
using Order.API.IntegrationTests.Infrastructure;
using Order.API.IntegrationTests.TestDoubles;
using Order.API.Models;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;
using OrderEntity = Order.API.Models.Order;

namespace Order.API.IntegrationTests.Sagas;

/// <summary>
/// Every duplicate is published as a new message (new MessageId), so the inbox lets it through and the
/// state machine itself has to ignore it. An event that is not ignored throws and is never marked consumed.
/// </summary>
public class OrderSagaDuplicateTests(OrderApiFixture fixture)
{
    private readonly HttpClient _client = fixture.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private CommandLog Commands => fixture.Events.Commands;

    private async Task<OrderEntity> CreateOrderAsync()
    {
        var product = fixture.ProductApi.AddProduct();
        var response = await _client.PostAsJsonAsync("/orders", new CreateOrderRequest(product.Id, 3), Ct);
        response.EnsureSuccessStatusCode();
        var order = (await response.Content.ReadFromJsonAsync<OrderEntity>(Ct))!;
        await Commands.WaitForAsync<ReserveInventory>(c => c.OrderId == order.Id, Ct);
        return order;
    }

    private async Task DeliverAsync<T>(T message) where T : class
    {
        var messageId = Guid.NewGuid();
        await fixture.Events.PublishAsync(message, messageId);
        await fixture.WaitUntilConsumedAsync(messageId, Ct);
    }

    private static StockReservedEvent Reserved(OrderEntity order) =>
        new() { OrderId = order.Id, ProductId = order.ProductId, Quantity = order.Quantity };

    private static StockReservationFailedEvent ReserveFailed(OrderEntity order) =>
        new() { OrderId = order.Id, Reason = "Out of stock" };

    private static PaymentCompletedEvent Completed(OrderEntity order) =>
        new() { OrderId = order.Id, Amount = order.TotalPrice };

    private static PaymentFailedEvent Declined(OrderEntity order) =>
        new() { OrderId = order.Id, Reason = "Card declined" };

    private static StockReleasedEvent Released(OrderEntity order) => new() { OrderId = order.Id };

    private async Task<OrderEntity> CreateAwaitingChargeAsync()
    {
        var order = await CreateOrderAsync();
        await DeliverAsync(Reserved(order));
        await Commands.WaitForAsync<ChargePayment>(c => c.OrderId == order.Id, Ct);
        return order;
    }

    private async Task<OrderEntity> CreateAwaitingReleaseAsync()
    {
        var order = await CreateAwaitingChargeAsync();
        await DeliverAsync(Declined(order));
        await Commands.WaitForAsync<ReleaseInventory>(c => c.OrderId == order.Id, Ct);
        await Commands.WaitForAsync<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id, Ct);
        return order;
    }

    private async Task AssertStateAsync(OrderEntity order, string state, OrderStatus status)
    {
        Assert.Equal(state, await fixture.GetSagaStateAsync(order.Id, Ct));
        var current = await _client.GetFromJsonAsync<OrderEntity>($"/orders/{order.Id}", Ct);
        Assert.Equal(status, current!.Status);
    }

    // A wrongly sent command leaves through the outbox after the commit, so give it time to show up.
    private static Task SettleAsync() => Task.Delay(TimeSpan.FromSeconds(2), Ct);

    [Fact]
    public async Task DuplicateOrderCreated_DoesNotReserveAgain()
    {
        var order = await CreateOrderAsync();
        var created = await fixture.Events.WaitForAsync(order.Id, Ct);

        await DeliverAsync(created);

        await SettleAsync();
        Assert.Equal(1, Commands.Count<ReserveInventory>(c => c.OrderId == order.Id));
        await AssertStateAsync(order, "AwaitingReservation", OrderStatus.Pending);
    }

    [Fact]
    public async Task DuplicateStockReserved_InAwaitingCharge_DoesNotChargeAgain()
    {
        var order = await CreateAwaitingChargeAsync();

        await DeliverAsync(Reserved(order));

        await SettleAsync();
        Assert.Equal(1, Commands.Count<ChargePayment>(c => c.OrderId == order.Id));
        await AssertStateAsync(order, "AwaitingCharge", OrderStatus.Reserved);
    }

    [Fact]
    public async Task Duplicates_InAwaitingInventoryRelease_AreIgnored()
    {
        var order = await CreateAwaitingReleaseAsync();

        await DeliverAsync(Reserved(order));
        await DeliverAsync(Declined(order));

        await SettleAsync();
        Assert.Equal(1, Commands.Count<ChargePayment>(c => c.OrderId == order.Id));
        Assert.Equal(1, Commands.Count<ReleaseInventory>(c => c.OrderId == order.Id));
        Assert.Equal(1, Commands.Count<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id));
        await AssertStateAsync(order, "AwaitingInventoryRelease", OrderStatus.Cancelled);
    }

    [Fact]
    public async Task Duplicates_InConfirmed_AreIgnored()
    {
        var order = await CreateAwaitingChargeAsync();
        await DeliverAsync(Completed(order));
        await Commands.WaitForAsync<NotifyCustomerAboutConfirmation>(c => c.OrderId == order.Id, Ct);

        await DeliverAsync(Reserved(order));
        await DeliverAsync(Completed(order));

        await SettleAsync();
        Assert.Equal(1, Commands.Count<ChargePayment>(c => c.OrderId == order.Id));
        Assert.Equal(1, Commands.Count<NotifyCustomerAboutConfirmation>(c => c.OrderId == order.Id));
        await AssertStateAsync(order, "Confirmed", OrderStatus.Paid);
    }

    [Fact]
    public async Task DuplicateReservationFailed_InFailed_IsIgnored()
    {
        var order = await CreateOrderAsync();
        await DeliverAsync(ReserveFailed(order));
        await Commands.WaitForAsync<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id, Ct);

        await DeliverAsync(ReserveFailed(order));

        await SettleAsync();
        Assert.Equal(1, Commands.Count<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id));
        await AssertStateAsync(order, "Failed", OrderStatus.Cancelled);
    }

    // A StockReserved in Failed is not in this list: since slice 5 it means a reservation that went through after
    // the saga stopped waiting for it, and the stock is released (see OrderSagaDeadlineTests).
    [Fact]
    public async Task Duplicates_InFailedAfterADeclinedCharge_AreIgnored()
    {
        var order = await CreateAwaitingReleaseAsync();
        await DeliverAsync(Released(order));

        await DeliverAsync(Declined(order));
        await DeliverAsync(Released(order));

        await SettleAsync();
        Assert.Equal(1, Commands.Count<ChargePayment>(c => c.OrderId == order.Id));
        Assert.Equal(1, Commands.Count<ReleaseInventory>(c => c.OrderId == order.Id));
        Assert.Equal(1, Commands.Count<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id));
        await AssertStateAsync(order, "Failed", OrderStatus.Cancelled);
    }

    [Fact]
    public async Task LateChargeSucceeded_InFailed_IsNotIgnored()
    {
        var order = await CreateAwaitingReleaseAsync();
        await DeliverAsync(Released(order));

        await fixture.Events.PublishAsync(Completed(order));

        // The saga cancels only after Payment said no money moved, so this is a bug: it must end up as a fault, not disappear.
        await Commands.WaitForAsync<Fault<PaymentCompletedEvent>>(f => f.Message.OrderId == order.Id, Ct);
        await AssertStateAsync(order, "Failed", OrderStatus.Cancelled);
    }
}
