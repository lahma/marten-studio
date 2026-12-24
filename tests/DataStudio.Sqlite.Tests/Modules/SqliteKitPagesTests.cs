using DataStudio.Database.Services;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Find;
using DataStudio.Database.Services.Sources;
using DataStudio.Database.Services.Relationships;
using DataStudio.Database.Services.Settings;
using DataStudio.Marten.Tests.Conventions;
using DataStudio.Services;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>
/// The database browser joins the module (P204D): its three seams are registered with the lifetimes the Postgres module gives its own, the kit's pages are served at the module's segment
/// and nowhere under the kit's own root, every entry of the rail and every route the kit builds is a page, and the shortcut sheet lists the keys the kit's grid answers to.
/// </summary>
public class SqliteKitPagesTests
{
    [Fact]
    public void The_catalog_source_and_the_engine_are_singletons_and_the_row_source_is_scoped()
    {
        using ServiceProvider host = SqliteHost.Build();

        host.GetRequiredService<IDatabaseEngine>().Should().BeSameAs(SqliteEngine.Instance);
        host.GetRequiredService<IDatabaseCatalogSource>().Should().BeOfType<SqliteCatalogSource>().And.BeSameAs(host.GetRequiredService<IDatabaseCatalogSource>());

        using IServiceScope first = host.CreateScope();
        using IServiceScope second = host.CreateScope();
        IDatabaseRowSource row = first.ServiceProvider.GetRequiredService<IDatabaseRowSource>();
        row.Should().BeOfType<SqliteRowSource>().And.BeSameAs(first.ServiceProvider.GetRequiredService<IDatabaseRowSource>());
        row.Should().NotBeSameAs(second.ServiceProvider.GetRequiredService<IDatabaseRowSource>());
    }

    [Fact]
    public void Everything_the_kits_browser_reads_through_resolves_and_the_graph_rules_are_the_kits_default()
    {
        using ServiceProvider host = SqliteHost.Build();
        using IServiceScope scope = host.CreateScope();
        IServiceProvider services = scope.ServiceProvider;

        services.GetRequiredService<DatabaseCatalog>().Should().NotBeNull();
        services.GetRequiredService<DatabaseAccess>().Should().NotBeNull();
        services.GetRequiredService<IDatabaseObjectService>().Should().NotBeNull();
        services.GetRequiredService<ITableRowService>().Should().NotBeNull();
        services.GetRequiredService<IRelationshipDataService>().Should().NotBeNull();
        services.GetRequiredService<FindService>().IsAvailable.Should().BeTrue("the relation kind answers, so the header draws a Find box");
        services.GetServices<IFindContributor>().Should().ContainSingle().Which.Should().BeOfType<RelationFindContributor>();
        services.GetRequiredService<IRelationshipGraphRules>().Should().BeSameAs(RelationshipGraphRules.None);
        services.GetRequiredService<IDatabaseDeclarationsSource>().Should().BeOfType<NoStoreDeclarationsSource>();
    }

    [Fact]
    public void A_sqlite_database_declares_nothing_so_every_object_is_the_applications_own_whatever_its_name()
    {
        NoStoreObjectClassifier classifier = NoStoreObjectClassifier.Instance;

        foreach (string name in new[] { "orders", "mt_doc_user", "mt_events", "qrtz_triggers" })
        {
            DatabaseObjectOwnership owned = classifier.ClassifyRelation("main", name)!;
            owned.Owner.Should().Be(DatabaseObjectOwner.Other, "a SQLite database has no store: a name like a store library's is only a name");
            owned.IsStore.Should().BeFalse();
            classifier.IsHiddenTable("main", name).Should().BeFalse();
        }

        classifier.MayHideDocumentTypes.Should().BeFalse();
        classifier.HiddenTablesAndRoutines().Should().BeEmpty();
        classifier.MentionsHiddenTable("select * from orders").Should().BeFalse();
    }

