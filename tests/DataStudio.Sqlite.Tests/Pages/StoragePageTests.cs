using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Sqlite.Components.Pages;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Pages;

/// <summary>The Storage page (<c>/sqlite/storage</c>): the files and pages over a real file, and the per-table sizes, which are measured only on demand.</summary>
public class StoragePageTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static SqliteTableSizesRead Sizes(params SqliteTableSize[] tables) => new(null, tables, null, DateTimeOffset.UnixEpoch);

    private static async Task<(SqliteComponentContext Context, IRenderedComponent<SqliteStoragePage> Page)> With(ISqliteStorageReader reader)
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            },
            services => services.AddScoped(_ => reader)).ReadyAsync();

        return (context, context.Render<SqliteStoragePage>());
    }

    [Fact]
    public async Task It_draws_the_files_and_the_pages_over_a_real_file()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: true);

        using Microsoft.Data.Sqlite.SqliteConnection host = new(TestDatabase.HostString(path));
        host.Open();
        TestDatabase.Execute(host, "INSERT INTO o (name) VALUES ('two')");

        await using SqliteComponentContext context = await new SqliteComponentContext(
            options => options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)))).ReadyAsync();

        IRenderedComponent<SqliteStoragePage> page = context.Render<SqliteStoragePage>();

        page.WaitForElement("[data-tile='in-use']", Wait);

        page.Find("[data-tile='database'] .ms-storage-tile-note").TextContent.Should().Be(path);
        page.Find("[data-tile='wal'] .ms-storage-tile-value").TextContent.Should().NotBe("none");
        page.Find("[data-tile='shm'] .ms-storage-tile-value").TextContent.Should().NotBe("none");
        page.Find("[data-tile='free'] .ms-storage-tile-note").TextContent.Should().Contain("0.0%").And.Contain("0 on the freelist");
        page.Find("[data-tile='page-size'] .ms-storage-tile-value").TextContent.Should().EndWith("bytes");
        page.Find("[data-tile='auto-vacuum'] .ms-storage-tile-value").TextContent.Should().Be("none");
        page.Find(".ms-storage-estimates").TextContent.Should().Contain("VACUUM").And.Contain("incremental_vacuum");
        page.FindAll("button").Select(static x => x.TextContent).Should().NotContain(["VACUUM", "Vacuum"], "the page offers no action but Refresh and, where it can, Measure tables");
    }

    [Fact]
    public async Task A_library_without_dbstat_says_so_and_offers_no_measurement()
    {
        SqliteStorageRead read = PageFacts.StorageRead(new SqliteStorageFacts(4096, 100, 25, "none", "3.50.4", HasDbstat: false));
        FakeStorageReader reader = new(read, Sizes());
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(reader);
        await using SqliteComponentContext _ = context;

        page.WaitForElement("[data-note='no-dbstat']", Wait);

        page.Find("[data-note='no-dbstat']").TextContent.Should().Be(SqliteWords.NoDbstat).And.Contain("SQLITE_ENABLE_DBSTAT_VTAB");
        page.FindAll("[data-action='measure']").Should().BeEmpty();
        reader.Measurements.Should().Be(0);
    }

    [Fact]
    public async Task Nothing_is_measured_until_the_visitor_asks_and_a_refresh_never_repeats_the_measurement()
    {
        FakeStorageReader reader = new(
            PageFacts.StorageRead(),
            Sizes(
                new SqliteTableSize("big", 200_000, 100_000, 2, IsSqliteOwn: false, IsShadow: false, IsVirtual: false),
                new SqliteTableSize("sqlite_sequence", 4096, 0, 0, IsSqliteOwn: true, IsShadow: false, IsVirtual: false),
                new SqliteTableSize("product_search_data", 8192, 0, 0, IsSqliteOwn: false, IsShadow: true, IsVirtual: false),
                new SqliteTableSize("product_search", 0, 0, 0, IsSqliteOwn: false, IsShadow: false, IsVirtual: true)));
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(reader);
        await using SqliteComponentContext _ = context;

        page.WaitForElement("[data-action='measure']", Wait);
        reader.Measurements.Should().Be(0, "dbstat reads every page of the file");
        page.FindAll(".ms-storage-table").Should().BeEmpty();

        await page.InvokeAsync(() => page.Find("[data-action='measure']").Click());
        page.WaitForElement(".ms-storage-table", Wait);
        reader.Measurements.Should().Be(1);

        page.FindAll(".ms-storage-table tbody tr").Select(static x => x.Children[0].TextContent.Trim()).Should().Equal(
            "big", "sqlite_sequence · SQLite's own", "product_search_data · shadow table", "product_search · virtual");
        // 300000 of 409600 bytes (100 pages of 4096).
        page.Find(".ms-storage-table tbody tr .ms-storage-share-value").TextContent.Should().Be("73%");

        await page.InvokeAsync(() => page.Find(".ms-storage-actions button").Click());
        page.WaitForAssertion(() => reader.Reads.Should().Be(2), Wait);
        reader.Measurements.Should().Be(1, "Refresh re-reads the files and the pages, never the per-table sizes");
        page.FindAll(".ms-storage-table").Should().NotBeEmpty("the measurement stays on screen");
    }

    [Fact]
    public async Task Without_the_capability_the_button_is_disabled_names_the_property_and_says_what_measuring_costs()
    {
        FakeStorageReader reader = new(PageFacts.StorageRead(), Sizes());
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        await using SqliteComponentContext context = await new SqliteComponentContext(
            options => options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path))),
            services => services.AddScoped<ISqliteStorageReader>(_ => reader)).ReadyAsync();

        IRenderedComponent<SqliteStoragePage> page = context.Render<SqliteStoragePage>();
        page.WaitForElement("[data-action='measure']", Wait);

        page.Find("[data-action='measure']").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-note='measure-off']").TextContent.Should().Be(SqliteWords.MeasureNeedsCapability("SqliteOptions.Capabilities.BrowseDatabase"));
        page.Markup.Should().Contain(SqliteWords.MeasureNote, "the section still says what measuring would do");
        SqliteWords.MeasureNote.Should().Contain("QueryTimeout").And.Contain("rollback-journal").And.Contain("-wal").And.Contain("Activity");
        reader.Measurements.Should().Be(0);
    }

    [Fact]
    public async Task One_measurement_runs_at_a_time()
    {
        FakeStorageReader reader = new(PageFacts.StorageRead(), Sizes(), holdMeasurement: true);
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(reader);
        await using SqliteComponentContext _ = context;

        page.WaitForElement("[data-action='measure']", Wait);

        await page.InvokeAsync(() => page.Find("[data-action='measure']").Click());
        page.WaitForAssertion(() => page.Find("[data-action='measure']").HasAttribute("disabled").Should().BeTrue(), Wait);
        page.Find("[data-action='measure']").TextContent.Should().Be("Measuring...");

        await page.InvokeAsync(() => page.Find("[data-action='measure']").Click());
        reader.Measurements.Should().Be(1, "a second click while one runs does nothing");

        reader.Release();
        page.WaitForAssertion(() => page.Find("[data-action='measure']").HasAttribute("disabled").Should().BeFalse(), Wait);
    }

    [Fact]
    public async Task A_measurement_that_ran_out_of_time_names_the_option()
    {
        SqliteTableSizesRead stopped = new(null, null, SqliteWords.MeasurementStopped("30", SqliteText.OptionsName), DateTimeOffset.UnixEpoch);
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(new FakeStorageReader(PageFacts.StorageRead(), stopped));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("[data-action='measure']", Wait);
        await page.InvokeAsync(() => page.Find("[data-action='measure']").Click());
        page.WaitForElement("[data-note='measurement-failed']", Wait);

        page.Find("[data-note='measurement-failed']").TextContent.Should().Be("The measurement stopped after the time allowed (30 s). A larger SqliteOptions.QueryTimeout lets it run longer.");
        page.FindAll(".ms-storage-table").Should().BeEmpty();
    }

    [Fact]
    public async Task A_memory_database_says_it_has_no_file_and_shows_its_size_from_its_pages()
    {
        SqliteStorageRead read = PageFacts.StorageRead(new SqliteStorageFacts(4096, 10, 0, "none", "3.50.4", HasDbstat: false), inMemory: true);
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(new FakeStorageReader(read, Sizes()));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("[data-tile='database']", Wait);

        page.Find("[data-tile='database'] .ms-storage-tile-note").TextContent.Should().Contain("no file");
        page.Find("[data-tile='database'] .ms-storage-tile-value").TextContent.Should().Contain("40");
        page.FindAll("[data-tile='wal'], [data-tile='shm']").Should().BeEmpty();
    }

    [Fact]
    public async Task A_refused_visitor_is_told_so_and_sees_no_size()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(
            new FakeStorageReader(SqliteStorageRead.Refused(SqliteWords.StorageNotAuthorized, DateTimeOffset.UnixEpoch), Sizes()));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-storage-refusal", Wait);

        page.Find(".ms-storage-refusal").TextContent.Should().Contain("Your account may not see this database's storage");
        page.FindAll("[data-tile]").Should().BeEmpty();
    }

    [Fact]
    public async Task A_source_that_cannot_be_resolved_says_why_in_the_resolvers_words()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(
            new FakeStorageReader(SqliteStorageRead.Refused(SqliteWords.NoDataSourceRegistered("elsewhere"), DateTimeOffset.UnixEpoch), Sizes()));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-storage-refusal", Wait);

        page.Find(".ms-storage-refusal").TextContent.Should().Contain("No data source is registered under 'elsewhere'");
    }

    [Fact]
    public async Task A_database_that_cannot_be_read_keeps_its_files_and_says_why()
    {
        SqliteStorageRead read = new(null, "C:/data/app.db", false, null, null, null, null, SqliteWords.OverviewUnreadable("x"), DateTimeOffset.UnixEpoch);
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(new FakeStorageReader(read, Sizes()));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-storage-unreadable", Wait);

        page.Find(".ms-storage-unreadable").TextContent.Should().Be("The database could not be read: x");
        page.Find("[data-tile='database'] .ms-storage-tile-value").TextContent.Should().Be("not read");
        page.FindAll("[data-action='measure']").Should().BeEmpty("with nothing read, nothing can be measured");
    }
}
