using System.Net.Http.Json;
using Order.API.IntegrationTests.Infrastructure;
using Order.API.Models;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;
using OrderEntity = Order.API.Models.Order;

namespace Order.API.IntegrationTests.Sagas;

/// <summary>Happy path of the order saga. The tests play the workers by publishing their replies.</summary>
public class OrderSagaTests(OrderApiFixture fixture)
{
    private readonly HttpClient _client = fixture.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<OrderEntity> CreateOrderAsync()
    {
        var product = fixture.ProductApi.AddProduct();
        var response = await _client.PostAsJsonAsync("/orders", new CreateOrderRequest(product.Id, 3), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<OrderEntity>(Ct))!;
    }

    private async Task<OrderStatus> GetStatusAsync(Guid id) =>
        (await _client.GetFromJsonAsync<OrderEntity>($"/orders/{id}", Ct))!.Status;

    private async Task<OrderEntity> CreateOrderAwaitingChargeAsync()
    {
        var order = await CreateOrderAsync();
        await fixture.Events.Commands.WaitForAsync<ReserveInventory>(c => c.OrderId == order.Id, Ct);
        await fixture.Events.PublishAsync(StockReserved(order));
        await fixture.Events.Commands.WaitForAsync<ChargePayment>(c => c.OrderId == order.Id, Ct);
        return order;
    }

    private static StockReservedEvent StockReserved(OrderEntity order) => new()
    {
        OrderId = order.Id,
        ProductId = order.ProductId,
        Quantity = order.Quantity
    };

    // Commands leave through the outbox, only after the commit. So once a command has arrived,
    // the saga state and the order status that belong to it are already in the database.

    [Fact]
    public async Task OrderCreated_SendsReserveInventory_AndWaitsForTheReservation()
    {
        var order = await CreateOrderAsync();

        var command = await fixture.Events.Commands.WaitForAsync<ReserveInventory>(c => c.OrderId == order.Id, Ct);

        Assert.Equal(order.ProductId, command.ProductId);
        Assert.Equal(3, command.Quantity);
        Assert.Equal("AwaitingReservation", await fixture.GetSagaStateAsync(order.Id, Ct));
        Assert.Equal(OrderStatus.Pending, await GetStatusAsync(order.Id));
    }

    [Fact]
    public async Task StockReserved_MarksTheOrderReserved_AndChargesTheSavedPrice()
    {
        var order = await CreateOrderAsync();
        await fixture.Events.Commands.WaitForAsync<ReserveInventory>(c => c.OrderId == order.Id, Ct);

        await fixture.Events.PublishAsync(StockReserved(order));

        var command = await fixture.Events.Commands.WaitForAsync<ChargePayment>(c => c.OrderId == order.Id, Ct);
        Assert.Equal(order.TotalPrice, command.Amount);
        Assert.Equal("AwaitingCharge", await fixture.GetSagaStateAsync(order.Id, Ct));
        Assert.Equal(OrderStatus.Reserved, await GetStatusAsync(order.Id));
    }

    [Fact]
    public async Task PaymentCompleted_MarksTheOrderPaid_AndNotifiesTheCustomer()
    {
        var order = await CreateOrderAwaitingChargeAsync();

        await fixture.Events.PublishAsync(new PaymentCompletedEvent { OrderId = order.Id, Amount = order.TotalPrice });

        var command = await fixture.Events.Commands.WaitForAsync<NotifyCustomerAboutConfirmation>(c => c.OrderId == order.Id, Ct);
        Assert.Equal(order.TotalPrice, command.Amount);
        Assert.Equal("Confirmed", await fixture.GetSagaStateAsync(order.Id, Ct));
        Assert.Equal(OrderStatus.Paid, await GetStatusAsync(order.Id));
    }
}
