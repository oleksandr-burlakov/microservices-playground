using Order.API.Models;
using Order.API.Validators;

namespace Order.API.UnitTests.Validators;

public class CreateOrderRequestValidatorTests
{
    private readonly CreateOrderRequestValidator _validator = new();

    [Theory]
    [InlineData(1)]
    [InlineData(500)]
    [InlineData(1000)]
    public void Validate_QuantityInRange_IsValid(int quantity)
    {
        var result = _validator.Validate(new CreateOrderRequest(Guid.NewGuid(), quantity));

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1001)]
    [InlineData(int.MaxValue)]
    public void Validate_QuantityOutOfRange_ReturnsQuantityError(int quantity)
    {
        var result = _validator.Validate(new CreateOrderRequest(Guid.NewGuid(), quantity));

        var error = Assert.Single(result.Errors);
        Assert.Equal("quantity", error.PropertyName);
        Assert.Equal("Quantity must be between 1 and 1000.", error.ErrorMessage);
    }
}
