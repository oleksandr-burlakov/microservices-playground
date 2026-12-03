using Shared.Contracts.SharedModels;

namespace Product.API.Models;

public class Product
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public required Money Price { get; set; }
}
