namespace DataStudio.Sample.Fisher.Domain.Documents;

/// <summary>
/// A product keyed by a string the application assigns, as a string id Fisher stores as it is.
/// </summary>
/// <remarks>
/// The id column is text, not a Guid. A SKU also contains characters a path segment would have to escape, which
/// is why ids travel in the query string (D9).
/// </remarks>
public sealed class Product
{
    /// <summary>The SKU, assigned by the application rather than by Fisher.</summary>
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;

    public decimal Price { get; set; }

    public bool Discontinued { get; set; }
}
