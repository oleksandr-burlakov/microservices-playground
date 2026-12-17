using Inventory.Worker.Data;
using Inventory.Worker.IntegrationTests.Infrastructure;
using Shared.Contracts.Commands;
using Shared.Contracts.Events;

namespace Inventory.Worker.IntegrationTests.Consumers;

/// <summary>
/// Each test uses its own seeded product, so the tests can run in parallel and still assert exact stock numbers.
/// Seed: Chips 100, Coca-Cola 1000, Flour 0, Sunflower Oil 10.
/// </summary>
public class StockConsumerTests(InventoryFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ReserveInventory NewOrder(Guid productId, int quantity) => new()
    {
        OrderId = Guid.NewGuid(),
        ProductId = productId,
        Quantity = quantity
    };

    [Fact]
    public async Task ReserveInventory_WithEnoughStock_ReservesItAndPublishesStockReserved()
    {
        var order = NewOrder(InventorySeeder.ChipsId, quantity: 3);

        await fixture.Bus.SendAsync(QueueNames.ReserveInventory, order);
        var reserved = await fixture.Bus.WaitForAsync<StockReservedEvent>(e => e.OrderId == order.OrderId, Ct);

        Assert.Equal(order.ProductId, reserved.ProductId);
        Assert.Equal(3, reserved.Quantity);
        Assert.Equal((97, 3), await fixture.GetStockAsync(InventorySeeder.ChipsId, Ct));
        Assert.Equal(ReservationStatus.Reserved, (await fixture.GetReservationAsync(order.OrderId, Ct))!.Status);
    }

    [Fact]
    public async Task ReserveInventory_ForProductWithoutStock_PublishesStockReservationFailed()
    {
        var order = NewOrder(InventorySeeder.FlourId, quantity: 1);

        await fixture.Bus.SendAsync(QueueNames.ReserveInventory, order);
        var failed = await fixture.Bus.WaitForAsync<StockReservationFailedEvent>(e => e.OrderId == order.OrderId, Ct);

        Assert.Equal("Out of stock", failed.Reason);
        Assert.Equal((0, 0), await fixture.GetStockAsync(InventorySeeder.FlourId, Ct));
        Assert.Null(await fixture.GetReservationAsync(order.OrderId, Ct));
    }

    [Fact]
    public async Task ReserveInventory_WithMoreThanAvailable_FailsAndLeavesStockUntouched()
    {
        var order = NewOrder(InventorySeeder.SunflowerOilId, quantity: 11);

        await fixture.Bus.SendAsync(QueueNames.ReserveInventory, order);
        await fixture.Bus.WaitForAsync<StockReservationFailedEvent>(e => e.OrderId == order.OrderId, Ct);

        Assert.Equal((10, 0), await fixture.GetStockAsync(InventorySeeder.SunflowerOilId, Ct));
    }

    [Fact]
    public async Task ReleaseInventory_ReleasesTheReservedStock_AndASecondCommandChangesNothingButIsAnswered()
    {
        var order = NewOrder(InventorySeeder.CocaColaId, quantity: 5);
        await fixture.Bus.SendAsync(QueueNames.ReserveInventory, order);
        await fixture.Bus.WaitForAsync<StockReservedEvent>(e => e.OrderId == order.OrderId, Ct);
        Assert.Equal((995, 5), await fixture.GetStockAsync(InventorySeeder.CocaColaId, Ct));

        var release = new ReleaseInventory { OrderId = order.OrderId };
        await fixture.Bus.SendAsync(QueueNames.ReleaseInventory, release);
        await fixture.Bus.WaitForAsync<StockReleasedEvent>(e => e.OrderId == order.OrderId, Ct);
        Assert.Equal(ReservationStatus.Released, (await fixture.GetReservationAsync(order.OrderId, Ct))!.Status);
        Assert.Equal((1000, 0), await fixture.GetStockAsync(InventorySeeder.CocaColaId, Ct));

        // A new message (new MessageId) for the same order gets past the inbox, so the consumer itself has to be idempotent.
        await fixture.Bus.SendAsync(QueueNames.ReleaseInventory, release);
        await fixture.EventuallyAsync(
            () => Task.FromResult(fixture.Bus.Count<StockReleasedEvent>(e => e.OrderId == order.OrderId) == 2),
            "second release answered", Ct);

        Assert.Equal((1000, 0), await fixture.GetStockAsync(InventorySeeder.CocaColaId, Ct));
        Assert.Equal(1, fixture.Logs.Count($"Stock released for order {order.OrderId}"));
    }

    [Fact]
    public async Task ReleaseInventory_ForUnknownOrder_IsStillAnswered()
    {
        var orderId = Guid.NewGuid();

        await fixture.Bus.SendAsync(QueueNames.ReleaseInventory, new ReleaseInventory { OrderId = orderId });

        await fixture.Bus.WaitForAsync<StockReleasedEvent>(e => e.OrderId == orderId, Ct);
        Assert.Equal(1, fixture.Logs.Count($"Nothing to release for order {orderId}"));
    }
}
