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
/// Deadlines: a step stayed silent. The fixture keeps the real durations; each test fast-forwards the saga's
/// current deadline (<see cref="OrderApiFixture.ExpireDeadlineAsync"/>) and the deadline sweeper fires it.
/// </summary>
public class OrderSagaDeadlineTests(OrderApiFixture fixture)
{
    private readonly HttpClient _client = fixture.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private CommandLog Commands => fixture.Events.Commands;

    private async Task<OrderEntity> CreateAwaitingReservationAsync()
    {
        var product = fixture.ProductApi.AddProduct();
        var response = await _client.PostAsJsonAsync("/orders", new CreateOrderRequest(product.Id, 3), Ct);
        response.EnsureSuccessStatusCode();
        var order = (await response.Content.ReadFromJsonAsync<OrderEntity>(Ct))!;
        await Commands.WaitForAsync<ReserveInventory>(c => c.OrderId == order.Id, Ct);
        await fixture.WaitForSagaStateAsync(order.Id, "AwaitingReservation", Ct);
        return order;
    }

    private async Task<OrderEntity> CreateAwaitingChargeAsync()
    {
        var order = await CreateAwaitingReservationAsync();
        await fixture.Events.PublishAsync(Reserved(order));
        await Commands.WaitForAsync<ChargePayment>(c => c.OrderId == order.Id, Ct);
        await fixture.WaitForSagaStateAsync(order.Id, "AwaitingCharge", Ct);
        return order;
    }

    private async Task<OrderEntity> CreateAbandoningChargeAsync()
    {
        var order = await CreateAwaitingChargeAsync();
        await fixture.ExpireDeadlineAsync(order.Id, Ct);
        await Commands.WaitForAsync<AbandonCharge>(c => c.OrderId == order.Id, Ct);
        await fixture.WaitForSagaStateAsync(order.Id, "AbandoningCharge", Ct);
        return order;
    }

    private static StockReservedEvent Reserved(OrderEntity order) =>
        new() { OrderId = order.Id, ProductId = order.ProductId, Quantity = order.Quantity };

    private async Task<OrderEntity> GetOrderAsync(Guid id) =>
        (await _client.GetFromJsonAsync<OrderEntity>($"/orders/{id}", Ct))!;

    private async Task DeliverAsync<T>(T message) where T : class
    {
        var messageId = Guid.NewGuid();
        await fixture.Events.PublishAsync(message, messageId);
        await fixture.WaitUntilConsumedAsync(messageId, Ct);
    }

