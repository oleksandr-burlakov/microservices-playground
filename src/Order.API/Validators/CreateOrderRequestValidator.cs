using FluentValidation;
using Order.API.Models;

namespace Order.API.Validators;

public class CreateOrderRequestValidator : AbstractValidator<CreateOrderRequest>
{
    private const int MinQuantity = 1;
    private const int MaxQuantity = 1000;

    public CreateOrderRequestValidator()
    {
        RuleFor(request => request.Quantity)
            .InclusiveBetween(MinQuantity, MaxQuantity)
            .OverridePropertyName("quantity")
            .WithMessage($"Quantity must be between {MinQuantity} and {MaxQuantity}.");
    }
}
