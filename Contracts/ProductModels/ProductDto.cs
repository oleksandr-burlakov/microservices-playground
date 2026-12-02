using Contracts.SharedModels;

namespace Contracts.ProductModels;

public record ProductDto(Guid Id, string Name, Money Price);