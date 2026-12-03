using Shared.Contracts.Events;
using MassTransit;

namespace Notification.Worker.Consumers;

public class OrderCreatedConsumer(ILogger<OrderCreatedConsumer> logger) : IConsumer<OrderCreatedEvent>
{
    private readonly ILogger<OrderCreatedConsumer> _logger = logger;

    public async Task Consume(ConsumeContext<OrderCreatedEvent> context)
    {
        var message = context.Message;
        
        _logger.LogInformation("Order created: {OrderId}", message.OrderId);
        
        _logger.LogInformation("Product: {ProductName} was ordered x {ProductQuantity} times at {CreatedAt} by {TotalPrice}", message.ProductName, message.Quantity, message.CreatedAt, message.TotalPrice);

        await Task.Delay(500, context.CancellationToken);
        
        _logger.LogInformation(
            "Notification sent for order {OrderId}",
            message.OrderId
        );
    }
}