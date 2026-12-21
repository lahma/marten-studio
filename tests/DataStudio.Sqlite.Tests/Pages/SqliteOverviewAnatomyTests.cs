using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Sqlite.Components.Pages;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Pages;

/// <summary>D55 (UX3-OVERVIEWS): the SQLite overview leads with one line of facts, then the database's own section as its main content.</summary>
public sealed class SqliteOverviewAnatomyTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly BrowserDatabase database = new(analyze: true);

    public void Dispose() => database.Dispose();

    private async Task<SqliteComponentContext> ContextAsync() =>
        await new SqliteComponentContext(
            options =>
            {
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(database.Path)));
            }).ReadyAsync();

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
        await using SqliteComponentContext context = await ContextAsync();

        IRenderedComponent<SqliteOverview> page = context.Render<SqliteOverview>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().NotBeEmpty(), Wait);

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
}
