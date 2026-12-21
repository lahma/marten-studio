using Bunit;

using DataStudio.Database.Components.Pages;
using DataStudio.Database.Services.Database;
using DataStudio.Marten.Tests.Support;
using DataStudio.Postgres.Services.Connection;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// D55 (UX3-OVERVIEWS): the Postgres overview is a monitor. What needs attention comes first, as links; then one line of facts; then the largest tables,
/// its main content. Its one standing note, what the row and size numbers are, is a hint beside that table.
/// </summary>
public class PostgresOverviewAnatomyTests
{
    [Fact]
    public async Task The_header_is_the_shared_page_header_with_Refresh_and_no_about()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-table").Should().ContainSingle());
        page.Find(".ms-page-head h1").TextContent.Trim().Should().Be("Overview");
        page.Find(".ms-page-head-actions .ms-overview-refresh").TextContent.Trim().Should().Be("Refresh");
        page.FindAll(".ms-about-toggle").Should().BeEmpty("the page has no standing explanation of its own");
    }

    [Fact]
    public async Task What_needs_attention_comes_first_then_the_facts_then_the_largest_tables_as_the_main_content()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-table").Should().ContainSingle());
        string markup = page.Markup;
        int attention = markup.IndexOf("ms-stat-tiles", StringComparison.Ordinal);
        int facts = markup.IndexOf("ms-fact-line", StringComparison.Ordinal);
        int main = markup.IndexOf("data-ms-main", StringComparison.Ordinal);

        attention.Should().BePositive();
        facts.Should().BeGreaterThan(attention);
        main.Should().BeGreaterThan(facts);
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-pg-overview-tables");
        page.FindAll(".ms-stat-card, .ms-stat-grid, .ms-stat-link").Should().BeEmpty("a number is a tile only when it links to what it counts");
    }

    [Fact]
    public async Task The_numbers_that_have_a_list_are_links_and_the_others_are_not()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-table").Should().ContainSingle());
        page.FindAll(".ms-stat-tile").Select(static x => x.GetAttribute("href") ?? string.Empty).Should().HaveCount(2)
            .And.Contain(static x => x.Contains("sessions", StringComparison.Ordinal))
            .And.Contain(static x => x.Contains("health", StringComparison.Ordinal));
        page.FindAll(".ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "database").QuerySelector("a").Should().BeNull();
        page.FindAll(".ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "tables").QuerySelector("a").Should().NotBeNull();
    }

    [Fact]
    public async Task What_the_numbers_are_is_a_hint_beside_the_table_word_for_word()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-table").Should().ContainSingle());
        page.Find(".ms-pg-overview-tables .ms-ovw-region-head .ms-hint").Should().NotBeNull();
        page.Find("#ms-pg-overview-estimate-note .ms-pg-overview-estimate").TextContent.Should()
            .Contain("Postgres' own estimates (reltuples, relpages)").And.Contain("reading them takes no lock and scans nothing.");
        page.FindAll("p.ms-pg-overview-estimate").Should().BeEmpty("the note is no standing paragraph");
    }

    [Fact]
    public async Task A_partial_count_says_so_in_a_line_that_stays_and_both_facts_it_narrows_start_with_at_least()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.DatabaseObjects.Overview = FakeDatabaseObjects.Overview() with { Truncated = true };
        context.DatabaseObjects.List = FakeDatabaseObjects.List(new DatabaseObjectQuery(DatabaseObjectCategory.Tables)) with { Truncated = true };

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-truncated").Should().ContainSingle());
        var notice = page.Find(".ms-pg-overview-truncated");
        notice.TextContent.Should().StartWith("Only the first ").And.EndWith(" listed were weighed.");
        notice.Closest(".ms-hint, details, .ms-about").Should().BeNull("a partial result is a notice that stays visible (D55), never behind a hint, a fold or an About");

        string[] atLeast = [.. page.FindAll(".ms-fact").Where(static x => x.QuerySelector(".ms-fact-label")!.TextContent is "tables" or "estimated size")
            .Select(static x => x.QuerySelector(".ms-fact-value")!.TextContent)];
        atLeast.Should().HaveCount(2).And.OnlyContain(static x => x.StartsWith("≥ ", StringComparison.Ordinal));
    }

    /// <summary>
    /// #291: the size of a database above 1 GiB reads GiB, as Storage says it - never five-digit megabytes - and the estimate says what it counts, in Storage's own
    /// words, and leads to Storage, where the database's exact size is.
    /// </summary>
    [Fact]
    public async Task A_database_above_one_GiB_reads_GiB_on_the_fact_and_in_the_largest_tables()
    {
        const long Gib = 1L << 30;
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        DatabaseObjectList list = FakeDatabaseObjects.List(new DatabaseObjectQuery(DatabaseObjectCategory.Tables));
        context.DatabaseObjects.List = list with
        {
            Items = [.. list.Items.OfType<DatabaseRelationSummary>().Select(static (x, i) => x with { SizeBytes = i == 0 ? 30 * Gib : 0 })],
        };

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-table").Should().ContainSingle());
        page.FindAll(".ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "estimated size").QuerySelector(".ms-fact-value")!.TextContent
            .Should().Be("~30.0 GiB");
        page.FindAll(".ms-pg-overview-table tbody tr td:last-child").Select(static x => x.TextContent.Trim()).Should().Contain("~30.0 GiB");
        page.FindAll(".ms-pg-overview-table tbody tr td:last-child").Select(static x => x.TextContent.Trim()).Should().NotContain(static x => x.Contains(" MB", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_estimated_size_says_what_it_counts_in_the_words_Storage_uses_and_links_to_Storage()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-table").Should().ContainSingle());
        var fact = page.FindAll(".ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "estimated size");
        fact.QuerySelector("a")!.GetAttribute("href").Should().StartWith("postgres/storage");
        fact.TextContent.Should().Contain("by the catalog's page counts").And.Contain("over the tables listed here").And.Contain("indexes").And.Contain("TOAST");
    }

    [Fact]
    public async Task A_complete_count_says_nothing_of_the_kind()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-table").Should().ContainSingle());
        page.FindAll(".ms-pg-overview-truncated").Should().BeEmpty();
    }

    [Fact]
    public async Task Schemas_the_visitor_is_not_shown_are_counted_in_a_fact_beside_the_schemas_fact()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        DatabaseBrowserOverview overview = FakeDatabaseObjects.Overview();
        context.DatabaseObjects.Overview = overview with { Access = overview.Access with { WithheldSchemaCount = 3 } };

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-fact").Should().NotBeEmpty());
        string[] labels = [.. page.FindAll(".ms-fact-label").Select(static x => x.TextContent.Trim())];
        int schemas = Array.IndexOf(labels, "schemas");

        schemas.Should().BeGreaterThanOrEqualTo(0);
        labels[schemas + 1].Should().Be("not shown to you", "the count stands right after the number it narrows");
        page.FindAll(".ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "not shown to you").QuerySelector(".ms-fact-value")!.TextContent.Should().Be("3");
        page.FindAll(".ms-pg-overview-facts .ms-kv-key").Select(static x => x.TextContent.Trim()).Should().NotContain("Schemas", "the Server section no longer repeats the schemas");
    }

    [Fact]
    public async Task With_nothing_withheld_there_is_no_such_fact_and_one_schema_is_a_schema()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        DatabaseBrowserOverview overview = FakeDatabaseObjects.Overview();
        context.DatabaseObjects.Overview = overview with { Schemas = [.. overview.Schemas.Take(1)], Access = overview.Access with { WithheldSchemaCount = 0 } };

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-fact-label").Select(static x => x.TextContent.Trim()).Should().Contain("schema"));
        page.FindAll(".ms-fact-label").Select(static x => x.TextContent.Trim()).Should().NotContain("not shown to you");
    }

    [Fact]
    public async Task A_health_report_not_yet_read_has_no_tone_and_one_that_could_not_be_read_is_a_warning()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        context.Health.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => context.Health.Requests.Should().NotBeEmpty());
        Tile(page, "Health").TextContent.Should().Contain("...");
        Tile(page, "Health").ClassList.Should().NotContain(["ms-stat-tile-warning", "ms-stat-tile-danger"], "a report that has not come back is not a warning");

        context.Health.Failure = new InvalidOperationException("the sweep could not run");
        context.Health.Hold.SetResult();

        page.WaitForAssertion(() => Tile(page, "Health").TextContent.Should().Contain("could not check"));
        Tile(page, "Health").ClassList.Should().Contain("ms-stat-tile-warning");
    }

    /// <summary>
    /// #210: the Server section's "Database" row is what Database › Connection's header strip says the connection reaches - read
    /// through the glance the Overview's connection line already asks for - not the source's name, which the scope selector shows.
    /// </summary>
    [Fact]
    public async Task The_Database_row_is_the_database_Connections_header_names_not_the_sources_name()
    {
        await using PostgresComponentContext context = await ServerOfSourceAsync(Glance("app_check"));

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => DatabaseRow(page).Should().Be("app_check"));
        context.State.ActiveScope!.DatabaseId.Should().Be("app", "the source's own name is what the scope carries");
        page.FindAll(".ms-pg-overview-facts .ms-kv-value").Select(static x => x.TextContent.Trim()).Should().NotContain("app");
    }

    [Fact]
    public async Task A_header_that_says_not_set_reads_not_set_in_the_Database_row()
    {
        await using PostgresComponentContext context = await ServerOfSourceAsync(Glance("not set"));

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => DatabaseRow(page).Should().Be("not set"));
    }

    [Theory]
    [InlineData("not answered yet")]
    [InlineData("refused")]
    [InlineData("failed")]
    public async Task With_no_glance_to_draw_from_there_is_no_Database_row_and_the_rest_of_the_Server_section_is_drawn(string state)
    {
        await using PostgresComponentContext context = await ServerOfSourceAsync(
            state == "refused" ? ConnectionPageView.Refused(ConnectionRefusal.StorePolicy, "no") : Glance("app_check"));
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);

        if (state == "failed")
        {
            context.Connection.Failure = new InvalidOperationException("the glance could not be read");
        }
        else if (state == "not answered yet")
        {
            context.Connection.Hold = hold;
        }

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-facts").Should().ContainSingle());
        page.WaitForAssertion(() => context.Connection.GlanceRequests.Should().NotBeEmpty());

        page.FindAll(".ms-pg-overview-facts .ms-kv-key").Select(static x => x.TextContent.Trim()).Should().Equal("Platform");

        if (state != "not answered yet")
        {
            // The read settled with nothing to draw (the line is absent too): this is "answered with nothing", not "never answered".
            context.Connection.GlanceRequests.Should().NotBeEmpty();
            page.WaitForAssertion(() => page.FindAll(".ms-overview-connection").Should().BeEmpty());
        }

        // A held glance that then answers draws the row; the others never do.
        hold.TrySetResult();

        if (state == "not answered yet")
        {
            page.WaitForAssertion(() => DatabaseRow(page).Should().Be("app_check"));
        }
        else
        {
            page.FindAll(".ms-pg-overview-facts .ms-kv-key").Select(static x => x.TextContent.Trim()).Should().Equal("Platform");
        }
    }

    [Fact]
    public async Task The_glance_is_asked_once_for_the_line_and_the_row_together()
    {
        await using PostgresComponentContext context = await ServerOfSourceAsync(Glance("app_check"));

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => DatabaseRow(page).Should().Be("app_check"));
        page.WaitForAssertion(() => page.FindAll(".ms-overview-connection").Should().ContainSingle());
        context.Connection.GlanceRequests.Should().ContainSingle("one read serves the connection line and the Database row");
        context.Connection.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_glance_of_the_scope_the_visitor_left_never_names_its_database_beside_the_new_scopes_server()
    {
        TaskCompletionSource releaseApp = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseReporting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PostgresComponentContext context = new();
        context.Options.AddDataSource("app", _ => context.DataSource).AddDataSource("reporting", _ => context.DataSource);
        context.Connection.GlanceAnswer = async scope =>
        {
            await (scope.StoreKey == "app" ? releaseApp : releaseReporting).Task;
            return Glance(scope.StoreKey == "app" ? "app_check" : "reporting_db");
        };
        await context.ReadyAsync();
        await context.State.SetScopeAsync("app", "app", null, Xunit.TestContext.Current.CancellationToken);

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => context.Connection.GlanceRequests.Select(static x => x.StoreKey).Should().Contain("app"));
        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-facts").Should().ContainSingle());

        // The visitor changes scope and the page is still reloading (its health read is held), so the line has not been handed the new scope yet.
        context.Health.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task switching = context.State.SetScopeAsync("reporting", "reporting", null, Xunit.TestContext.Current.CancellationToken);
        context.State.ActiveScope!.StoreKey.Should().Be("reporting");

        // The old scope's glance answers now: its database is no part of the new scope's page, nor is its summary the line's.
        releaseApp.SetResult();
        await page.InvokeAsync(static () => { });
        page.FindAll(".ms-overview-connection").Should().BeEmpty("the old scope's summary is not drawn against the new scope");
        DatabaseRow(page).Should().BeNull("the glance of the scope the visitor left must not be drawn beside the new scope's server");

        context.Health.Hold.SetResult();
        await switching;
        releaseReporting.SetResult();
        page.WaitForAssertion(() => DatabaseRow(page).Should().Be("reporting_db"));
        page.FindAll(".ms-pg-overview-facts .ms-kv-value").Select(static x => x.TextContent.Trim()).Should().NotContain("app_check");
    }

    private static ConnectionPageView Glance(string database) =>
        new() { Header = [new("Database", database, "conn-database"), new("Role", "app", "conn-role")] };

    private static string? DatabaseRow(Bunit.IRenderedComponent<StudioHome> page) =>
        page.FindAll(".ms-pg-overview-facts .ms-kv-row").SingleOrDefault(static x => x.QuerySelector(".ms-kv-key")!.TextContent.Trim() == "Database")
            ?.QuerySelector(".ms-kv-value")!.TextContent.Trim();

    /// <summary>A context whose active source is <c>app</c>, whose Connection glance is the one given.</summary>
    private static async Task<PostgresComponentContext> ServerOfSourceAsync(ConnectionPageView glance)
    {
        PostgresComponentContext context = new();
        context.Connection.View = glance;
        context.Options.AddDataSource("app", _ => context.DataSource);
        await context.ReadyAsync();
        await context.State.SetScopeAsync("app", "app", null, Xunit.TestContext.Current.CancellationToken);
        return context;
    }

    private static AngleSharp.Dom.IElement Tile(Bunit.IRenderedComponent<StudioHome> page, string label) =>
        page.FindAll(".ms-stat-tile").Single(x => x.QuerySelector(".ms-stat-tile-label")!.TextContent.Trim() == label);

    [Fact]
    public async Task The_table_names_the_hints_note_as_its_description()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();

        var page = context.Render<StudioHome>();

        page.WaitForAssertion(() => page.FindAll(".ms-pg-overview-table").Should().ContainSingle());
        page.Find(".ms-pg-overview-table").GetAttribute("aria-describedby").Should().Be("ms-pg-overview-estimate-note");
        page.FindAll("#ms-pg-overview-estimate-note").Should().ContainSingle();
    }
}
