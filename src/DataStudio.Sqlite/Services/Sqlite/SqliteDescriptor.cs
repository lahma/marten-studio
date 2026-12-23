using DataStudio.Database.Components.Pages;
using DataStudio.Database.Components.Pages.Query;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Components.Pages;
using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>
/// The SQLite module's <see cref="StudioDescriptor" />: its page assembly, its sidebar, its nouns and its authorization resource.
/// </summary>
/// <remarks>
/// <para>
/// One instance per process, immutable. The source parameter is <c>store</c>, as the other database modules' is, so the shared code that reads and writes a scope needs no second
/// spelling; what a visitor reads is the label, "Database".
/// </para>
/// <para>
/// <b>Its pages are this assembly's and the database kit's.</b> The kit's pages (the browser, an object, a row, the console's page, Relationships and the home that renders
/// <see cref="StudioDescriptor.HomeComponent" />) are compiled at the kit's own root, <c>/database</c>, and served at this module's segment, the arrangement of every database module (D51):
/// <c>{mount}/sqlite/database</c>, <c>{mount}/sqlite/relationships</c>, <c>{mount}/sqlite/query</c>, and the module's own home at <c>{mount}/sqlite</c>.
/// </para>
/// </remarks>
internal static class SqliteDescriptor
{
    /// <summary>The SQLite module's descriptor key, and its registration marker's.</summary>
    public const string Key = SqliteRoutes.Root;

    /// <summary>The compile-time root every SQLite page's <c>@page</c> starts with, and the first segment of its address.</summary>
    internal const string PageRoot = "/" + SqliteRoutes.Root;

    /// <summary>The descriptor every SQLite module service and component reads.</summary>
    public static StudioDescriptor Instance { get; } = Create();

    /// <summary>What <c>AddSqlite()</c> claims, so a second database module in the same container is refused.</summary>
    public static StudioRegistrationMarker Marker { get; } = new(Key, "the SQLite module", "AddSqlite()");

    /// <summary>Whether <paramref name="schema" /> is one of SQLite's own: <c>temp</c>, the schema of the connection's temporary objects. <c>main</c> is the database's.</summary>
    /// <param name="schema">The schema's name.</param>
    internal static bool IsSystemSchema(string schema) => string.Equals(schema, "temp", StringComparison.OrdinalIgnoreCase);

    private static StudioDescriptor Create() => new()
    {
        Key = Key,
        ProductName = "SQLite",
        PageAssemblies =
        [
            // The database kit's pages, served at this module's segment (D51).
            new StudioPageAssembly(typeof(StudioHome).Assembly, "/database", ServedAt: SqliteRoutes.Root),
            new StudioPageAssembly(typeof(SqliteOverview).Assembly, PageRoot),
        ],
        // SQLite has tables, views and triggers: no functions (its functions are code in the application), no sequences and no types.
        ObjectCategories = [DatabaseObjectCategory.Tables, DatabaseObjectCategory.Views, DatabaseObjectCategory.Triggers],
        PagesSegment = SqliteRoutes.Root,
        HomeComponent = typeof(SqliteOverview),
        Shortcuts = SqliteShortcuts.Groups,
        SessionsLink = null,
        SqlText = SqliteSqlText.Instance,
        IsSystemSchema = IsSystemSchema,
        HealthCheckAssemblies = [new StudioHealthCheckAssembly(typeof(SqliteDescriptor).Assembly)],
        Navigation = Navigation,
        Summary = "The structure and storage of the application's SQLite databases.",
        QueryComponent = typeof(DatabaseSqlQuery),
        SourceQueryParameter = "store",
        SourceNoun = "data source",
        SourceLabel = "Database",
        ExposedContent = "the structure and storage of every SQLite database this application registered, and whatever its capabilities read,",
        CreateResource = static (scope, capability) => new SqliteResource(scope.StoreKey, scope.DatabaseId, capability),
    };

    /// <summary>The sidebar: Overview, the database section's Tables, Connection, Relationships and Storage, and Health. Activity is the shell's own.</summary>
    private static IReadOnlyList<StudioNavSection> Navigation(IDatabaseSettings studio) =>
    [
        new("Data",
        [
            new("Overview", SqliteRoutes.Root, "grid") { Exact = true },

            // Query is the SQL console: with RunSql off (or ReadOnly on) it opens a sentence for the developer who configures the host, so it is not drawn then
            // (issue #37). A visitor who reaches it by address still reads the notice.
            new("Query", SqliteRoutes.Page("query"), "query", Title: "The SQL console")
            {
                IsShown = _ => StudioNavConditions.RunSqlEnabled(studio),
            },
        ]),
        new("Database",
        [
            new("Tables", SqliteRoutes.Page("database"), "table", Title: "Tables, views and triggers"),
            new("Connection", SqliteRoutes.Page("database/connection"), "plug", Title: "How the application connects: its connection string's settings, where the file is and what the library says of it"),
            new("Relationships", SqliteRoutes.Page("relationships"), "graph"),
            new("Storage", SqliteRoutes.Page("storage"), "storage", Title: "The file's size, its pages, its free space and its largest tables"),
        ]),
        new("Operations",
        [
            new("Health", SqliteRoutes.Health, "pulse", StudioNavBadgeKeys.Health),
        ]),
    ];
}
