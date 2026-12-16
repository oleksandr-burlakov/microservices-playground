using Carter;
using FluentValidation;
using Shared.Contracts.Events;
using MassTransit;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Order.API.Communication.Product;
using Order.API.Data;
using Order.API.Models;
using Order.API.Services;
using Shared.Chaos;
using OrderEntity = Order.API.Models.Order;

namespace Order.API.Endpoints;

public class OrderModule : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/orders").WithTags("Orders");

        group.MapGet("/", GetAll).WithName("GetOrders");
        group.MapGet("/{id:guid}", GetById).WithName("GetOrder");
        group.MapPost("/", Create).WithName("CreateOrder").WithChaos();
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

    private static async Task<Results<Created<OrderEntity>, BadRequest<string>, ValidationProblem, ProblemHttpResult>> Create(
        CreateOrderRequest request,
        IValidator<CreateOrderRequest> validator,
        ProductClient productClient,
        IMetricService metricService,
        ILogger<OrderModule> logger,
        OrderDbContext db,
        IPublishEndpoint publishEndpoint,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        var result = await productClient.GetProduct(request.ProductId, cancellationToken);
        if (result is ProductResult.Unavailable)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Product service is unavailable");
        }

        if (result is not ProductResult.Found(var product))
        {
            logger.LogWarning("Product {ProductId} not found", request.ProductId);
            return TypedResults.BadRequest("Product not found");
        }

        var order = new OrderEntity
        {
            ProductId = request.ProductId,
            Quantity = request.Quantity,
            TotalPrice = product.Price.Multiply(request.Quantity)
        };
        db.Orders.Add(order);

        await publishEndpoint.Publish(new OrderCreatedEvent
        {
            OrderId = order.Id,
            ProductId = order.ProductId,
            Quantity = order.Quantity,
            TotalPrice = order.TotalPrice,
            ProductName = product.Name,
            CreatedAt = DateTime.UtcNow
        }, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        using (logger.BeginScope(new Dictionary<string, object>()
               {
                   ["OrderId"] = order.Id
               }))
        {
            logger.LogInformation("Order {OrderId} created", order.Id);
            metricService.RecordCreatedOrder(product.Name);

            logger.LogInformation("OrderCreatedEvent added to outbox");

            return TypedResults.Created($"/orders/{order.Id}", order);
        }
    }

}
