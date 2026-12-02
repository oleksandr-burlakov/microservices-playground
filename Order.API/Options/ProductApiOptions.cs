using System.ComponentModel.DataAnnotations;

namespace Order.API.Options;

public class ProductApiOptions
{
    public const string SectionName = "ProductApi";

    [Required, Url]
    public string Url { get; init; } = string.Empty;
}
