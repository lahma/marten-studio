using AngleSharp.Dom;

using Bunit;

using DataStudio.Database.Components.Pages.Query;
using DataStudio.Database.Services.Query;
using DataStudio.Postgres.Tests.Statements;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// UX3-QUERY: the SQL console as a workbench (D55). The editor, then one bar - the buttons, what the run did and what to read it by,
/// the result's tabs and its export - then the result. Nothing is said twice, and what changes how a result is read stays visible.
/// </summary>
public class SqlConsoleWorkbenchTests
{
    private static SqlConsoleResult OneRow(bool truncated = false) =>
        new([new SqlResultColumn("n", "int4")], [[new SqlCell("1", SqlCellKind.Number, false, 1)]], truncated, 500, TimeSpan.FromMilliseconds(4.15), ["a notice"], null, null);

    private static async Task<IRenderedComponent<SqlConsolePanel>> RenderAsync(PostgresComponentContext context)
    {
        context.WithAllCapabilities();
        await context.ReadyAsync();
        return context.Render<SqlConsolePanel>();
    }

    [Fact]
    public async Task The_panel_is_the_editor_then_one_bar_then_the_result_and_the_result_is_the_main_content()
    {
        await using PostgresComponentContext context = new();
        IRenderedComponent<SqlConsolePanel> panel = await RenderAsync(context);

        IElement bench = panel.Find(".ms-workbench.ms-query-workbench");
        bench.HasAttribute("data-ms-workbench").Should().BeTrue();
        bench.Children.Select(static x => x.ClassList.First(static c => c.StartsWith("ms-workbench-", StringComparison.Ordinal)))
            .Should().Equal("ms-workbench-input", "ms-workbench-bar", "ms-workbench-result");
        IElement sql = bench.QuerySelector(".ms-workbench-input #ms-query-sql")!;
        sql.GetAttribute("rows").Should().Be("2", "a short statement is two rows (it was six, UX3-POLISH)");
        sql.GetAttribute("data-ms-grows").Should().Be("true", "and the box grows with its text from there");
        sql.GetAttribute("style").Should().Be("--ms-editor-min-rows: 2; --ms-editor-max-rows: 12;", "to twelve rows, then it scrolls inside itself");
        sql.ParentElement!.ClassList.Should().Contain("ms-query-editor-grows");
        bench.QuerySelector(".ms-workbench-result")!.HasAttribute("data-ms-main").Should().BeTrue();
        panel.FindAll(".ms-query-editor-toolbar, .ms-query-editor-hint, .ms-query-kbd, .ms-query-stats, .ms-query-note").Should().BeEmpty(
            "the buttons are the bar's and the hints are their titles");
    }

    [Fact]
    public async Task The_bars_buttons_carry_the_chords_in_their_titles_and_run_is_the_one_primary()
    {
        await using PostgresComponentContext context = new();
        IRenderedComponent<SqlConsolePanel> panel = await RenderAsync(context);

        IElement run = panel.Find(".ms-workbench-actions .ms-query-run");
        run.GetAttribute("title").Should().Be("Run (Ctrl+Enter)");
        run.ClassList.Should().Contain("ms-btn-primary");
        panel.Find(".ms-workbench-actions .ms-query-save").GetAttribute("title").Should().Be("Save (Ctrl+S)");
        panel.FindAll(".ms-workbench-actions .ms-btn-primary").Should().ContainSingle("one primary button per view");
        panel.Find(".ms-workbench-actions .ms-query-explain").TextContent.Trim().Should().Be("Explain");

        IElement more = panel.Find(".ms-workbench-actions .ms-query-more-explain-button");
        more.GetAttribute("title").Should().Be("More explain options");
        panel.FindAll(".ms-query-more-explain .ms-menu-item-label").Select(static x => x.TextContent).Should().Equal("Explain analyze");
    }

    [Fact]
    public async Task While_a_statement_runs_the_cancel_button_is_neutral_and_the_status_says_how_long()
    {
        await using PostgresComponentContext context = new();
        context.SqlConsole.Gate = new TaskCompletionSource();
        IRenderedComponent<SqlConsolePanel> panel = await RenderAsync(context);

        await panel.Find("#ms-query-sql").ChangeAsync("select 1");
        Task running = panel.InvokeAsync(() => panel.Find(".ms-query-run").ClickAsync());

        panel.WaitForAssertion(() => panel.Find(".ms-workbench-actions .ms-query-cancel").GetAttribute("title").Should().Be("Cancel (Esc)"));
        panel.Find(".ms-query-cancel").ClassList.Should().NotContain("ms-btn-danger", "the danger style is for confirming a destructive step");
        panel.FindAll(".ms-workbench-actions .ms-query-run").Should().BeEmpty();
        panel.Find(".ms-workbench-status .ms-query-running").TextContent.Should().Contain("Running…");

        context.SqlConsole.Gate.SetResult();
        await running;
    }