    private static WebApplication CreateApp()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddDataStudio().AddSqlite();
        return builder.Build();
    }

    private static string[] Patterns(WebApplication app) =>
    [
        .. ((IEndpointRouteBuilder) app).DataSources
            .SelectMany(static source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(static x => x.RoutePattern.RawText ?? string.Empty),
    ];

    [Fact]
    public void Every_page_of_the_kit_is_served_below_the_modules_segment_and_none_below_database()
    {
        using WebApplication app = CreateApp();
        app.MapDataStudio("/studio").AllowAnonymous();

        string[] patterns = Patterns(app);

        patterns.Should().Contain(
        [
            "/studio/sqlite",
            "/studio/sqlite/database",
            "/studio/sqlite/database/object",
            "/studio/sqlite/database/row",
            "/studio/sqlite/database/connection",
            "/studio/sqlite/relationships",
            "/studio/sqlite/health",
            "/studio/sqlite/query",
            "/studio/sqlite/storage",
        ]);

        patterns.Should().NotContain(static x => x == "/studio/database" || x.StartsWith("/studio/database/", StringComparison.Ordinal),
            "the kit's compile-time root is not an address: the module's segment is");
        patterns.Should().NotContain(static x => x == "/database" || x.StartsWith("/database/", StringComparison.Ordinal));
        patterns.Where(static x => x == "/studio/sqlite").Should().ContainSingle("the kit's home and the module's overview are one page");
    }

    /// <summary>The kit holds the health report's view, which has no route: the module serves it at its own segment, as it does its other pages.</summary>
    [Fact]
    public async Task The_health_page_is_at_the_modules_segment_and_at_no_other_address()
    {
        await using WebApplication app = CreateApp();
        app.MapDataStudio("/studio").AllowAnonymous();

        Patterns(app).Where(static x => x.EndsWith("/health", StringComparison.Ordinal)).Should().Equal("/studio/sqlite/health");

        await app.StartAsync(Xunit.TestContext.Current.CancellationToken);
        using HttpClient client = app.GetTestClient();

        using (HttpResponseMessage response = await client.GetAsync("/studio/sqlite/health", Xunit.TestContext.Current.CancellationToken))
        {
            response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        }

        using (HttpResponseMessage response = await client.GetAsync("/studio/health", Xunit.TestContext.Current.CancellationToken))
        {
            response.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound, "the kit's own root is no address of a SQLite host");
        }

        await app.StopAsync(Xunit.TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Every_rail_entry_and_every_route_the_kit_builds_is_a_page_of_the_composed_route_table()
    {
        using ServiceProvider host = SqliteHost.Build();
        StudioShellDescriptor shell = host.GetRequiredService<StudioShellDescriptor>();

        string[] routes = [.. shell.Navigation.SelectMany(static section => section.Items).Select(static item => item.Route).OfType<string>()];

        routes.Should().Contain(["activity", "sqlite", "sqlite/database", "sqlite/database/connection", "sqlite/relationships", "sqlite/storage"]);
        routes.Should().OnlyContain(static x => x == "activity" || x.StartsWith("sqlite", StringComparison.Ordinal));

        foreach (string route in routes)
        {
            shell.Routes.Match(route).Should().NotBeNull("the rail's '{0}' is a page of the composed route table", route);
        }

        StudioDescriptor descriptor = SqliteDescriptor.Instance;
        (string Name, string Route)[] kit =
        [
            (nameof(DatabaseLinks.BrowserRoute), DatabaseLinks.BrowserRoute(descriptor)),
            (nameof(DatabaseLinks.ObjectRoute), DatabaseLinks.ObjectRoute(descriptor)),
            (nameof(DatabaseLinks.RowRoute), DatabaseLinks.RowRoute(descriptor)),
            (nameof(DatabaseLinks.RelationshipsRoute), DatabaseLinks.RelationshipsRoute(descriptor)),
            (nameof(DatabaseLinks.QueryRoute), DatabaseLinks.QueryRoute(descriptor)),
        ];

        foreach ((string name, string route) in kit)
        {
            shell.Routes.Match(route).Should().NotBeNull("{0} = '{1}' opens a page", name, route);
            route.Should().StartWith("sqlite");
        }

        // The kit's own root is no address of a SQLite host, nor is a 1.x one.
        foreach (string address in new[] { "database", "database/object", "relationships", "query", "storage", "documents", "health" })
        {
            shell.Routes.Match(address).Should().BeNull("'{0}' is no page below the mount", address);
        }
    }

    [Fact]
    public void The_shortcut_sheet_lists_the_keys_the_kits_row_grid_answers_to_and_no_other()
    {
        string source = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio.Database", "Components", "Pages", "Database", "RowGrid.razor")).Replace("\r\n", "\n", StringComparison.Ordinal);
        int start = source.IndexOf("private async Task OnRowKeyAsync", StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1);
        int end = source.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        string body = source[start..end];

        HashSet<string> handled =
        [
            .. Regex.Matches(body, "\"((?:[^\"\\\\]|\\\\.)*)\"")
                .Select(static x => x.Groups[1].Value)
                .Where(static x => x.Length == 1 || Regex.IsMatch(x, "^[A-Z][A-Za-z]+$"))
                .Select(static x => x is " " or "Spacebar" ? "Space" : x),
        ];

        // The grid's arrows, Home and End are the shell's rowKeys listener's (studio.js, #205): the sheet lists the handler's keys plus the script's, both ways.
        handled.UnionWith(RowKeysScript.Keys());

        // The console's and the grid's groups are the kit's own, and the module has no component of its own that answers to a key.
        SqliteShortcuts.Groups.Should().Equal(DatabaseShortcuts.SqlEditor, DatabaseShortcuts.TableRows);
        StudioShortcutGroup group = DatabaseShortcuts.TableRows;
        HashSet<string> listed = [.. group.Shortcuts.SelectMany(static x => x.Chords)];

        handled.Should().BeEquivalentTo(listed);
        SqliteDescriptor.Instance.Shortcuts.Should().BeSameAs(SqliteShortcuts.Groups);
    }
}
