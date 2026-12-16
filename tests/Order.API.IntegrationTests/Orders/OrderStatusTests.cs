using System.Net.Http.Json;
using Order.API.IntegrationTests.Infrastructure;
using Order.API.Models;
using Shared.Contracts.Events;
using Shared.Contracts.SharedModels;
using OrderEntity = Order.API.Models.Order;

namespace Order.API.IntegrationTests.Orders;

/// <summary>
/// The other services are played by a test bus that publishes their outcome events.
/// The tests then read the status back through the real <c>GET /orders/{id}</c>.
/// </summary>
public class OrderStatusTests(OrderApiFixture fixture)
{
    private readonly HttpClient _client = fixture.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<OrderEntity> CreateOrderAsync()
    {
        var product = fixture.ProductApi.AddProduct();
        var response = await _client.PostAsJsonAsync("/orders", new CreateOrderRequest(product.Id, 1), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<OrderEntity>(Ct))!;
    }

    private async Task<OrderEntity> GetOrderAsync(Guid id) =>
        (await _client.GetFromJsonAsync<OrderEntity>($"/orders/{id}", Ct))!;

    private async Task<OrderEntity> WaitForStatusAsync(Guid id, OrderStatus expected)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            while (true)
            {
                var order = await GetOrderAsync(id);
                if (order.Status == expected)
                    return order;

                await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Order {id} did not reach {expected} in 30 s (it is {(await GetOrderAsync(id)).Status}).");
        }
    }

    private static StockReservedEvent StockReserved(OrderEntity order) => new()
    {
        OrderId = order.Id,
        ProductId = order.ProductId,
        Quantity = order.Quantity,
        TotalPrice = order.TotalPrice
    };

    private static PaymentCompletedEvent PaymentCompleted(OrderEntity order) => new() { OrderId = order.Id, Amount = order.TotalPrice };

    [Fact]
    public async Task NewOrder_IsPending()
    {
        var order = await CreateOrderAsync();

        Assert.Equal(OrderStatus.Pending, (await GetOrderAsync(order.Id)).Status);
    }

    [Fact]
    public async Task StockReserved_MovesTheOrderToReserved()
    {
        var order = await CreateOrderAsync();

        await fixture.Events.PublishAsync(StockReserved(order));

        await WaitForStatusAsync(order.Id, OrderStatus.Reserved);
    }

    [Fact]
    public async Task StockReservedThenPaymentCompleted_MovesTheOrderToPaid()
    {
        var order = await CreateOrderAsync();

        await fixture.Events.PublishAsync(StockReserved(order));
        await WaitForStatusAsync(order.Id, OrderStatus.Reserved);
        await fixture.Events.PublishAsync(PaymentCompleted(order));

        var paid = await WaitForStatusAsync(order.Id, OrderStatus.Paid);
        Assert.Null(paid.CancellationReason);
    }

    [Fact]
    public async Task StockReservationFailed_CancelsTheOrder()
    {
        var order = await CreateOrderAsync();

        await fixture.Events.PublishAsync(new StockReservationFailedEvent { OrderId = order.Id, Reason = "Out of stock" });

        var cancelled = await WaitForStatusAsync(order.Id, OrderStatus.Cancelled);
        Assert.Equal("Stock: Out of stock", cancelled.CancellationReason);
    }

    [Fact]
    public async Task PaymentFailedAfterReservation_CancelsTheOrder()
    {
        var order = await CreateOrderAsync();

        await fixture.Events.PublishAsync(StockReserved(order));
        await WaitForStatusAsync(order.Id, OrderStatus.Reserved);
        await fixture.Events.PublishAsync(new PaymentFailedEvent { OrderId = order.Id, Reason = "Card declined" });

        var cancelled = await WaitForStatusAsync(order.Id, OrderStatus.Cancelled);
        Assert.Equal("Payment: Card declined", cancelled.CancellationReason);
    }

    [Fact]
    public async Task PaymentCompletedBeforeStockReserved_StillEndsPaid()
    {
        var order = await CreateOrderAsync();

        // The payment event overtakes the stock event: the order must not be pulled back to Reserved.
        await fixture.Events.PublishAsync(PaymentCompleted(order));
        await WaitForStatusAsync(order.Id, OrderStatus.Paid);
        await fixture.Events.PublishAsync(StockReserved(order));
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        Assert.Equal(OrderStatus.Paid, (await GetOrderAsync(order.Id)).Status);
    }

    [Fact]
    public async Task LateFailureEvent_DoesNotCancelAPaidOrder()
    {
        var order = await CreateOrderAsync();
        await fixture.Events.PublishAsync(PaymentCompleted(order));
        await WaitForStatusAsync(order.Id, OrderStatus.Paid);

        await fixture.Events.PublishAsync(new PaymentFailedEvent { OrderId = order.Id, Reason = "Card declined" });
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        var current = await GetOrderAsync(order.Id);
        Assert.Equal(OrderStatus.Paid, current.Status);
        Assert.Null(current.CancellationReason);
    }
}