    [Fact]
    public async Task A_run_says_its_rows_and_time_once_in_the_bar_and_opens_the_results_tab_with_an_export_menu()
    {
        await using PostgresComponentContext context = new();
        context.SqlConsole.Next = OneRow();
        IRenderedComponent<SqlConsolePanel> panel = await RenderAsync(context);

        await panel.Find("#ms-query-sql").ChangeAsync("select 1");
        await panel.InvokeAsync(() => panel.Find(".ms-query-run").ClickAsync());

        panel.WaitForAssertion(() => panel.Find(".ms-workbench-status .ms-query-status-text").TextContent.Trim().Should().Be("1 row in 4.15 ms"));
        panel.Markup.Split("4.15 ms").Length.Should().Be(2, "the duration is said once");
        panel.FindAll(".ms-query-stat, .ms-query-grid-footer").Should().BeEmpty("the summary strip and the grid's footer said it again");
        panel.Find("#ms-query-sql").GetAttribute("aria-describedby").Should().Be(panel.Find(".ms-query-status-text").Id);

        panel.FindAll(".ms-workbench-tools [role=tab]").Select(static x => x.TextContent.Trim()).Should().Equal("Results", "Plan", "Messages1");
        panel.Find(".ms-workbench-tools .ms-query-tab-active").Id.Should().Be("ms-query-tab-results");
        panel.Find(".ms-workbench-result [role=tabpanel]").GetAttribute("aria-labelledby").Should().Be("ms-query-tab-results");
        panel.Find(".ms-workbench-result .ms-query-grid-scroll").ClassList.Should().Contain("ms-workbench-scroll");
        panel.FindAll(".ms-workbench-tools .ms-query-export-menu .ms-menu-item-label").Select(static x => x.TextContent).Should().Equal("Export JSON", "Export CSV");
        panel.Find(".ms-workbench-tools .ms-query-export-menu > button").TextContent.Trim().Should().Be("Export");
        panel.FindAll("#ms-query-tab-sql").Should().BeEmpty("the statement is in the editor above and is not drawn again");
    }

