using Shared.Contracts.Events;
using MassTransit;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Order.API.Communication;
using Order.API.Data;
using Order.API.Models;
using Shared.Chaos;
using OrderEntity = Order.API.Models.Order;

namespace Order.API.Endpoints;

public static class OrderEndpoints
{
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/orders").WithTags("Orders");

        group.MapGet("/", GetAll).WithName("GetOrders");
        group.MapGet("/{id:guid}", GetById).WithName("GetOrder");
        group.MapPost("/", Create).WithName("CreateOrder").WithChaos();

        return app;
    }

    private static async Task<Results<Ok<List<OrderEntity>>, ProblemHttpResult>> GetAll(
        OrderDbContext db,
        CancellationToken cancellationToken)
    {
        var orders = await db.Orders.AsNoTracking().ToListAsync(cancellationToken);

        return TypedResults.Ok(orders);
    }

    private static async Task<Results<Ok<OrderEntity>, NotFound>> GetById(
        Guid id,
        OrderDbContext db,
        CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

        return order is null ? TypedResults.NotFound() : TypedResults.Ok(order);
    }

    private static async Task<Results<Created<OrderEntity>, BadRequest<string>>> Create(
        CreateOrderRequest request,
        ProductClient productClient,
        OrderDbContext db,
        IPublishEndpoint publishEndpoint,
        CancellationToken cancellationToken)
    {
        var product = await productClient.GetProduct(request.ProductId, cancellationToken);
        if (product is null)
            return TypedResults.BadRequest("Product not found");

        var order = new OrderEntity
        {
            ProductId = request.ProductId,
            Quantity = request.Quantity,
            TotalPrice = product.Price.Multiply(request.Quantity)
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync(cancellationToken);

        // Saving the order and publishing the event are not atomic (documented limitation, no Outbox).
        await publishEndpoint.Publish(new OrderCreatedEvent
        {
            OrderId = order.Id,
            Quantity = order.Quantity,
            TotalPrice = order.TotalPrice,
            ProductName = product.Name,
            CreatedAt = DateTime.UtcNow
        }, cancellationToken);

        return TypedResults.Created($"/orders/{order.Id}", order);
    }
}
