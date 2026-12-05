using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The Fisher module's <see cref="StudioDescriptor" />: the SQLite pages it brings, its sidebar, its nouns and its authorization resource.
/// </summary>
/// <remarks>
/// <para>
/// One instance per process, immutable. The sources of the module are the Fisher stores the application registered, each file of them a database (<see cref="FisherSourceProvider" />), and the module's own
/// seams answer whose each table of a file is (<see cref="DataStudio.Fisher.Services.Database.FisherObjectClassifier" />). The module's own segment is <c>fisher</c>, which its page assembly is rooted at and no other module may use; the one page it lists of its own is Schema
/// (this file against this host's Fisher options), because the store pages (documents, streams, projections) are the store kit's and the module's own services come with them. What a visitor can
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

    /// <summary>The SQLite module's sidebar with the module's own Schema entry, after Storage in the "Database" section.</summary>
    private static IReadOnlyList<StudioNavSection> WithSchema(IReadOnlyList<StudioNavSection> sections) =>
    [
        .. sections.Select(static section => section.Title == "Database"
            ? section with
            {
                Items =
                [
                    .. section.Items,
                    new StudioNavItem("Schema", FisherRoutes.SchemaRoute, "schema", Title: "This file against this application's Fisher options: check, preview and apply"),
                ],
            }
            : section),
    ];

    private static StudioDescriptor Create()
    {
        StudioDescriptor sqlite = SqliteDescriptor.Instance;

        return new StudioDescriptor
        {
            Key = Key,
            ProductName = "Fisher",
            PageAssemblies = [new StudioPageAssembly(typeof(FisherOptions).Assembly, PageRoot), .. sqlite.PageAssemblies],
            ObjectCategories = sqlite.ObjectCategories,
            PagesSegment = sqlite.PagesSegment,
            HomeComponent = sqlite.HomeComponent,
            Shortcuts = sqlite.Shortcuts,
            SessionsLink = sqlite.SessionsLink,
            SqlText = sqlite.SqlText,
            IsSystemSchema = sqlite.IsSystemSchema,
            HealthCheckAssemblies = sqlite.HealthCheckAssemblies,
            Navigation = studio => WithSchema(sqlite.Navigation(studio)),
            Summary = "Documents, event streams, projections and the SQLite databases under them.",
            QueryComponent = sqlite.QueryComponent,
            SourceQueryParameter = sqlite.SourceQueryParameter,
            SourceNoun = sqlite.SourceNoun,
            SourceLabel = sqlite.SourceLabel,
            ExposedContent = "the structure and storage of every Fisher database this application registered, and whatever its capabilities read,",
            CreateResource = static (scope, capability) => new FisherStoreResource(scope.StoreKey, scope.DatabaseId, scope.TenantId, capability),
        };
    }
}
