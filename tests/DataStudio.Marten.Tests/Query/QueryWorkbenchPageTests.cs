using Bunit;

using DataStudio.Database.Services.Query;
using DataStudio.Marten.Services.Query;
using DataStudio.Marten.Tests.Components;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

using QueryPage = DataStudio.Marten.Components.Pages.Query.Query;

namespace DataStudio.Marten.Tests.Query;

/// <summary>
/// UX3-QUERY (D55): the Marten Query page's header, its closed saved-queries panel, and the where-clause mode as a workbench - the
/// filter row and the editor, one bar, then the result. The console's own bar is <c>SqlConsoleWorkbenchTests</c>'s.
/// </summary>
public class QueryWorkbenchPageTests
{
    private const string Note =
        "Your predicate is parenthesised, with the studio's own terms on both sides of it - the tenant when this collection is tenanted, and mt_deleted = false " +
        "when it is soft-deleted - so a clause can narrow what you see but never widen it. Your brackets have to balance, because a ) with nothing to close would " +
        "close the studio's. A trailing order by …, limit n or offset n is lifted out of the predicate and placed on the statement; a limit of your own is clamped " +
        "down to the Rows selector, never up. Everything else is SQL against this one table, run inside a read-only transaction, values written into the clause " +
        "rather than bound.";

    private static StudioComponentContext CreateContext(FakeQueryService service, bool runSql = false)
    {
        var context = new StudioComponentContext();
        context.WithStores("default");
        context.Options.Capabilities.RunSql = runSql;
        context.Services.AddFallbackServiceProvider(new QueryServices(service));
        return context;
    }

    private sealed class QueryServices(FakeQueryService instance) : IServiceProvider
    {
        public object? GetService(Type requested) =>
            requested == typeof(IQueryService) || requested == typeof(DataStudio.Postgres.Services.Sources.ISqlConsoleService) || requested == typeof(IDatabaseConsoleService)
                ? instance
                : null;
    }

    private static MartenQueryResult Result(int rowLimit = 50, SqlError? error = null) =>
        new(
            "person",
            [new MartenQueryRow("42", """{"Name":"Alice"}""")],
            "select d.\"id\", d.\"data\"::text from \"studio\".\"mt_doc_person\" as d limit @limit",
            ["@limit = 50"],
            TimeSpan.FromMilliseconds(4),
            rowLimit,
            true,
            error,
            ExplainResult.Unavailable("No plan: fetching one runs EXPLAIN."));

