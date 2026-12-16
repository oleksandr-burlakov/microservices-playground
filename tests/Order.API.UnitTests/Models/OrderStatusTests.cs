using Order.API.Models;
using Shared.Contracts.SharedModels;
using OrderEntity = Order.API.Models.Order;

namespace Order.API.UnitTests.Models;

public class OrderStatusTests
{
    private static OrderEntity NewOrder(OrderStatus status = OrderStatus.Pending) => new()
    {
        ProductId = Guid.NewGuid(),
        Quantity = 1,
        TotalPrice = new Money(1m, CurrencyCode.EUR),
        Status = status
    };

    [Fact]
    public void NewOrder_IsPending()
    {
        Assert.Equal(OrderStatus.Pending, NewOrder().Status);
    }

    [Fact]
    public void MarkReserved_FromPending_MovesToReserved()
    {
        var order = NewOrder();

        Assert.True(order.MarkReserved());
        Assert.Equal(OrderStatus.Reserved, order.Status);
    }

    [Theory]
    [InlineData(OrderStatus.Reserved)]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.Cancelled)]
    public void MarkReserved_FromAnythingButPending_IsIgnored(OrderStatus status)
    {
        var order = NewOrder(status);

        Assert.False(order.MarkReserved());
        Assert.Equal(status, order.Status);
    }

    [Theory]
    [InlineData(OrderStatus.Pending)]
    [InlineData(OrderStatus.Reserved)]
    public void MarkPaid_FromPendingOrReserved_MovesToPaid(OrderStatus status)
    {
        // Pending is allowed on purpose: the payment event can arrive before the stock event.
        var order = NewOrder(status);

        Assert.True(order.MarkPaid());
        Assert.Equal(OrderStatus.Paid, order.Status);
    }

    [Theory]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.Cancelled)]
    public void MarkPaid_FromTerminalStatus_IsIgnored(OrderStatus status)
    {
        var order = NewOrder(status);

        Assert.False(order.MarkPaid());
        Assert.Equal(status, order.Status);
    }

    [Theory]
    [InlineData(OrderStatus.Pending)]
    [InlineData(OrderStatus.Reserved)]
    public void Cancel_FromPendingOrReserved_CancelsWithReason(OrderStatus status)
    {
        var order = NewOrder(status);

        Assert.True(order.Cancel("Out of stock"));
        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.Equal("Out of stock", order.CancellationReason);
    }

    [Fact]
    public void Cancel_PaidOrder_IsIgnored()
    {
        var order = NewOrder(OrderStatus.Paid);

        Assert.False(order.Cancel("late failure"));
        Assert.Equal(OrderStatus.Paid, order.Status);
        Assert.Null(order.CancellationReason);
    }

    [Fact]
    public void Cancel_AlreadyCancelled_KeepsFirstReason()
    {
        var order = NewOrder();
        order.Cancel("first");

        Assert.False(order.Cancel("second"));
        Assert.Equal("first", order.CancellationReason);
    }

    [Fact]
    public void PaymentBeforeStockEvent_EndsPaid()
    {
        var order = NewOrder();

        order.MarkPaid();
        var reservedApplied = order.MarkReserved();

        Assert.False(reservedApplied);
        Assert.Equal(OrderStatus.Paid, order.Status);
    }
}
