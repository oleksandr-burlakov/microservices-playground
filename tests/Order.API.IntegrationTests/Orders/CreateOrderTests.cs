using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Order.API.Data;
using Order.API.IntegrationTests.Infrastructure;
using Order.API.Models;
using Shared.Contracts.SharedModels;
using OrderEntity = Order.API.Models.Order;

namespace Order.API.IntegrationTests.Orders;

public class CreateOrderTests(OrderApiFixture fixture)
{
    private readonly HttpClient _client = fixture.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<bool> OrderExistsFor(Guid productId)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
        return await db.Orders.AnyAsync(o => o.ProductId == productId, Ct);
    }

    [Fact]
    public async Task CreateOrder_SavesOrderAndPublishesEventToRabbitMq()
    {
        var product = fixture.ProductApi.AddProduct(price: 2.50m);

        var response = await _client.PostAsJsonAsync("/orders", new CreateOrderRequest(product.Id, 3), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<OrderEntity>(Ct);
        Assert.NotNull(created);
        Assert.Equal($"/orders/{created.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(new Money(7.50m, CurrencyCode.EUR), created.TotalPrice);
        Assert.Equal(OrderStatus.Pending, created.Status);

        // 1. The row is really in PostgreSQL, including the Money complex property.
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
            var saved = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == created.Id, Ct);
            Assert.Equal(product.Id, saved.ProductId);
            Assert.Equal(3, saved.Quantity);
            Assert.Equal(new Money(7.50m, CurrencyCode.EUR), saved.TotalPrice);
        }

        // 2. The event really travelled through the outbox and RabbitMQ to another bus.
        var received = await fixture.Events.WaitForAsync(created.Id, Ct);
        Assert.Equal(product.Id, received.ProductId);
        Assert.Equal(product.Name, received.ProductName);
        Assert.Equal(3, received.Quantity);
        Assert.Equal(new Money(7.50m, CurrencyCode.EUR), received.TotalPrice);
    }

    [Fact]
    public async Task CreateOrder_ProductNotFound_Returns400AndSavesNothing()
    {
        var unknownProductId = Guid.NewGuid(); // the stub answers 404 for ids it doesn't know

        var response = await _client.PostAsJsonAsync("/orders", new CreateOrderRequest(unknownProductId, 1), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await OrderExistsFor(unknownProductId));
    }

    [Fact]
    public async Task CreateOrder_ProductApiDown_Returns503AndSavesNothing()
    {
        var productId = Guid.NewGuid();
        fixture.ProductApi.ReturnsStatus(productId, HttpStatusCode.ServiceUnavailable);

        var response = await _client.PostAsJsonAsync("/orders", new CreateOrderRequest(productId, 1), Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.False(await OrderExistsFor(productId));
    }

    [Fact]
    public async Task CreateOrder_InvalidQuantity_Returns400AndSavesNothingAndPublishesNothing()
    {
        var product = fixture.ProductApi.AddProduct();

        var response = await _client.PostAsJsonAsync("/orders", new CreateOrderRequest(product.Id, 0), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await OrderExistsFor(product.Id));

        // Give a wrongly published event time to show up before asserting that none did.
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.False(fixture.Events.HasReceived(e => e.ProductName == product.Name));
    }
}
