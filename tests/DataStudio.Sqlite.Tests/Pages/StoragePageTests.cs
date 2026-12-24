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

    private static async Task<(SqliteComponentContext Context, IRenderedComponent<SqliteStoragePage> Page)> With(ISqliteStorageReader reader, bool mayWrite = true)
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.WriteAuthorizationPolicy = mayWrite ? null : "nobody";
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            },
            services =>
            {
                services.AddAuthorization(static options => options.AddPolicy("nobody", static policy => policy.RequireAssertion(static _ => false)));
                services.AddScoped(_ => reader);
            }).ReadyAsync();

        return (context, context.Render<SqliteStoragePage>());
    }

    /// <summary>D55: a loading line carries no marker, because the browser tests wait on the marker as the sign that the page has loaded; the settled page has exactly one.</summary>
    [Fact]
    public async Task While_the_read_runs_there_is_no_main_content_and_once_it_ends_there_is_one()
    {
        FakeStorageReader reader = new(PageFacts.StorageRead(), Sizes())
        {
            ReadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(reader);
        await using SqliteComponentContext _ = context;

        page.WaitForAssertion(() => reader.Reads.Should().BeGreaterThan(0), Wait);
        page.FindAll(".ms-loading-spinner").Should().ContainSingle("the read is still running");
        page.FindAll("[data-ms-main]").Should().BeEmpty("a loading line is not a main content");

        reader.ReadGate.SetResult();
        page.WaitForAssertion(() => page.FindAll(".ms-loading-spinner").Should().BeEmpty(), Wait);
        page.FindAll("[data-ms-main]").Should().ContainSingle();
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

        page.WaitForAssertion(() => Fact(page, "in use"), Wait);

        page.Find(".ms-page-identity [data-note='source']").TextContent.Should().Be(path, "the file's path is the page's second line");
        Value(page, "write-ahead log").Should().NotBe("none");
        Value(page, "shared memory").Should().NotBe("none");
        Value(page, "free").Should().Contain("(0.0%)");
        Value(page, "on the freelist").Should().Be("0");
        Value(page, "pages").Should().NotBeNullOrEmpty();
        page.Find(".ms-fact-line[aria-label='The pages']").TextContent.Should().NotContain("SQLite", "the version is the Overview's and the Connection page's");
        page.FindAll(".ms-fact[title]").Should().BeEmpty("no value or explanation lives only in a tooltip: a fact cannot be focused");
        page.Find(".ms-about").TextContent.Should().Contain("the -wal file beside the database").And.Contain("the -shm file beside the database");
        Value(page, "page size").Should().EndWith("bytes");
        Value(page, "auto_vacuum").Should().Be("none");
        page.Find(".ms-about .ms-storage-estimates").TextContent.Should().Contain("VACUUM").And.Contain("incremental_vacuum");
        page.Find(".ms-about .ms-storage-lead").TextContent.Should().Be(SqliteWords.StorageLead, "the lead is the About, word for word");
        page.FindAll("button").Select(static x => x.TextContent).Should().NotContain(["VACUUM", "Vacuum"], "the page offers no action but Refresh and, where it can, Measure tables");
    }

    /// <summary>
    /// #291: a size of a database, a file or a table is in binary units up to PiB, as Postgres' Storage page says it: a database above 1 GiB reads
    /// GiB, never thousands of megabytes, and the units are the ones <c>pg_size_pretty</c> uses.
    /// </summary>
    [Fact]
    public async Task A_size_above_one_GiB_reads_GiB_in_the_files_the_pages_and_the_tables()
    {
        const long Gib = 1L << 30;
        SqliteStorageRead read = new(
            null, "C:/data/big.db", false, 8 * Gib, 2 * Gib, 1L << 20,
            new SqliteStorageFacts(4096, 2 * Gib / 1024, Gib / 4096, "none", "3.50.4", HasDbstat: true), null, DateTimeOffset.UnixEpoch);
        FakeStorageReader reader = new(read, Sizes(new SqliteTableSize("big", 3 * Gib, Gib, 2, IsSqliteOwn: false, IsShadow: false, IsVirtual: false)));
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(reader);
        await using SqliteComponentContext _ = context;

        page.WaitForAssertion(() => Fact(page, "in use"), Wait);
        Value(page, "database file").Should().Be("8.0 GiB");
        Value(page, "write-ahead log").Should().Be("2.0 GiB");
        Value(page, "shared memory").Should().Be("1.0 MiB");
        Value(page, "in use").Should().StartWith("7.0 GiB");
        Value(page, "free").Should().StartWith("1.0 GiB");

        await page.InvokeAsync(() => page.Find("[data-action='measure']").ClickAsync());
        page.WaitForElement(".ms-storage-table", Wait);
        page.FindAll(".ms-storage-table tbody tr td.ms-storage-number").Select(static x => x.TextContent.Trim()).Should().Equal("3.0 GiB", "1.0 GiB", "4.0 GiB");
    }

    [Fact]
    public async Task A_visitor_the_write_policy_refuses_finds_the_button_off_with_the_reason()
    {
        SqliteStorageFacts facts = new(4096, 100, 25, "none", "3.50.4", HasDbstat: true);
        FakeStorageReader reader = new(PageFacts.StorageRead(facts), Sizes());
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(reader, mayWrite: false);
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-write-refusal", Wait);

        page.Find("[data-action='measure']").HasAttribute("disabled").Should().BeTrue();
        page.Find(".ms-write-refusal").TextContent.Trim().Should().Be("Your account may not browse the database here.");
        page.FindAll("[data-note='measure-off']").Should().BeEmpty("the capability is on: the refusal is the visitor's, not the application's");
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
        page.Find("[data-note='no-dbstat']").Closest("details, [hidden], [popover], .ms-about").Should().BeNull("the line is visible");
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

        await page.InvokeAsync(() => page.Find("[data-action='measure']").ClickAsync());
        page.WaitForElement(".ms-storage-table", Wait);
        reader.Measurements.Should().Be(1);

        page.FindAll(".ms-storage-table tbody tr").Select(static x => x.Children[0].TextContent.Trim()).Should().Equal(
            "big", "sqlite_sequence · SQLite's own", "product_search_data · shadow table", "product_search · virtual");
        // 300000 of 409600 bytes (100 pages of 4096).
        page.Find(".ms-storage-table tbody tr .ms-storage-share-value").TextContent.Should().Be("73%");

        await page.InvokeAsync(() => page.Find(".ms-storage-actions button").ClickAsync());
        page.WaitForAssertion(() => reader.Reads.Should().Be(2), Wait);
        reader.Measurements.Should().Be(1, "Refresh re-reads the files and the pages, never the per-table sizes");
        page.Find("[data-note='measured-at']").TextContent.Should().StartWith("Measured ", "the sizes are older than the page's own read by now");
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
        page.Find("#ms-sqlite-measure-note").TextContent.Should().Be(SqliteWords.MeasureNote, "in the hint beside the button, word for word");
        page.Find("[data-action='measure']").GetAttribute("aria-describedby").Should().Be("ms-sqlite-measure-note", "the button names the note as its description");
        page.Find("[data-note='measure-off']").Closest("details, [hidden], [popover], .ms-about").Should().BeNull("the refusal is a visible line that names the property");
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

        Task measured = page.InvokeAsync(() => page.Find("[data-action='measure']").ClickAsync());
        page.WaitForAssertion(() => page.Find("[data-action='measure']").HasAttribute("disabled").Should().BeTrue(), Wait);
        page.Find("[data-action='measure']").TextContent.Should().Be("Measuring...");

        await page.InvokeAsync(() => page.Find("[data-action='measure']").ClickAsync());
        reader.Measurements.Should().Be(1, "a second click while one runs does nothing");

        reader.Release();
        await measured;
        page.WaitForAssertion(() => page.Find("[data-action='measure']").HasAttribute("disabled").Should().BeFalse(), Wait);
    }

    [Fact]
    public async Task A_measurement_that_ran_out_of_time_names_the_option()
    {
        SqliteTableSizesRead stopped = new(null, null, SqliteWords.MeasurementStopped("30", SqliteText.OptionsName), DateTimeOffset.UnixEpoch);
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(new FakeStorageReader(PageFacts.StorageRead(), stopped));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("[data-action='measure']", Wait);
        await page.InvokeAsync(() => page.Find("[data-action='measure']").ClickAsync());
        page.WaitForElement("[data-note='measurement-failed']", Wait);

        page.Find("[data-note='measurement-failed']").TextContent.Should().Be("The measurement stopped after the time allowed (30 s). A larger SqliteOptions.QueryTimeout lets it run longer.");
        page.Find("[data-note='measurement-failed']").Closest("details, [hidden], [popover], .ms-about").Should().BeNull("the line is visible");
        page.FindAll(".ms-storage-table").Should().BeEmpty();
    }

    [Fact]
    public async Task A_measurement_the_policy_refused_says_so_in_a_visible_line()
    {
        SqliteTableSizesRead refused = new(SqliteWords.MeasureNotAuthorized, null, null, DateTimeOffset.UnixEpoch);
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(new FakeStorageReader(PageFacts.StorageRead(), refused));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("[data-action='measure']", Wait);
        await page.InvokeAsync(() => page.Find("[data-action='measure']").ClickAsync());
        page.WaitForElement("[data-note='sizes-refused']", Wait);

        page.Find("[data-note='sizes-refused']").TextContent.Should().Be(SqliteWords.MeasureNotAuthorized);
        page.Find("[data-note='sizes-refused']").Closest("details, [hidden], [popover], .ms-about").Should().BeNull("the line is visible");
        page.FindAll(".ms-storage-table").Should().BeEmpty();
    }

    [Fact]
    public async Task A_memory_database_says_it_has_no_file_and_shows_its_size_from_its_pages()
    {
        SqliteStorageRead read = PageFacts.StorageRead(new SqliteStorageFacts(4096, 10, 0, "none", "3.50.4", HasDbstat: false), inMemory: true);
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(new FakeStorageReader(read, Sizes()));
        await using SqliteComponentContext _ = context;

        page.WaitForAssertion(() => Fact(page, "database"), Wait);

        page.Find(".ms-about").TextContent.Should().Contain(SqliteWords.MemoryHasNoFile).And.NotContain("-wal file");
        page.FindAll(".ms-fact[title]").Should().BeEmpty();
        Value(page, "database").Should().Contain("40");
        page.FindAll(".ms-fact").Select(static x => x.QuerySelector(".ms-fact-label")!.TextContent).Should().NotContain(["write-ahead log", "shared memory"]);
    }

    [Fact]
    public async Task A_refused_visitor_is_told_so_and_sees_no_size()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(
            new FakeStorageReader(SqliteStorageRead.Refused(SqliteWords.StorageNotAuthorized, DateTimeOffset.UnixEpoch), Sizes()));
        await using SqliteComponentContext _ = context;

        page.WaitForElement(".ms-storage-refusal", Wait);

        page.Find(".ms-storage-refusal").TextContent.Should().Contain("Your account may not see this database's storage");
        page.FindAll(".ms-fact-line").Should().BeEmpty();
        page.Find(".ms-storage-refusal").HasAttribute("data-ms-main").Should().BeTrue("a refusal is the page's main content when there is nothing else");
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
        Value(page, "database file").Should().Be("not read");
        page.Find(".ms-fact-line").ParentElement!.HasAttribute("data-ms-main").Should().BeTrue("with no table section below, the files are the main content");
        page.FindAll("[data-action='measure']").Should().BeEmpty("with nothing read, nothing can be measured");
    }

    /// <summary>One fact of the page's lines, by its label.</summary>
    private static AngleSharp.Dom.IElement Fact(IRenderedComponent<SqliteStoragePage> page, string label) =>
        page.FindAll(".ms-fact").Single(x => x.QuerySelector(".ms-fact-label")!.TextContent == label);

    private static string Value(IRenderedComponent<SqliteStoragePage> page, string label) => Fact(page, label).QuerySelector(".ms-fact-value")!.TextContent;

    /// <summary>D55: the header, the About, one main content - the tables - and the files and pages as lines of facts.</summary>
    [Fact]
    public async Task The_page_is_a_monitor_with_its_explanations_in_the_About_and_the_tables_as_its_main_content()
    {
        (SqliteComponentContext context, IRenderedComponent<SqliteStoragePage> page) = await With(new FakeStorageReader(PageFacts.StorageRead(), Sizes()));
        await using SqliteComponentContext _ = context;

        page.WaitForElement("[data-action='measure']", Wait);

        page.Find("h1.ms-page-title").TextContent.Should().Be("Storage");
        page.Find(".ms-about-toggle").GetAttribute("data-ms-toggle").Should().Be("about:sqlite/storage");
        page.Find(".ms-about").HasAttribute("hidden").Should().BeTrue("the About is closed until asked for");
        page.Find(".ms-about").TextContent.Should().Contain(SqliteWords.StorageLead).And.Contain(SqliteWords.FreePagesSentence);
        page.FindAll("[data-ms-main]").Should().ContainSingle("one main content in every state");
        page.Find("[data-ms-main] [data-action='measure']").Should().NotBeNull("the Tables section, with its Measure button, is the main content");
        page.FindAll(".ms-fact-line").Select(static x => x.GetAttribute("aria-label")).Should().Equal("The files", "The pages");
        page.FindAll(".ms-storage-tile").Should().BeEmpty();
    }
}
