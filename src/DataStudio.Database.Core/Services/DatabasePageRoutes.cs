using DataStudio.Database.Services.Database;

namespace DataStudio.Database.Services;

/// <summary>
/// The query-string names a link to a database module's browser carries, and the kind tab's token, for what the diagnostics engine says
/// and a UI draws: a finding's link, the remedies that name a page.
/// </summary>
/// <remarks>
/// <b>One spelling.</b> The UI's own link classes (<c>DatabaseLinks</c>) build the visitor's links around these, and the engine builds the
/// host's mount-relative strings from the same constants, so the two cannot drift. The addresses themselves are a module's own: the engine's
/// <c>StudioPageRoutes</c> holds the ones the engine's own pages are served at, and the kit's <c>DatabaseLinks</c> builds the kit's from the
/// descriptor's pages segment.
/// </remarks>
internal static class DatabasePageRoutes
{
    /// <summary>The query-string key the browser's schema travels under.</summary>
    public const string DatabaseSchemaParameter = "schema";

    /// <summary>The query-string key the browser's kind tab travels under.</summary>
    public const string DatabaseKindParameter = "kind";

    /// <summary>The query-string key the browser's name filter travels under.</summary>
    public const string DatabaseFilterParameter = "q";

    /// <summary>The query-string key the scope's database travels under.</summary>
    public const string DatabaseIdParameter = "db";

    /// <summary>The query-string key the scope's tenant travels under.</summary>
    public const string TenantIdParameter = "tenant";

    /// <summary>The kind tab as <c>?kind=</c> spells it.</summary>
    public static string KindToken(DatabaseObjectCategory category) => category switch
    {
        DatabaseObjectCategory.Views => "views",
        DatabaseObjectCategory.Functions => "functions",
        DatabaseObjectCategory.Triggers => "triggers",
        DatabaseObjectCategory.Sequences => "sequences",
        DatabaseObjectCategory.Types => "types",
        DatabaseObjectCategory.Packages => "packages",
        DatabaseObjectCategory.Exceptions => "exceptions",
        _ => "tables",
    };

    /// <summary>Reads <c>?kind=</c>, defaulting to tables.</summary>
    public static DatabaseObjectCategory ParseKind(string? token) => token?.Trim().ToLowerInvariant() switch
    {
        "views" => DatabaseObjectCategory.Views,
        "functions" => DatabaseObjectCategory.Functions,
        "triggers" => DatabaseObjectCategory.Triggers,
        "sequences" => DatabaseObjectCategory.Sequences,
        "types" => DatabaseObjectCategory.Types,
        "packages" => DatabaseObjectCategory.Packages,
        "exceptions" => DatabaseObjectCategory.Exceptions,
        _ => DatabaseObjectCategory.Tables,
    };

    /// <summary>The name as a person reads it: <c>schema.name</c>, unquoted.</summary>
    public static string QualifiedName(string schema, string name) => schema + "." + name;
}
