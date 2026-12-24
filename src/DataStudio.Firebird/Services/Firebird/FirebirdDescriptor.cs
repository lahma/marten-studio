using DataStudio.Database.Components.Pages;
using DataStudio.Database.Components.Pages.Query;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Firebird.Components.Pages;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Services.Settings;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>
/// The Firebird module's <see cref="StudioDescriptor" />: its page assembly, its sidebar, its nouns and its authorization resource.
/// </summary>
/// <remarks>
/// One instance per process, immutable. Its pages are this assembly's and the database kit's, the latter compiled at <c>/database</c> and served at this module's segment
/// (D51).
/// </remarks>
internal static class FirebirdDescriptor
{
    /// <summary>The Firebird module's descriptor key, and its registration marker's.</summary>
    public const string Key = FirebirdRoutes.Root;

    /// <summary>The compile-time root every Firebird page's <c>@page</c> starts with, and the first segment of its address.</summary>
    internal const string PageRoot = "/" + FirebirdRoutes.Root;

    /// <summary>The descriptor every Firebird module service and component reads.</summary>
    public static StudioDescriptor Instance { get; } = Create();

    /// <summary>What <c>AddFirebird()</c> claims, so a second database module in the same container is refused.</summary>
    public static StudioRegistrationMarker Marker { get; } = new(Key, "the Firebird module", "AddFirebird()");

    private static StudioDescriptor Create() => new()
    {
        Key = Key,
        ProductName = "Firebird",
        PageAssemblies =
        [
            // The database kit's pages, served at this module's segment (D51).
            new StudioPageAssembly(typeof(StudioHome).Assembly, "/database", ServedAt: FirebirdRoutes.Root),
            new StudioPageAssembly(typeof(FirebirdOverview).Assembly, PageRoot),
        ],
        ObjectCategories =
        [
            DatabaseObjectCategory.Tables,
            DatabaseObjectCategory.Views,
            DatabaseObjectCategory.Functions,
            DatabaseObjectCategory.Triggers,
            DatabaseObjectCategory.Sequences,
            DatabaseObjectCategory.Types,
            DatabaseObjectCategory.Packages,
            DatabaseObjectCategory.Exceptions,
        ],
        PagesSegment = FirebirdRoutes.Root,
        HomeComponent = typeof(FirebirdOverview),
        Shortcuts = FirebirdShortcuts.Groups,
        SessionsLink = null,
        SqlText = FirebirdSqlText.Instance,
        IsSystemSchema = static _ => false,
        HealthCheckAssemblies = [new StudioHealthCheckAssembly(typeof(FirebirdDescriptor).Assembly)],
        Navigation = Navigation,
        Summary = "The structure of the application's Firebird databases.",
        QueryComponent = typeof(DatabaseSqlQuery),
        SourceQueryParameter = "store",
        SourceNoun = "data source",
        SourceLabel = "Database",
        ExposedContent = "the structure of every Firebird database this application registered, and whatever its capabilities read,",
        CreateResource = static (scope, capability) => new FirebirdResource(scope.StoreKey, scope.DatabaseId, capability),
    };

    /// <summary>
    /// The sidebar: Overview and Query, the database section, then what the server says of itself. Activity is the shell's own, so the page that shows connections and
    /// transactions is Monitoring.
    /// </summary>
    private static IReadOnlyList<StudioNavSection> Navigation(IDatabaseSettings studio) =>
    [
        new("Data",
        [
            new("Overview", FirebirdRoutes.Root, "grid") { Exact = true },

            // Query is the SQL console: with RunSql off (or ReadOnly on) it opens a sentence for the developer who configures the host, so it is not drawn then
            // (issue #37). A visitor who reaches it by address still reads the notice.
            new("Query", FirebirdRoutes.Page("query"), "query", Title: "The SQL console")
            {
                IsShown = _ => StudioNavConditions.RunSqlEnabled(studio),
            },
        ]),
        new("Database",
        [
            new("Tables", FirebirdRoutes.Page("database"), "table", Title: "Tables, views, functions, packages, triggers, sequences, types and exceptions"),
            new("Connection", FirebirdRoutes.Page("database/connection"), "plug", Title: "How the application connects: its connection string's settings and what the server says of the connection"),
            new("Relationships", FirebirdRoutes.Page("relationships"), "graph"),
        ]),
        new("Operations",
        [
            new("Health", FirebirdRoutes.Health, "pulse", StudioNavBadgeKeys.Health),

            // With ViewDatabaseActivity off (or ReadOnly on) the page says only that it is not available, so it is not drawn then (issue #37).
            new("Monitoring", FirebirdRoutes.Monitoring, "feed", Title: "Connections, transactions, running statements and what each table is read")
            {
                IsShown = _ => !studio.ReadOnly && studio.IsConfigured(StudioCapability.ViewDatabaseActivity),
            },
            new("Storage", FirebirdRoutes.Page("storage"), "storage", Title: "The database's size, pages, cache and sweep, and its indexes"),
        ]),
    ];
}
