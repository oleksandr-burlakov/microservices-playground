using Inventory.Worker.Data;
using Inventory.Worker.IntegrationTests.Infrastructure;
using Shared.Contracts.Events;
using Shared.Contracts.SharedModels;

namespace Inventory.Worker.IntegrationTests.Consumers;

/// <summary>
/// Each test uses its own seeded product, so the tests can run in parallel and still assert exact stock numbers.
/// Seed: Chips 100, Coca-Cola 1000, Flour 0, Sunflower Oil 10.
/// </summary>
public class StockConsumerTests(InventoryFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static OrderCreatedEvent NewOrder(Guid productId, int quantity) => new()
    {
        OrderId = Guid.NewGuid(),
        ProductId = productId,
        ProductName = "Test product",
        Quantity = quantity,
        TotalPrice = new Money(quantity * 1m, CurrencyCode.EUR),
        CreatedAt = DateTime.UtcNow
    };

    [Fact]
    public async Task OrderCreated_WithEnoughStock_ReservesItAndPublishesStockReserved()
    {
        var order = NewOrder(InventorySeeder.ChipsId, quantity: 3);

        await fixture.Bus.PublishAsync(order);
        var reserved = await fixture.Bus.WaitForAsync<StockReservedEvent>(e => e.OrderId == order.OrderId, Ct);

        Assert.Equal(order.ProductId, reserved.ProductId);
        Assert.Equal(3, reserved.Quantity);
        Assert.Equal(order.TotalPrice, reserved.TotalPrice);
        Assert.Equal((97, 3), await fixture.GetStockAsync(InventorySeeder.ChipsId, Ct));
        Assert.Equal(ReservationStatus.Reserved, (await fixture.GetReservationAsync(order.OrderId, Ct))!.Status);
    }

    [Fact]
    public async Task OrderCreated_ForProductWithoutStock_PublishesStockReservationFailed()
    {
        var order = NewOrder(InventorySeeder.FlourId, quantity: 1);

        await fixture.Bus.PublishAsync(order);
        var failed = await fixture.Bus.WaitForAsync<StockReservationFailedEvent>(e => e.OrderId == order.OrderId, Ct);

        Assert.Equal("Out of stock", failed.Reason);
        Assert.Equal((0, 0), await fixture.GetStockAsync(InventorySeeder.FlourId, Ct));
        Assert.Null(await fixture.GetReservationAsync(order.OrderId, Ct));
    }

    [Fact]
    public async Task OrderCreated_WithMoreThanAvailable_FailsAndLeavesStockUntouched()
    {
        var order = NewOrder(InventorySeeder.SunflowerOilId, quantity: 11);

        await fixture.Bus.PublishAsync(order);
        await fixture.Bus.WaitForAsync<StockReservationFailedEvent>(e => e.OrderId == order.OrderId, Ct);

        Assert.Equal((10, 0), await fixture.GetStockAsync(InventorySeeder.SunflowerOilId, Ct));
    }

    [Fact]
    public async Task PaymentFailed_ReleasesTheReservedStock_AndASecondReleaseChangesNothing()
    {
        var order = NewOrder(InventorySeeder.CocaColaId, quantity: 5);
        await fixture.Bus.PublishAsync(order);
        await fixture.Bus.WaitForAsync<StockReservedEvent>(e => e.OrderId == order.OrderId, Ct);
        Assert.Equal((995, 5), await fixture.GetStockAsync(InventorySeeder.CocaColaId, Ct));

        await fixture.Bus.PublishAsync(new PaymentFailedEvent { OrderId = order.OrderId, Reason = "Card declined" });
        await fixture.EventuallyAsync(
            async () => (await fixture.GetReservationAsync(order.OrderId, Ct))!.Status == ReservationStatus.Released,
            "reservation released", Ct);
        Assert.Equal((1000, 0), await fixture.GetStockAsync(InventorySeeder.CocaColaId, Ct));

        // A new message (new MessageId) for the same order gets past the inbox, so the consumer itself has to be idempotent.
        await fixture.Bus.PublishAsync(new PaymentFailedEvent { OrderId = order.OrderId, Reason = "Card declined" });
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);

        Assert.Equal((1000, 0), await fixture.GetStockAsync(InventorySeeder.CocaColaId, Ct));
        Assert.Equal(1, fixture.Logs.Count($"Stock released for order {order.OrderId}"));
    }

    [Fact]
    public async Task PaymentFailed_ForUnknownOrder_IsIgnored()
    {
        var orderId = Guid.NewGuid();

        await fixture.Bus.PublishAsync(new PaymentFailedEvent { OrderId = orderId, Reason = "Card declined" });
        await fixture.EventuallyAsync(
            () => Task.FromResult(fixture.Logs.Count($"Nothing to release for order {orderId}") == 1),
            "release skipped", Ct);
    }
}
