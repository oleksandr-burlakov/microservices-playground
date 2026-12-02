namespace Order.API.Models;

public record CreateOrderRequest(Guid ProductId, int Quantity);