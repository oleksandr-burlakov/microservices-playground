using System.ComponentModel.DataAnnotations;

namespace Order.API.Configuration.Options;

public class ProductApiOptions
{
    public const string SectionName = "ProductApi";

    [Required, Url]
    public string Url { get; init; } = string.Empty;
}
