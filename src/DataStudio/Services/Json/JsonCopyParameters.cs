using DataStudio.Components.Json;

namespace DataStudio.Services.Json;

/// <summary>
/// The parameters of <see cref="JsonView" /> that say which database's expressions its copy menu offers, and a store's LINQ label, in one place, for the database kit and the store kit to splat
/// into every viewer they draw.
/// </summary>
/// <remarks>
/// The kits name no database (their fence tests), so the switches' names are spelled here, in the shell that owns them, and checked by the compiler with <see langword="nameof" />. A page cannot
/// forget one half of the pair, and a viewer it gives none offers neither.
/// </remarks>
internal static class JsonCopyParameters
{
    /// <summary>
    /// The viewer's parameters for a page of a module whose database speaks the arrow operators (<paramref name="arrowOperators" />, the Postgres family) or the extract function
    /// (<paramref name="extractFunctions" />, the SQLite family), or neither; <paramref name="linqPathLabel" /> is the whole label of a store's LINQ item, or <see langword="null" /> for none.
    /// </summary>
    public static IReadOnlyDictionary<string, object> Of(bool arrowOperators, bool extractFunctions, string? linqPathLabel)
    {
        Dictionary<string, object> parameters = new(StringComparer.Ordinal)
        {
            [nameof(JsonView.ShowPostgresCopyItems)] = arrowOperators,
            [nameof(JsonView.ShowSqliteCopyItems)] = extractFunctions,
        };

        if (linqPathLabel is { Length: > 0 })
        {
            parameters[nameof(JsonView.LinqPathLabel)] = linqPathLabel;
        }

        return parameters;
    }
}
