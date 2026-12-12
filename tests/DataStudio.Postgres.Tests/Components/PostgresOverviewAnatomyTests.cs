using Bunit;

using DataStudio.Database.Components.Pages;
using DataStudio.Database.Services.Database;
using DataStudio.Marten.Tests.Support;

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