    private static async Task Poll(Func<Task<bool>> condition, string description)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            while (!await condition())
                await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Not reached in 30 s: {description}");
        }
    }

    [Fact]
    public async Task ReservationDeadline_CancelsTheOrder_AndALateReservationIsReleased()
    {
        var order = await CreateAwaitingReservationAsync();

        await fixture.ExpireDeadlineAsync(order.Id, Ct);

        await Commands.WaitForAsync<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id, Ct);
        await fixture.WaitForSagaStateAsync(order.Id, "Failed", Ct);
        var cancelled = await GetOrderAsync(order.Id);
        Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
        Assert.Equal("Stock: no answer", cancelled.CancellationReason);
        Assert.Equal(1, Commands.Count<ReserveInventory>(c => c.OrderId == order.Id)); // no re-send

        // The worker was only slow: the reservation went through after the saga stopped waiting.
        await fixture.Events.PublishAsync(Reserved(order));

        await Commands.WaitForAsync<ReleaseInventory>(c => c.OrderId == order.Id, Ct);
        await fixture.WaitForSagaStateAsync(order.Id, "AwaitingInventoryRelease", Ct);
        await fixture.Events.PublishAsync(new StockReleasedEvent { OrderId = order.Id });
        await fixture.WaitForSagaStateAsync(order.Id, "Failed", Ct);
    }

    [Fact]
    public async Task ChargeDeadline_AsksPaymentToAbandon_AndADeclineCancelsTheOrder()
    {
        var order = await CreateAbandoningChargeAsync();

        // Nothing is decided until Payment answers.
        Assert.Equal(OrderStatus.Reserved, (await GetOrderAsync(order.Id)).Status);
        Assert.False(Commands.Has<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id));
        Assert.Equal(1, Commands.Count<ChargePayment>(c => c.OrderId == order.Id)); // no re-send

        await fixture.Events.PublishAsync(new PaymentFailedEvent { OrderId = order.Id, Reason = "Payment abandoned" });

        await Commands.WaitForAsync<NotifyCustomerAboutFailure>(c => c.OrderId == order.Id, Ct);
        await Commands.WaitForAsync<ReleaseInventory>(c => c.OrderId == order.Id, Ct);
        await fixture.WaitForSagaStateAsync(order.Id, "AwaitingInventoryRelease", Ct);
        Assert.Equal(OrderStatus.Cancelled, (await GetOrderAsync(order.Id)).Status);
    }

    [Fact]
    public async Task ChargeDeadline_ThenThePaymentTurnsOutCompleted_ConfirmsTheOrder()
    {
        var order = await CreateAbandoningChargeAsync();

        // The charge had already gone through; Payment repeats the success instead of abandoning.
        await fixture.Events.PublishAsync(new PaymentCompletedEvent { OrderId = order.Id, Amount = order.TotalPrice });

        await Commands.WaitForAsync<NotifyCustomerAboutConfirmation>(c => c.OrderId == order.Id, Ct);
        await fixture.WaitForSagaStateAsync(order.Id, "Confirmed", Ct);
        Assert.Equal(OrderStatus.Paid, (await GetOrderAsync(order.Id)).Status);
        Assert.False(Commands.Has<ReleaseInventory>(c => c.OrderId == order.Id));
    }

    [Fact]
    public async Task PaymentNeverAnswersTheAbandon_NeedsAPerson_AndALateAnswerStillCounts()
    {
        var order = await CreateAbandoningChargeAsync();

        await fixture.ExpireDeadlineAsync(order.Id, Ct);

        await fixture.WaitForSagaStateAsync(order.Id, "ChargeUnresolved", Ct);
        Assert.Equal(1, fixture.Logs.Count($"Payment did not answer for order {order.Id} after the charge was abandoned"));
        Assert.Equal(OrderStatus.Reserved, (await GetOrderAsync(order.Id)).Status);

        await fixture.Events.PublishAsync(new PaymentCompletedEvent { OrderId = order.Id, Amount = order.TotalPrice });

        await fixture.WaitForSagaStateAsync(order.Id, "Confirmed", Ct);
        Assert.Equal(OrderStatus.Paid, (await GetOrderAsync(order.Id)).Status);
    }

    [Fact]
    public async Task StaleDeadline_IsIgnored()
    {
        var order = await CreateAwaitingChargeAsync();

        // E.g. one fired just before the saga moved on and set a new deadline.
        await DeliverAsync(new DeadlineReached { OrderId = order.Id, Token = Guid.NewGuid() });

        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.Equal("AwaitingCharge", await fixture.GetSagaStateAsync(order.Id, Ct));
        Assert.False(Commands.Has<AbandonCharge>(c => c.OrderId == order.Id));
    }

    [Fact]
    public async Task ConfirmedSaga_IsDeletedAfterTheRetention_TheOrderStays()
    {
        var order = await CreateAwaitingChargeAsync();
        await fixture.Events.PublishAsync(new PaymentCompletedEvent { OrderId = order.Id, Amount = order.TotalPrice });
        await fixture.WaitForSagaStateAsync(order.Id, "Confirmed", Ct);

        await fixture.ExpireDeadlineAsync(order.Id, Ct);

        await Poll(async () => !await fixture.SagaExistsAsync(order.Id, Ct), "the saga row is deleted");
        Assert.Equal(OrderStatus.Paid, (await GetOrderAsync(order.Id)).Status);
    }

    [Fact]
    public async Task FailedSaga_IsDeletedAfterTheRetention_TheOrderStays()
    {
        var order = await CreateAwaitingReservationAsync();
        await fixture.Events.PublishAsync(new StockReservationFailedEvent { OrderId = order.Id, Reason = "Out of stock" });
        await fixture.WaitForSagaStateAsync(order.Id, "Failed", Ct);

        await fixture.ExpireDeadlineAsync(order.Id, Ct);

        await Poll(async () => !await fixture.SagaExistsAsync(order.Id, Ct), "the saga row is deleted");
        Assert.Equal(OrderStatus.Cancelled, (await GetOrderAsync(order.Id)).Status);
    }

    private async Task<OrderEntity> CreateDeletedConfirmedSagaAsync()
    {
        var order = await CreateAwaitingChargeAsync();
        await fixture.Events.PublishAsync(new PaymentCompletedEvent { OrderId = order.Id, Amount = order.TotalPrice });
        await fixture.WaitForSagaStateAsync(order.Id, "Confirmed", Ct);
        await fixture.ExpireDeadlineAsync(order.Id, Ct);
        await Poll(async () => !await fixture.SagaExistsAsync(order.Id, Ct), "the saga row is deleted");
        return order;
    }

    [Fact]
    public async Task ReplyAfterTheSagaWasDeleted_IsDiscarded()
    {
        var order = await CreateDeletedConfirmedSagaAsync();

        // MassTransit's default for a missing instance: the message is consumed and dropped.
        await DeliverAsync(new StockReleasedEvent { OrderId = order.Id });

        Assert.False(await fixture.SagaExistsAsync(order.Id, Ct));
    }

    [Fact]
    public async Task ChargeSucceededAfterTheSagaWasDeleted_FaultsInsteadOfDisappearing()
    {
        var order = await CreateDeletedConfirmedSagaAsync();

        // Money may have moved: this one is configured to fault, so it lands in the error queue for a person.
        await fixture.Events.PublishAsync(new PaymentCompletedEvent { OrderId = order.Id, Amount = order.TotalPrice });

        await Commands.WaitForAsync<Fault<PaymentCompletedEvent>>(f => f.Message.OrderId == order.Id, Ct);
    }

    [Fact]
    public async Task QuartzTables_AreGoneAfterTheMigrations()
    {
        var tables = await fixture.QueryAsync<int>(
            $"SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_name LIKE 'qrtz%'", Ct);

        Assert.Equal(0, tables.Single());
    }
}