    [Fact]
    public async Task A_capped_result_says_so_in_the_bar_and_its_sentence_is_a_hint()
    {
        await using PostgresComponentContext context = new();
        context.SqlConsole.Next = OneRow(truncated: true);
        IRenderedComponent<SqlConsolePanel> panel = await RenderAsync(context);

        await panel.Find("#ms-query-sql").ChangeAsync("select 1");
        await panel.InvokeAsync(() => panel.Find(".ms-query-run").ClickAsync());

        panel.WaitForAssertion(() => panel.Find(".ms-workbench-status .ms-chip.ms-chip-warning.ms-query-truncated").TextContent.Should().Be("capped"));
        panel.FindAll(".ms-workbench-status .ms-hint-popover").Select(static x => x.TextContent)
            .Should().Contain(static x => x.Contains("the reader was stopped rather than a limit appended", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_read_only_note_is_a_hint_beside_a_chip_in_the_bar_word_for_word_with_its_code_spans()
    {
        await using PostgresComponentContext context = new();
        IRenderedComponent<SqlConsolePanel> panel = await RenderAsync(context);

        IElement hint = panel.FindAll(".ms-workbench-status .ms-hint").Single(static x => x.QuerySelector("button")!.GetAttribute("aria-label") == "About the read-only transaction");
        hint.QuerySelector(".ms-hint-text")!.TextContent.Should().Be("read-only", "one control: the text and its icon, not a chip beside a button");
        panel.FindAll(".ms-workbench-status .ms-query-readonly-chip").Should().BeEmpty();
        IElement note = hint.QuerySelector(".ms-hint-popover")!;
        note.QuerySelectorAll("code").Should().NotBeEmpty("the backtick spans of the module's note are code");
        string expected = DataStudio.Postgres.Services.Postgres.PostgresText.Instance.ConsoleNote.Replace("`", string.Empty, StringComparison.Ordinal);
        string Squash(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Squash(note.TextContent).Should().Be(Squash(expected));
    }

    [Fact]
    public async Task After_an_explain_the_plan_tab_is_the_one_drawn_in_the_result_zone_and_a_plain_run_returns_to_the_results()
    {
        await using PostgresComponentContext context = new();
        context.SqlConsole.Next = new SqlConsoleResult([new SqlResultColumn("QUERY PLAN", "json")], [], false, 500, TimeSpan.FromMilliseconds(3), [], null, null)
        {
            PlanJson = ExplainFixtures.Get("15-offset-plain"),
        };
        IRenderedComponent<SqlConsolePanel> panel = await RenderAsync(context);

        await panel.Find("#ms-query-sql").ChangeAsync("select * from t order by id offset 150000 limit 10");
        await panel.InvokeAsync(() => panel.Find(".ms-query-explain").ClickAsync());

        panel.WaitForAssertion(() => panel.Find(".ms-workbench-tools .ms-query-tab-active").Id.Should().Be("ms-query-tab-plan"));
        panel.Find(".ms-workbench-result [role=tabpanel] .ms-plan-tree").Should().NotBeNull();

        context.SqlConsole.Next = OneRow();
        await panel.InvokeAsync(() => panel.Find(".ms-query-run").ClickAsync());
        panel.WaitForAssertion(() => panel.Find(".ms-workbench-tools .ms-query-tab-active").Id.Should().Be("ms-query-tab-results"));
    }

    [Fact]
    public async Task An_error_is_the_first_thing_in_the_result_zone_and_not_under_the_editor()
    {
        await using PostgresComponentContext context = new();
        context.SqlConsole.Next = new SqlConsoleResult([], [], false, 500, TimeSpan.Zero, [], new SqlError("42703", "column \"nope\" does not exist", 8, null, null), null);
        IRenderedComponent<SqlConsolePanel> panel = await RenderAsync(context);

        await panel.Find("#ms-query-sql").ChangeAsync("select nope from t");
        await panel.InvokeAsync(() => panel.Find(".ms-query-run").ClickAsync());

        panel.WaitForAssertion(() => panel.Find(".ms-workbench-result").FirstElementChild!.ClassList.Should().Contain("ms-query-error"));
        panel.FindAll(".ms-workbench-input .ms-query-error").Should().BeEmpty();
        panel.Find(".ms-workbench-status .ms-query-status-text").TextContent.Trim().Should().BeEmpty("an error is not a status");
    }

    [Fact]
    public async Task The_editor_is_described_by_the_status_text_and_by_the_error_only_while_one_is_drawn()
    {
        await using PostgresComponentContext context = new();
        context.SqlConsole.Next = new SqlConsoleResult([], [], false, 500, TimeSpan.Zero, [], new SqlError("42703", "column \"nope\" does not exist", 8, null, null), null);
        IRenderedComponent<SqlConsolePanel> panel = await RenderAsync(context);
        string statusId = panel.Find(".ms-workbench-status [role=status]").Id!;

        panel.Find("#ms-query-sql").GetAttribute("aria-describedby").Should().Be(statusId);

        await panel.Find("#ms-query-sql").ChangeAsync("select nope from t");
        await panel.InvokeAsync(() => panel.Find(".ms-query-run").ClickAsync());

        panel.WaitForAssertion(() => panel.Find(".ms-workbench-result .ms-query-error").Id.Should().NotBeNullOrEmpty());
        string errorId = panel.Find(".ms-workbench-result .ms-query-error").Id!;
        panel.Find("#ms-query-sql").GetAttribute("aria-describedby").Should().Be(statusId + " " + errorId);

        // The first keystroke takes the error away, and the description with it.
        await panel.Find("#ms-query-sql").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "select nop from t" });
        panel.FindAll(".ms-query-error").Should().BeEmpty();
        panel.Find("#ms-query-sql").GetAttribute("aria-describedby").Should().Be(statusId);
    }

    [Fact]
    public async Task Before_anything_ran_the_examples_are_the_result_zones_and_there_are_no_tabs()
    {
        await using PostgresComponentContext context = new();
        IRenderedComponent<SqlConsolePanel> panel = await RenderAsync(context);

        panel.FindAll(".ms-workbench-tools [role=tab]").Should().BeEmpty();
        panel.FindAll(".ms-workbench-result .ms-query-examples").Should().ContainSingle();
    }

    /// <summary>
    /// The bar's Run is wired to the editor's click method, which reads the box from the browser first (jzpn): the server holds the text of
    /// the last <c>change</c>, the browser answers with what the box holds now, and what runs is the second.
    /// </summary>
    [Fact]
    public async Task The_bars_Run_runs_the_text_the_box_holds_and_not_the_copy_the_server_held()
    {
        await using PostgresComponentContext context = new();
        IRenderedComponent<SqlConsolePanel> panel = await RenderAsync(context);
        context.JSInterop.Setup<string?>("martenStudio.query.readValue", _ => true).SetResult("select 11");
        await panel.Find("#ms-query-sql").ChangeAsync("select 22");

        await panel.InvokeAsync(() => panel.Find(".ms-workbench-actions .ms-query-run").ClickAsync());

        panel.WaitForAssertion(() => context.SqlConsole.Runs.Should().ContainSingle());
        context.SqlConsole.Runs[0].Request.Statement.Should().Be("select 11");
    }
}
