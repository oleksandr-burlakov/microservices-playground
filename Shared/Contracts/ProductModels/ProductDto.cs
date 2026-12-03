using Shared.Contracts.SharedModels;

namespace Shared.Contracts.ProductModels;

public record ProductDto(Guid Id, string Name, Money Price);