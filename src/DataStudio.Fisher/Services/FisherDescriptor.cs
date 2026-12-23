using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.StoreKit;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Events;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The Fisher module's <see cref="StudioDescriptor" />: the store kit's pages and the SQLite pages it brings, its sidebar, its nouns and its authorization resource.
/// </summary>
/// <remarks>
/// <para>
/// One instance per process, immutable. The sources of the module are the Fisher stores the application registered, each file of them a database (<see cref="FisherSourceProvider" />), and the module's own
/// seams answer whose each table of a file is (<see cref="DataStudio.Fisher.Services.Database.FisherObjectClassifier" />). The module's own segment is <c>fisher</c>, which its page assembly is rooted at and no other module may use; the one page it lists of its own is Schema
/// (this file against this host's Fisher options), because the store pages (the overview, documents, streams, projections, tenants and configuration) are the store kit's, compiled at its own root
/// and served at <c>{mount}/fisher/…</c> over the module's own services. What a visitor can
/// open besides are the SQLite pages the module brings - the database browser, Connection, Relationships, Storage and the console - served, as every database module's are (D51), at the segment
/// of the module that brings them: <c>{mount}/sqlite/…</c>.
/// </para>
/// <para>
/// What is the SQLite module's is taken from its descriptor, not copied, so the two cannot drift; what makes this one itself is its key, its marker, its name and its resource.
/// </para>
/// </remarks>
internal static class FisherDescriptor
{
    /// <summary>The Fisher module's descriptor key, and its registration marker's.</summary>
    public const string Key = FisherRoutes.Root;

    /// <summary>The compile-time root every Fisher page's <c>@page</c> starts with, and the first segment of its address.</summary>
    internal const string PageRoot = "/" + FisherRoutes.Root;

    /// <summary>The descriptor every Fisher module service and component reads.</summary>
    public static StudioDescriptor Instance { get; } = Create();

    /// <summary>What <c>AddFisher()</c> claims, so a second database module in the same container is refused.</summary>
    public static StudioRegistrationMarker Marker { get; } = new(Key, "the Fisher module", "AddFisher()");

    /// <summary>
    /// The sidebar: the store kit's "Data" entries (Overview, Stores, Tenants, Documents), the SQLite module's "Database" section with the module's own Schema entry after Storage, the kit's "Events"
    /// section, the SQLite module's Health and Projections, and the kit's Configuration. The SQLite module's own Overview is not drawn: the module's home is the kit's.
    /// </summary>
    private static IReadOnlyList<StudioNavSection> Navigation(IReadOnlyList<StudioNavSection> sqlite, IDatabaseSettings studio) =>
    [
        new(StoreNavigation.DataTitle,
        [
            .. StoreNavigation.DataItems(),

            // Query is the SQLite module's SQL console over the file (the same page its own rail opens), drawn while RunSql is effectively on, as the SQLite module's own rail does (issue #37):
            // a visitor who reaches it by address with the capability off still reads the notice.
            new StudioNavItem("Query", SqliteRoutes.Page("query"), "query", Title: "The SQL console")
            {
                IsShown = _ => StudioNavConditions.RunSqlEnabled(studio),
            },
        ]),
        .. sqlite.Where(static section => section.Title == "Database").Select(static section => section with
        {
            Items =
            [
                .. section.Items,
                new StudioNavItem("Schema", FisherRoutes.SchemaRoute, "schema", Title: "This file against this application's Fisher options: check and preview"),
            ],
        }),
        StoreNavigation.EventsSection(() => DeadLetterVisibility.IsVisible(studio.IsDocumentTypeVisible, out _)),
        new("Operations",
        [
            .. sqlite.Where(static section => section.Title == "Operations").SelectMany(static section => section.Items),
            new StudioNavItem("Projections", StoreRoutes.ProjectionsRoute, "projection", StoreNavigation.ProjectionsBadge),
        ]),
        new("System",
        [
            new StudioNavItem("Configuration", StoreRoutes.Page("config"), "cog"),
        ]),
    ];

    private static StudioDescriptor Create()
    {
        StudioDescriptor sqlite = SqliteDescriptor.Instance;

        return new StudioDescriptor
        {
            Key = Key,
            ProductName = "Fisher",
            PageAssemblies =
            [
                new StudioPageAssembly(typeof(FisherOptions).Assembly, PageRoot),

                // The store kit's pages, compiled at its own root and served at this module's segment, ahead of the SQLite pages (which are served at theirs).
                new StudioPageAssembly(typeof(StoreKitAssembly).Assembly, "/store", ServedAt: FisherRoutes.Root),
                .. sqlite.PageAssemblies,
            ],
            ObjectCategories = sqlite.ObjectCategories,
            PagesSegment = sqlite.PagesSegment,
            HomeComponent = sqlite.HomeComponent,
            Shortcuts = sqlite.Shortcuts,
            ExtraShortcuts = DataStudio.StoreKit.Services.Documents.DocumentListShortcuts.Groups,
            SessionsLink = sqlite.SessionsLink,
            SqlText = sqlite.SqlText,
            IsSystemSchema = sqlite.IsSystemSchema,
            HealthCheckAssemblies = sqlite.HealthCheckAssemblies,
            Navigation = studio => Navigation(sqlite.Navigation(studio), studio),
            Summary = "Documents, event streams, projections and the SQLite databases under them.",
            QueryComponent = sqlite.QueryComponent,
            SourceQueryParameter = sqlite.SourceQueryParameter,
            SourceNoun = FisherText.Instance.SourceNoun,
            SourceLabel = "Store",
            ExposedContent = "the structure and storage of every Fisher database this application registered, and whatever its capabilities read,",
            CreateResource = static (scope, capability) => new FisherStoreResource(scope.StoreKey, scope.DatabaseId, scope.TenantId, capability),
        };
    }
}
