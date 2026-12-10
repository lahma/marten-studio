namespace Newtonsoft.Json;

/// <summary>
/// A stand-in for Newtonsoft's attribute, which the studio reads by its full name (it references no Newtonsoft): Marten under System.Text.Json
/// ignores it and writes the member's own name.
/// </summary>
/// <param name="propertyName">The key Newtonsoft would write.</param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class JsonPropertyAttribute(string propertyName) : Attribute
{
    /// <summary>The key Newtonsoft would write.</summary>
    public string PropertyName { get; } = propertyName;
}
