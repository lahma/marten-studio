using DataStudio.Services.Json;

namespace DataStudio.Database.Services.Settings;

/// <summary>
/// What a database or store page gives a JSON viewer so that its copy menu offers the expressions of the page's own database and a store's own LINQ label: the module's
/// <see cref="JsonCopyDialect" />, mapped by the shell onto the viewer's switches (<see cref="JsonCopyParameters" />).
/// </summary>
/// <remarks>
/// A page splats it, <c>&lt;JsonView … @attributes="JsonCopyOffers.Of(Settings)" /&gt;</c>. A page that is not a module's own database or store (the plans and snapshots of the Postgres
/// module, the Marten module's query page) passes the viewer's parameters itself.
/// </remarks>
internal static class JsonCopyOffers
{
    /// <summary>The viewer's parameters for a page of the module <paramref name="settings" /> belongs to.</summary>
    /// <param name="settings">The module's settings, whose dialect says which database's expressions are offered.</param>
    /// <param name="linqPathLabel">The whole label of the LINQ item (<c>Copy Marten LINQ path</c>) of a store module, or <see langword="null" /> for a page with no store.</param>
    public static IReadOnlyDictionary<string, object> Of(IDatabaseCoreSettings settings, string? linqPathLabel = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return JsonCopyParameters.Of(
            settings.JsonCopyDialect == JsonCopyDialect.ArrowOperators,
            settings.JsonCopyDialect == JsonCopyDialect.ExtractFunctions,
            linqPathLabel);
    }
}
