using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Components.Pages;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Components.Pages;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Tests.Modules;

/// <summary>The SQLite module's <c>StudioDescriptor</c>: what makes it this module - its key and pages, its sidebar, its nouns and the resource an authorization handler is shown.</summary>
public class SqliteDescriptorTests
{
    private static readonly StudioDescriptor Descriptor = SqliteDescriptor.Instance;

    [Fact]
    public void It_is_the_sqlite_module_at_its_own_segment()
    {
        Descriptor.Key.Should().Be("sqlite");
        Descriptor.ProductName.Should().Be("SQLite");
        Descriptor.PagesSegment.Should().Be("sqlite");
        Descriptor.PageAssemblies.Should().HaveCount(2);
        Descriptor.PageAssemblies[0].Should().Be(new StudioPageAssembly(typeof(StudioHome).Assembly, "/database", ServedAt: "sqlite"), "the kit's pages, compiled at /database and served here");
        Descriptor.PageAssemblies[0].Segment.Should().Be("sqlite");
        Descriptor.PageAssemblies[1].Should().Be(new StudioPageAssembly(typeof(SqliteOverview).Assembly, "/sqlite"));
        Descriptor.PageAssemblies[1].Segment.Should().Be("sqlite");
        Descriptor.ObjectCategories.Should().Equal(DatabaseObjectCategory.Tables, DatabaseObjectCategory.Views, DatabaseObjectCategory.Triggers);
        Descriptor.HomeComponent.Should().Be<SqliteOverview>();
        Descriptor.QueryComponent.Should().Be<DataStudio.Database.Components.Pages.Query.DatabaseSqlQuery>("the kit's console page, on this module's engine");
        Descriptor.PlanComponent.Should().BeNull("SQLite's plan is a tree of text the kit draws; there is no richer viewer (D32 is Postgres's)");
        Descriptor.PlanLink.Should().BeNull();
    }

    [Fact]
    public void It_names_its_sources_as_the_other_database_modules_do()
    {
        Descriptor.SourceQueryParameter.Should().Be("store");
        Descriptor.SourceNoun.Should().Be("data source");
        Descriptor.SourceLabel.Should().Be("Database");
        Descriptor.Summary.Should().Be("The structure and storage of the application's SQLite databases.");
        Descriptor.ExposedContent.Should().Be("the structure and storage of every SQLite database this application registered, and whatever its capabilities read,");
    }

    [Fact]
    public void It_has_no_sessions_page_its_own_health_checks_and_only_the_kits_shortcuts()
    {
        Descriptor.SessionsLink.Should().BeNull();
        Descriptor.HealthCheckAssemblies.Should().ContainSingle().Which.Assembly.Should().BeSameAs(typeof(SqliteOverview).Assembly);
        Descriptor.Shortcuts.Select(static x => x.Title).Should().Equal(["SQL editor", "Table rows (a row has focus)"], "the module shows the kit's console editor and row grid, and no component of its own that answers to a key");
        Descriptor.ExtraShortcuts.Should().BeEmpty();
    }

    [Fact]
    public void Its_dialect_is_sqlites_and_only_temp_is_a_system_schema()
    {
        Descriptor.SqlText.Should().BeSameAs(SqliteSqlText.Instance);
        Descriptor.IsSystemSchema("temp").Should().BeTrue();
        Descriptor.IsSystemSchema("TEMP").Should().BeTrue();
        Descriptor.IsSystemSchema("main").Should().BeFalse();
        Descriptor.IsSystemSchema("sqlite_schema").Should().BeFalse("it is a table of main, not a schema");
    }

    [Fact]
    public void The_resource_names_the_source_the_database_and_the_capability_and_no_tenant()
    {
        object resource = Descriptor.CreateResource(new StudioScope("default", "host", null), "RunSql");

        resource.Should().Be(new SqliteResource("default", "host", "RunSql"));
        Descriptor.CreateResource(new StudioScope("default", "host", null), null).Should().Be(new SqliteResource("default", "host", null));
    }

    [Fact]
    public void The_sidebar_has_the_overview_and_the_database_pages_below_the_module_segment()
    {
        using ServiceProvider host = Support.SqliteHost.Build();
        IReadOnlyList<StudioNavSection> navigation = Descriptor.Navigation(host.GetRequiredService<IDatabaseSettings>());

        navigation.Select(static x => x.Title).Should().Equal("Data", "Database", "Operations");
        StudioNavItem health = navigation[2].Items.Should().ContainSingle().Which;
        (health.Label, health.Route, health.BadgeKey).Should().Be(("Health", "sqlite/health", StudioNavBadgeKeys.Health));
        navigation[0].Items.Select(static x => (x.Label, x.Route)).Should().Equal(("Overview", "sqlite"), ("Query", "sqlite/query"));
        navigation[0].Items[0].Exact.Should().BeTrue("the overview sits at the module's home, a prefix of every other page");
        navigation[1].Items.Select(static x => (x.Label, x.Route)).Should().Equal(
            ("Tables", "sqlite/database"),
            ("Connection", "sqlite/database/connection"),
            ("Relationships", "sqlite/relationships"),
            ("Storage", "sqlite/storage"));
        navigation.SelectMany(static x => x.Items).Should().OnlyContain(static x => x.Route!.StartsWith("sqlite", StringComparison.Ordinal));
    }

    /// <summary>UI-4 D6: the console's door is in the rail while RunSql is effectively on (as the Postgres module's is, issue #37) and out of it otherwise; the page keeps its notice for an address.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void The_Query_entry_is_drawn_exactly_while_the_SQL_console_is_on(bool runSql, bool readOnly, bool shown)
    {
        using ServiceProvider host = Support.SqliteHost.Build(o =>
        {
            o.Capabilities = new SqliteCapabilities { RunSql = runSql };
            o.ReadOnly = readOnly;
        });
        IDatabaseSettings settings = host.GetRequiredService<IDatabaseSettings>();

        StudioNavItem query = Descriptor.Navigation(settings)[0].Items.Single(static x => x.Label == "Query");

        query.IsShown.Should().NotBeNull();
        query.IsShown!(settings).Should().Be(shown);
    }

    [Fact]
    public void The_marker_is_the_one_the_registration_claims()
    {
        SqliteDescriptor.Marker.Should().Be(new StudioRegistrationMarker("sqlite", "the SQLite module", "AddSqlite()"));
    }
}
