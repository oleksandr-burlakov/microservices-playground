using System.Net;
using System.Net.Http.Json;
using Order.API.IntegrationTests.Infrastructure;
using Order.API.Models;
using OrderEntity = Order.API.Models.Order;

namespace Order.API.IntegrationTests.Orders;

public class GetOrderTests(OrderApiFixture fixture)
{
    private readonly HttpClient _client = fixture.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetOrder_ReturnsTheCreatedOrder()
    {
        var product = fixture.ProductApi.AddProduct();
        var createResponse = await _client.PostAsJsonAsync("/orders", new CreateOrderRequest(product.Id, 2), Ct);
        var created = await createResponse.Content.ReadFromJsonAsync<OrderEntity>(Ct);
        Assert.NotNull(created);

        var fetched = await _client.GetFromJsonAsync<OrderEntity>($"/orders/{created.Id}", Ct);

        Assert.NotNull(fetched);
        Assert.Equal(created.Id, fetched.Id);
        Assert.Equal(2, fetched.Quantity);
        Assert.Equal(created.TotalPrice, fetched.TotalPrice);
    }

    [Fact]
    public async Task GetOrder_UnknownId_Returns404()
    {
        var response = await _client.GetAsync($"/orders/{Guid.NewGuid()}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