    private static string Squash(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static async Task RunAsync(IRenderedComponent<QueryPage> page, string clause = "where 1 = 1")
    {
        await page.Find("#ms-query-where").ChangeAsync(new ChangeEventArgs { Value = clause });
        await page.Find(".ms-query-run").ClickAsync(new MouseEventArgs());
    }

    [Fact]
    public void The_header_is_the_shared_one_with_the_mode_tabs_beside_the_title_and_the_saved_button_in_its_actions()
    {
        using StudioComponentContext context = CreateContext(new FakeQueryService().WithType("person"));

        var page = context.Render<QueryPage>();

        page.Find(".ms-page-header h1.ms-page-title").TextContent.Should().Be("Query");
        page.FindAll(".ms-page-head-title [role=tab]").Select(static x => x.Id).Should().Equal("ms-query-mode-marten", "ms-query-mode-sql", "ms-query-mode-linq");
        page.Find(".ms-page-head-title [role=tablist]").GetAttribute("aria-label").Should().Be("Query mode");

        var toggle = page.Find(".ms-page-head-actions button.ms-query-saved-toggle");
        toggle.TextContent.Should().Be("Saved");
        toggle.GetAttribute("aria-expanded").Should().Be("false");
        toggle.GetAttribute("aria-controls").Should().Be("ms-query-side");
        toggle.GetAttribute("data-ms-toggle").Should().Be("query-saved");
        page.FindAll(".ms-page-head-actions [role=tab]").Should().BeEmpty("the Saved button is not a fourth tab");
    }

    [Fact]
    public void The_saved_panel_is_rendered_closed_with_its_id_in_every_mode_it_is_offered()
    {
        using StudioComponentContext context = CreateContext(new FakeQueryService().WithType("person"));

        var page = context.Render<QueryPage>();

        var side = page.Find("aside#ms-query-side");
        side.HasAttribute("hidden").Should().BeTrue();
        side.QuerySelector(".ms-query-drawer").Should().NotBeNull("the drawer is rendered, so Save… has a name field to bring up");
    }

    [Fact]
    public async Task Without_run_sql_the_sql_mode_has_no_saved_button_and_no_panel()
    {
        using StudioComponentContext context = CreateContext(new FakeQueryService().WithType("person"), runSql: false);

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-mode-sql").ClickAsync();

        page.FindAll(".ms-query-saved-toggle, #ms-query-side").Should().BeEmpty();
    }

    [Fact]
    public void The_where_mode_is_the_filter_row_and_the_editor_then_one_bar_then_the_result()
    {
        using StudioComponentContext context = CreateContext(new FakeQueryService().WithType("person"));

        var page = context.Render<QueryPage>();

        var bench = page.Find(".ms-workbench.ms-query-workbench");
        bench.Children.Select(static x => x.ClassList.First(static c => c.StartsWith("ms-workbench-", StringComparison.Ordinal)))
            .Should().Equal("ms-workbench-input", "ms-workbench-bar", "ms-workbench-result");
        bench.QuerySelector(".ms-workbench-input .ms-query-toolbar #ms-query-type")!.Should().NotBeNull();
        bench.QuerySelector(".ms-workbench-input #ms-query-where")!.GetAttribute("rows").Should().Be("2");
        page.FindAll(".ms-query-editor-toolbar, .ms-query-kbd, .ms-query-stats, .ms-query-note").Should().BeEmpty();
        page.Find(".ms-workbench-actions .ms-query-run").GetAttribute("title").Should().Be("Run (Ctrl+Enter)");
        page.Find(".ms-workbench-actions .ms-query-save").GetAttribute("title").Should().Be("Save (Ctrl+S)");
        page.FindAll(".ms-workbench-actions .ms-btn-primary").Should().ContainSingle();
    }

    [Fact]
    public async Task A_run_says_its_rows_and_time_once_in_the_bar_and_draws_the_tabs_in_their_order_with_one_export_menu()
    {
        FakeQueryService service = new FakeQueryService().WithType("person");
        service.MartenResult = Result();
        using StudioComponentContext context = CreateContext(service);

        var page = context.Render<QueryPage>();
        await RunAsync(page);

        page.WaitForAssertion(() => page.Find(".ms-workbench-status .ms-query-status-text").TextContent.Trim().Should().Be("1 rows in 4 ms"));
        page.FindAll(".ms-query-stat, .ms-query-editor-ok").Should().BeEmpty("the rows and the time are said once");

        page.FindAll(".ms-workbench-tools [role=tab]").Select(static x => x.TextContent.Trim()).Take(3).Should().Equal("Results", "Generated SQL", "Plan");
        page.FindAll(".ms-workbench-tools [role=tab]")[^1].TextContent.Trim().Should().StartWith("Messages");
        page.FindAll(".ms-workbench-tools [role=tab]").Select(static x => x.Id).Should().Equal("ms-query-tab-results", "ms-query-tab-sql", "ms-query-tab-plan", "ms-query-tab-messages");
        page.Find(".ms-workbench-tools .ms-query-tab-active").Id.Should().Be("ms-query-tab-results");
        page.Find("#ms-query-where").GetAttribute("aria-describedby").Should().Be(page.Find(".ms-query-status-text").Id);

        page.FindAll(".ms-workbench-tools .ms-query-export-menu .ms-menu-item-label").Select(static x => x.TextContent).Should().Equal("Export JSON", "Export CSV");
        page.Find(".ms-workbench-tools .ms-query-export-menu > button").TextContent.Trim().Should().Be("Export");
        page.FindAll(".ms-workbench-result .ms-query-marten-rows tbody tr").Should().ContainSingle();
        page.Find(".ms-workbench-result .ms-table-scroll").ClassList.Should().Contain("ms-workbench-scroll");
    }

    [Fact]
    public async Task A_capped_result_shows_the_capped_chip_in_the_bar()
    {
        FakeQueryService service = new FakeQueryService().WithType("person");
        service.MartenResult = Result(rowLimit: 1);
        using StudioComponentContext context = CreateContext(service);

        var page = context.Render<QueryPage>();
        await RunAsync(page);

        page.WaitForAssertion(() => page.Find(".ms-workbench-status .ms-chip.ms-chip-warning.ms-query-truncated").TextContent.Should().Be("capped"));
    }

    [Fact]
    public void The_clause_note_is_a_read_only_text_hint_in_the_bar_word_for_word()
    {
        using StudioComponentContext context = CreateContext(new FakeQueryService().WithType("person"));

        var page = context.Render<QueryPage>();

        var hint = page.FindAll(".ms-workbench-status .ms-hint").Single();
        var button = hint.QuerySelector("button")!;
        button.GetAttribute("aria-label").Should().Be("How the clause is applied");
        button.QuerySelector(".ms-hint-text")!.TextContent.Should().Be("How the clause is applied", "the visible text is the name (WCAG 2.5.3)");
        Squash(hint.QuerySelector(".ms-hint-popover")!.TextContent).Should().Be(Note);
        hint.QuerySelectorAll(".ms-hint-popover code").Select(static x => x.TextContent).Should().Equal("mt_deleted = false", ")", "order by …", "limit n", "offset n", "limit");
    }

    [Fact]
    public async Task The_generated_sql_and_its_note_are_the_sql_tab_and_the_plan_and_messages_have_theirs()
    {
        FakeQueryService service = new FakeQueryService().WithType("person");
        service.MartenResult = Result();
        using StudioComponentContext context = CreateContext(service);

        var page = context.Render<QueryPage>();
        await RunAsync(page);
        page.WaitForAssertion(() => page.FindAll("#ms-query-tab-sql").Should().ContainSingle());

        await page.ClickCurrentAsync("#ms-query-tab-sql");
        page.Find(".ms-workbench-result .ms-query-sql").TextContent.Should().Contain("mt_doc_person");
        page.Find(".ms-workbench-result .ms-query-sql-note").TextContent.Should().Contain("@limit = 50");

        await page.ClickCurrentAsync("#ms-query-tab-plan");
        page.Find(".ms-workbench-result .ms-query-no-plan").TextContent.Should().Contain("EXPLAIN");
    }

    [Fact]
    public async Task An_error_is_the_first_thing_in_the_result_zone_and_describes_the_editor_while_it_is_drawn()
    {
        FakeQueryService service = new FakeQueryService().WithType("person");
        service.MartenResult = Result(error: new SqlError("42601", "syntax error at or near \"=\"", 0, null, null));
        using StudioComponentContext context = CreateContext(service);

        var page = context.Render<QueryPage>();
        string statusId = page.Find(".ms-query-status-text, .ms-query-running").Id!;
        page.Find("#ms-query-where").GetAttribute("aria-describedby").Should().Be(statusId);

        await RunAsync(page, "where a == b");

        page.WaitForAssertion(() => page.Find(".ms-workbench-result").FirstElementChild!.ClassList.Should().Contain("ms-query-error"));
        page.FindAll(".ms-workbench-input .ms-query-error").Should().BeEmpty();
        string errorId = page.Find(".ms-workbench-result .ms-query-error").Id!;
        errorId.Should().NotBeNullOrEmpty();
        page.Find("#ms-query-where").GetAttribute("aria-describedby").Should().Be(statusId + " " + errorId);
    }

    [Fact]
    public async Task Save_brings_the_saved_panel_up_through_the_script_before_it_asks_for_a_name()
    {
        FakeQueryService service = new FakeQueryService().WithType("person");
        using StudioComponentContext context = CreateContext(service);

        var page = context.Render<QueryPage>();
        await page.Find("#ms-query-where").ChangeAsync(new ChangeEventArgs { Value = "where 1 = 1" });
        await page.Find(".ms-query-save").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() => page.FindAll("#ms-query-save-name").Should().ContainSingle());
        context.JSInterop.Invocations["martenStudio.remember.show"].Should().ContainSingle().Which.Arguments.Should().Equal("query-saved");
    }

    /// <summary>The bar's Run is wired to the editor's click method, which reads the box from the browser first (jzpn).</summary>
    [Fact]
    public async Task The_where_modes_Run_runs_the_clause_the_box_holds_and_not_the_copy_the_server_held()
    {
        var service = new FakeQueryService().WithType("person");
        using StudioComponentContext context = CreateContext(service);

        var page = context.Render<QueryPage>();
        context.JSInterop.Setup<string?>("martenStudio.query.readValue", _ => true).SetResult("data ->> 'Name' = 'Ada'");
        await page.Find("#ms-query-where").ChangeAsync("data ->> 'Name' = 'Bo'");

        await page.InvokeAsync(() => page.Find(".ms-workbench-actions .ms-query-run").ClickAsync());

        page.WaitForAssertion(() => service.MartenRequests.Should().ContainSingle());
        service.MartenRequests[0].WhereClause.Should().Be("data ->> 'Name' = 'Ada'");
    }
}
