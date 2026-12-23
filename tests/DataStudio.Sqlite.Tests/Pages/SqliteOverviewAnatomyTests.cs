using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Components.Pages;
using DataStudio.Sqlite.Services.Health;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Pages;

/// <summary>D55 (UX3-OVERVIEWS): the SQLite overview leads with one line of facts, then the database's own section as its main content.</summary>
public sealed class SqliteOverviewAnatomyTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly BrowserDatabase database = new(analyze: true);
    private readonly TaskCompletionSource glanceRead = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Dispose() => database.Dispose();

    /// <param name="sqliteVersion">What the health engine takes the library's version to be: by default one with no listed problem, so that what these tests see does not move with the bundle.</param>
    /// <param name="file">The database the host registers; the sample one by default.</param>
    private async Task<SqliteComponentContext> ContextAsync(string sqliteVersion = "3.99.0", string? file = null) =>
        await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(file ?? database.Path)));
            },
            services => AddHealth(services, sqliteVersion)).ReadyAsync();

    /// <summary>The kit's health over a library of the version given, whatever the bundle is, with <see cref="glanceRead" /> told of a report.</summary>
    /// <param name="services">The host's services.</param>
    /// <param name="sqliteVersion">What the engine takes the library's version to be.</param>
    /// <param name="source">The source whose report it is told of; any source's by default.</param>
    private void AddHealth(IServiceCollection services, string sqliteVersion = "3.99.0", string? source = null)
    {
        services.AddSingleton<IHealthEngine>(provider => new SqliteHealthEngine(
            provider.GetRequiredService<SqliteHealthRegistry>(),
            provider.GetRequiredService<IHealthSettings>(),
            null,
            _ => sqliteVersion));
        services.AddScoped<IHealthService>(provider => new ObservedHealth(ActivatorUtilities.CreateInstance<HealthService>(provider), glanceRead, source));
    }

    /// <summary>Waits until the Overview's glance at Health has its report and has drawn what it draws of it: until then, nothing to see says nothing.</summary>
    private async Task GlanceReadAsync(IRenderedComponent<SqliteOverview> page)
    {
        await glanceRead.Task.WaitAsync(Wait, Xunit.TestContext.Current.CancellationToken);

        // Behind the turn that took the report, on the page's own dispatcher.
        await page.InvokeAsync(static () => { });
    }

    /// <summary>A file with nothing for Health to say, unless <paramref name="more" /> gives it something.</summary>
    private static string QuietFile(TempFolder folder, params string[] more)
    {
        string path = folder.File("quiet.db");

        using Microsoft.Data.Sqlite.SqliteConnection connection = new(TestDatabase.HostString(path));
        connection.Open();
        TestDatabase.Execute(connection, "CREATE TABLE a (id INTEGER PRIMARY KEY, name TEXT)");

        foreach (string statement in more)
        {
            TestDatabase.Execute(connection, statement);
        }

        return path;
    }

    private static async Task<HealthReport> SweepAsync(SqliteComponentContext context) =>
        await context.Services.GetRequiredService<IHealthService>()
            .GetReportAsync(context.State.ActiveScope!, HealthReportRequest.Regular, Xunit.TestContext.Current.CancellationToken);

    /// <summary>D55: what needs attention leads the page when there is any, and is then its one main content.</summary>
    [Fact]
    public async Task What_health_found_leads_the_page_as_its_main_content_and_links_to_Health()
    {
        await using SqliteComponentContext context = await ContextAsync("3.45.0");

        IRenderedComponent<SqliteOverview> page = context.Render<SqliteOverview>();
        page.WaitForAssertion(() => page.FindAll("section.ms-overview-health").Should().ContainSingle(), Wait);

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-overview-health");
        page.Find("section.ms-overview-health h2").TextContent.Should().Be("Needs attention");
        page.FindAll("section.ms-overview-health a").Should().Contain(static x => x.GetAttribute("href")!.Contains("sqlite/health", StringComparison.Ordinal));
        page.Markup.IndexOf("ms-overview-health", StringComparison.Ordinal).Should().BeLessThan(page.Markup.IndexOf("ms-sqlite-overview-database", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_nothing_found_the_page_says_nothing_about_attention()
    {
        // The sample database has a foreign key with no index, which is something to say: this test needs a file with nothing in it to say.
        using TempFolder folder = new();

        await using SqliteComponentContext context = await ContextAsync(file: QuietFile(folder));

        IRenderedComponent<SqliteOverview> page = context.Render<SqliteOverview>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().NotBeEmpty(), Wait);
        await GlanceReadAsync(page);

        (await SweepAsync(context)).Findings.Should().BeEmpty("or this test is about a page that has something to say");
        page.FindAll("section.ms-overview-health").Should().BeEmpty();
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-sqlite-overview-database");
    }

    /// <summary>A suggestion is not something that needs attention: it waits on the Health page.</summary>
    [Fact]
    public async Task A_suggestion_alone_does_not_ask_for_attention()
    {
        // An index and no statistics: L03, which is information.
        using TempFolder folder = new();
        await using SqliteComponentContext context = await ContextAsync(file: QuietFile(folder, "CREATE INDEX ix_a_name ON a (name)"));

        IRenderedComponent<SqliteOverview> page = context.Render<SqliteOverview>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().NotBeEmpty(), Wait);
        await GlanceReadAsync(page);

        (await SweepAsync(context)).Findings.Should().ContainSingle().Which.Severity.Should().Be(HealthSeverity.Info);
        page.FindAll("section.ms-overview-health").Should().BeEmpty();
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-sqlite-overview-database");
    }

    /// <summary>The scope selector tells its listeners one after another, and the page's own read is first: the glance is not told until that read ends.</summary>
    [Fact]
    public async Task What_was_found_in_the_database_left_behind_is_not_shown_under_the_new_ones_name()
    {
        using TempFolder folder = new();
        string quiet = QuietFile(folder);
        TaskCompletionSource<SqliteOverviewRead> second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SqliteOverviewRead first = new("C:/data/first.db", false, 4096, null, null, null);

        await using SqliteComponentContext context = await new SqliteComponentContext(
            options =>
            {
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
                options.AddDataSource("quiet", _ => new SqliteTestDataSource(TestDatabase.HostString(quiet)));
            },
            services =>
            {
                services.AddScoped<ISqliteOverviewReader>(_ => new HeldOverviewReader("quiet", first, second.Task));
                AddHealth(services, source: "quiet");
            }).ReadyAsync();

        IRenderedComponent<SqliteOverview> page = context.Render<SqliteOverview>();
        page.WaitForAssertion(() => page.FindAll("section.ms-overview-health").Should().ContainSingle(), Wait);

        Task switching = page.InvokeAsync(() => context.State.SetScopeAsync("quiet", "quiet", null, Xunit.TestContext.Current.CancellationToken));

        page.WaitForAssertion(() => page.FindAll("section.ms-overview-health").Should().BeEmpty(), Wait);
        await GlanceReadAsync(page);
        page.FindAll("section.ms-overview-health").Should().BeEmpty("the new database has nothing to say");
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-sqlite-overview-database");
        context.State.ActiveScope!.StoreKey.Should().Be("quiet");
        switching.IsCompleted.Should().BeFalse("the new database is still being read, which is the window this is about");

        second.SetResult(first);
        await switching;
    }

    [Fact]
    public async Task The_header_is_the_shared_page_header_with_Refresh()
    {
        await using SqliteComponentContext context = await ContextAsync();

        IRenderedComponent<SqliteOverview> page = context.Render<SqliteOverview>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().NotBeEmpty(), Wait);

        page.Find(".ms-page-head h1").TextContent.Trim().Should().Be("Overview");
        page.Find(".ms-page-head-actions .ms-overview-refresh").TextContent.Trim().Should().Be("Refresh");
    }

    [Fact]
    public async Task The_facts_are_one_line_and_the_database_section_is_the_main_content()
    {
        // With nothing for Health to say: something that needed attention would be the main content instead.
        using TempFolder folder = new();
        await using SqliteComponentContext context = await ContextAsync(file: QuietFile(folder));

        IRenderedComponent<SqliteOverview> page = context.Render<SqliteOverview>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().NotBeEmpty(), Wait);
        await GlanceReadAsync(page);

        string[] labels = [.. page.FindAll(".ms-fact-label").Select(static x => x.TextContent.Trim())];
        labels.Should().HaveCount(4);
        labels[0].Should().BeOneOf("table", "tables");
        labels[1].Should().BeOneOf("view", "views");
        labels[2].Should().BeOneOf("index", "indexes");
        labels[3].Should().BeOneOf("trigger", "triggers");
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-sqlite-overview-database");
        page.FindAll(".ms-stat-card, .ms-stat-grid").Should().BeEmpty();
        page.Markup.IndexOf("ms-fact-line", StringComparison.Ordinal).Should().BeLessThan(page.Markup.IndexOf("data-ms-main", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_count_of_tables_that_leaves_out_the_own_tables_of_SQLite_says_so_and_the_tables_and_views_are_links()
    {
        await using SqliteComponentContext context = await ContextAsync();

        IRenderedComponent<SqliteOverview> page = context.Render<SqliteOverview>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().NotBeEmpty(), Wait);

        page.Markup.Should().Contain("The tables count leaves out 2 tables SQLite keeps for itself");
        page.FindAll(".ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "tables").QuerySelector("a")!.GetAttribute("href").Should().Contain("database");
        page.FindAll(".ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "indexes").QuerySelector("a").Should().BeNull("the browser has no list of indexes by kind");
    }

    /// <summary>"1 triggers" is wrong: a fact names what it counts in the singular for exactly one, at 1 and at any other number.</summary>
    [Fact]
    public async Task A_fact_names_what_it_counts_in_the_singular_for_one_and_in_the_plural_otherwise()
    {
        await using SqliteComponentContext context = await ContextAsync();

        IRenderedComponent<SqliteOverview> page = context.Render<SqliteOverview>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().NotBeEmpty(), Wait);

        var facts = page.FindAll(".ms-fact").Select(static x => (Value: x.QuerySelector(".ms-fact-value")!.TextContent.Trim(), Label: x.QuerySelector(".ms-fact-label")!.TextContent.Trim())).ToList();

        facts.Should().Contain(static x => x.Value == "1" && x.Label.Length > 0, "the sample database has exactly one of something, which is the case this test is about");
        (string Singular, string Plural)[] nouns = [("table", "tables"), ("view", "views"), ("index", "indexes"), ("trigger", "triggers")];

        // The label is exactly the singular for one and exactly the plural for any other number: "2 index" and "1 indexes" both fail.
        foreach ((string value, string label) in facts)
        {
            (string singular, string plural) = nouns.Single(x => x.Singular == label || x.Plural == label);
            label.Should().Be(value == "1" ? singular : plural, $"a fact of {value} is named in the {(value == "1" ? "singular" : "plural")}");
        }
    }

    /// <summary>#291: the file's and the write-ahead log's sizes read in binary units up to PiB - 3.0 GiB, never "3072 MB" - as the Storage page says them.</summary>
    [Fact]
    public async Task The_file_and_the_write_ahead_log_read_GiB_above_one_GiB()
    {
        const long Gib = 1L << 30;
        await using SqliteComponentContext context = await new SqliteComponentContext(
            options => options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path))),
            services => services.AddScoped<ISqliteOverviewReader>(_ => new BigOverviewReader(new SqliteOverviewRead("C:/data/big.db", false, 3 * Gib, 2 * Gib, null, null)))).ReadyAsync();

        IRenderedComponent<SqliteOverview> page = context.Render<SqliteOverview>();
        page.WaitForAssertion(() => page.FindAll(".ms-sqlite-overview-facts .ms-kv-row").Should().NotBeEmpty(), Wait);

        string Row(string key) => page.FindAll(".ms-sqlite-overview-facts .ms-kv-row").Single(x => x.QuerySelector(".ms-kv-key")!.TextContent.Trim() == key).QuerySelector(".ms-kv-value")!.TextContent.Trim();

        Row("File size").Should().Be("3.0 GiB");
        Row("Write-ahead log size").Should().Be("2.0 GiB");
    }

    /// <summary>The SQLite Storage page has no owner column, so no owner filter tooltip sends a visitor to it to judge whose design an object is.</summary>
    [Fact]
    public void The_owner_filter_tooltip_does_not_send_the_visitor_to_a_judgement_Storage_does_not_make()
    {
        SqliteText.Instance.OwnerFilterOtherTitle.Should().NotContain("Storage");
        SqliteText.Create("FisherOptions", "SourceAuthorizationPolicy", new SqliteStoreFacts("Fisher", true, true)).OwnerFilterOtherTitle.Should().NotContain("Storage");
    }

    private sealed class BigOverviewReader(SqliteOverviewRead read) : ISqliteOverviewReader
    {
        public Task<SqliteOverviewRead> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default) => Task.FromResult(read);
    }

    /// <summary>Answers at once, except for the source <paramref name="held" />, whose read ends when the test says.</summary>
    private sealed class HeldOverviewReader(string held, SqliteOverviewRead read, Task<SqliteOverviewRead> later) : ISqliteOverviewReader
    {
        public Task<SqliteOverviewRead> ReadAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
            string.Equals(scope.StoreKey, held, StringComparison.Ordinal) ? later : Task.FromResult(read);
    }

    /// <summary>The kit's service, which says when a report has been read: of <paramref name="source" />, or of any when it is <see langword="null" />.</summary>
    private sealed class ObservedHealth(IHealthService inner, TaskCompletionSource read, string? source) : IHealthService
    {
        public async Task<HealthReport> GetReportAsync(StudioScope scope, HealthReportRequest request, CancellationToken cancellationToken = default)
        {
            HealthReport report = await inner.GetReportAsync(scope, request, cancellationToken);

            if (source is null || string.Equals(scope.StoreKey, source, StringComparison.Ordinal))
            {
                read.TrySetResult();
            }

            return report;
        }

        public Task<HealthGlance?> GlanceAsync(StudioScope scope, CancellationToken cancellationToken = default) => inner.GlanceAsync(scope, cancellationToken);

        public Task<HealthGlance?> CheckAsync(StudioScope scope, CancellationToken cancellationToken = default) => inner.CheckAsync(scope, cancellationToken);

        public Task<IReadOnlyList<HealthReportFinding>> CachedFindingsAsync(StudioScope scope, IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default) =>
            inner.CachedFindingsAsync(scope, codes, cancellationToken);
    }
}
