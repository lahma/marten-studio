using AngleSharp.Dom;

using Bunit;

using DataStudio.Database.Components.Pages.Query;
using DataStudio.Database.Services.Query;
using DataStudio.Postgres.Components.Pages.Query;
using DataStudio.Postgres.Services.Query;
using DataStudio.Postgres.Tests.Statements;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// UX3-PLAN: the Plan page as a workbench (D55). One input with two tabs, the mode, the options and the timeout in one row, one bar
/// (the primary button, what the run did and what to read it by, Before and After), then the plan. The words are the page's own, moved:
/// the lead into the About, the note and the timeout's sentence into hints; what changes how the screen is read stays visible.
/// </summary>
public class PlanWorkbenchTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static async Task<PostgresComponentContext> ReadyAsync(bool runSql = true)
    {
        PostgresComponentContext context = new();

        if (runSql)
        {
            context.WithAllCapabilities();
        }

        return await context.ReadyAsync();
    }

    private static PlanRunResult Ran(IReadOnlyList<string>? leftOut = null) => new()
    {
        PlanJson = PlanFixtures.Get("analyzed-join"),
        Duration = TimeSpan.FromMilliseconds(12),
        Options = "analyze, buffers, format json",
        ServerMajor = 16,
        LeftOut = leftOut ?? [],
    };

    private static async Task PasteAsync(PostgresComponentContext context, IRenderedComponent<PlanPage> page, string text)
    {
        JSRuntimeInvocationHandler<int> sending = context.JSInterop.Setup<int>("martenStudio.query.sendInChunks", static _ => true);

        PlanPaste paste = page.FindComponent<PlanPaste>().Instance;
        // The paste tab is the one with the button (UX3-PLAN-VIEW): open it where there are tabs.
        if (page.FindAll("#ms-plan-tab-paste").Count > 0)
        {
            await page.Find("#ms-plan-tab-paste").ClickAsync();
        }

        // The draw waits for the text, so it is awaited once the text is there: the page has then finished with the paste.
        Task drawing = page.Find(".ms-plan-paste-draw").ClickAsync();
        await page.InvokeAsync(() => paste.BeginPaste());
        await page.InvokeAsync(() => paste.PasteChunk(text));
        sending.SetResult(text.Length);
        await drawing;
    }

    [Fact]
    public async Task With_the_console_on_the_page_is_one_input_one_bar_and_the_result_which_is_the_main_content()
    {
        await using PostgresComponentContext context = await ReadyAsync();

        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        IElement bench = page.Find(".ms-workbench.ms-plan-workbench");
        bench.Children.Select(static x => x.ClassList.First(static c => c.StartsWith("ms-workbench-", StringComparison.Ordinal)))
            .Should().Equal("ms-workbench-input", "ms-workbench-bar", "ms-workbench-result");
        bench.QuerySelector(".ms-workbench-result")!.HasAttribute("data-ms-main").Should().BeTrue();

        IElement input = bench.QuerySelector(".ms-workbench-input")!;
        input.QuerySelector("#ms-plan-sql")!.GetAttribute("rows").Should().Be("6");
        input.QuerySelectorAll(".ms-plan-modes, .ms-plan-options, #ms-plan-paste").Should().HaveCount(3, "the statement, the choices and the paste box are one input");
        input.QuerySelector(".ms-plan-timeout").Should().BeNull("the timeout acts on the run, so it stands in the bar beside the button that starts it (UX3-POLISH)");
        bench.QuerySelector(".ms-workbench-actions > .ms-plan-timeout")!.QuerySelector("#ms-plan-timeout").Should().NotBeNull();
        page.FindAll(".ms-query-editor-toolbar, .ms-query-editor-status, .ms-query-note, .ms-plan-timeout-note, .ms-plan-page > .ms-plan-paste").Should().BeEmpty();

        // The choices stand in one row under the editor, in the order the page always had; the timeout is the bar's, after the button.
        input.QuerySelector(".ms-plan-choices")!.Children.Select(static x => x.ClassList.First(static c => c.StartsWith("ms-plan-", StringComparison.Ordinal)))
            .Should().Equal("ms-plan-modes", "ms-plan-options");
        bench.QuerySelector(".ms-workbench-actions")!.Children.Select(static x => x.ClassList.First(static c => c.StartsWith("ms-", StringComparison.Ordinal)))
            .Should().Equal("ms-btn", "ms-plan-timeout");
    }

    [Fact]
    public async Task The_options_row_keeps_every_fieldset_legend_id_and_label()
    {
        await using PostgresComponentContext context = await ReadyAsync();

        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        page.FindAll(".ms-plan-modes legend, .ms-plan-options legend").Select(static x => x.TextContent).Should().Equal("Plan", "Options");
        page.FindAll(".ms-plan-mode").Select(static x => x.TextContent.Trim()).Should().Equal("Explain", "Explain analyze", "Generic plan");
        page.FindAll(".ms-plan-option input").Select(static x => x.Id).Should().Equal(
            "ms-plan-option-buffers", "ms-plan-option-timing", "ms-plan-option-verbose", "ms-plan-option-settings", "ms-plan-option-wal", "ms-plan-option-memory", "ms-plan-option-serialize");
        page.Find("label.ms-plan-timeout-label").GetAttribute("for").Should().Be("ms-plan-timeout");
        page.Find("label.ms-plan-timeout-label").TextContent.Should().Be("Timeout");
        page.Find("#ms-plan-timeout").GetAttribute("aria-label").Should().Be("Statement timeout for this run, in seconds", "the name is the whole phrase, and it holds the visible word");
        page.Find(".ms-plan-timeout-unit").TextContent.Should().Be("s");
        page.Find("#ms-plan-timeout").Should().NotBeNull();
    }

    [Fact]
    public async Task The_bar_has_one_primary_button_whose_label_follows_the_mode_and_cancel_is_neutral_while_it_runs()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        context.SqlConsole.PlanGate = new TaskCompletionSource();
        context.SqlConsole.NextPlan = Ran();

        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        page.FindAll(".ms-plan-workbench .ms-btn-primary").Should().ContainSingle("one primary button per view");
        page.Find(".ms-workbench-actions .ms-btn-primary").TextContent.Trim().Should().Be("Explain");

        await page.FindAll("input[name=ms-plan-mode]")[1].ChangeAsync(true);
        page.Find(".ms-workbench-actions .ms-btn-primary").TextContent.Trim().Should().Be("Explain analyze");

        await page.Find("#ms-plan-sql").ChangeAsync("select 1");
        Task running = page.InvokeAsync(() => page.Find(".ms-query-run").Click());

        page.WaitForAssertion(() => page.Find(".ms-workbench-actions .ms-query-cancel").GetAttribute("title").Should().Be("Cancel (Esc)"), Wait);
        page.Find(".ms-query-cancel").ClassList.Should().NotContain("ms-btn-danger").And.NotContain("ms-btn-primary");
        page.FindAll(".ms-workbench-actions .ms-query-run").Should().BeEmpty();
        page.Find(".ms-workbench-status .ms-query-running").TextContent.Should().Contain("Running…");

        // UX3-POLISH: the timeout's cell is the same one while the statement runs, its box disabled, so the bar does not jump between the two states; the value is what was typed.
        page.Find(".ms-workbench-actions > .ms-plan-timeout #ms-plan-timeout").HasAttribute("disabled").Should().BeTrue("a run in flight has its timeout");
        page.FindAll(".ms-workbench-actions > .ms-plan-timeout").Should().ContainSingle();
        page.Find(".ms-workbench-actions .ms-plan-timeout-label").TextContent.Should().Be("Timeout");
        page.Find(".ms-workbench-actions .ms-plan-timeout-unit").TextContent.Should().Be("s");

        context.SqlConsole.PlanGate.SetResult();
        await running;
        page.WaitForAssertion(() => page.Find("#ms-plan-timeout").HasAttribute("disabled").Should().BeFalse("the box is free again once the run is over"), Wait);
    }

    [Fact]
    public async Task The_lead_is_the_headers_about_word_for_word_and_it_is_closed()
    {
        await using PostgresComponentContext context = await ReadyAsync();

        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        IElement about = page.Find(".ms-about");
        about.HasAttribute("hidden").Should().BeTrue("the About is closed until the visitor asks for it");
        page.Find(".ms-about-toggle").GetAttribute("aria-expanded").Should().Be("false");
        page.Find(".ms-about-toggle").GetAttribute("data-ms-toggle").Should().Be("about:postgres/plan");
        about.QuerySelector(".ms-plan-page-lead")!.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Should().Equal(
            """
            Write a statement and see how Postgres plans it - as a tree, as a table of every node, with where the time went and what to
            change. Explain plans it and runs nothing; Explain analyze runs it, in the same read-only transaction and under the same
            statement timeout as the SQL console, and rolls back. Or paste a plan Postgres printed elsewhere, as JSON or as text.
            """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        page.FindAll(".ms-page-header ~ .ms-plan-page-lead, .ms-plan-page > .ms-plan-page-lead").Should().BeEmpty("the lead is not standing text any more");
    }

    [Fact]
    public async Task The_note_and_the_timeouts_sentence_are_hints_word_for_word_and_the_note_has_a_read_only_name()
    {
        await using PostgresComponentContext context = await ReadyAsync();

        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        IElement noteButton = page.Find(".ms-workbench-status .ms-hint-button-text");
        noteButton.GetAttribute("aria-label").Should().Be("About the read-only transaction").And.Contain(noteButton.QuerySelector(".ms-hint-text")!.TextContent, "WCAG 2.5.3: the name holds the visible text");
        noteButton.QuerySelector(".ms-hint-text")!.TextContent.Should().Be("read-only");
        string note = noteButton.ParentElement!.QuerySelector(".ms-hint-popover")!.TextContent;
        string.Join(' ', note.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Should().Be(
            "One statement, inside BEGIN; SET TRANSACTION READ ONLY with a statement timeout, always rolled back: a write is refused, and Explain analyze "
            + "of one is never run. The statement is sent as typed, behind the EXPLAIN that asks for its plan, and every run is audited as a SQL console run.");

        IElement timeoutButton = page.Find(".ms-plan-timeout .ms-hint-button");
        timeoutButton.GetAttribute("aria-label").Should().Be("About the timeout");
        timeoutButton.QuerySelector(".ms-hint-text").Should().BeNull("an icon-only hint");
        string.Join(' ', timeoutButton.ParentElement!.QuerySelector(".ms-hint-popover")!.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Should().Be(
            "At most the host's own, 30 s: a larger number is held to it. Empty is the host's.");

        // The box is still described by its note: it names the hint's panel, which exists, is that panel and holds the sentence.
        string describedBy = page.Find("#ms-plan-timeout").GetAttribute("aria-describedby")!;
        describedBy.Should().Be("ms-plan-timeout-note");
        IElement panel = page.Find("#" + describedBy);
        panel.ClassList.Should().Contain("ms-hint-popover");
        panel.Id.Should().Be(timeoutButton.GetAttribute("popovertarget"));
        panel.TextContent.Should().Contain("At most the host's own, 30 s");
    }

    [Fact]
    public async Task The_input_has_two_tabs_the_statement_first_and_a_drawn_pasted_plan_survives_a_tab_switch()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        page.FindAll("[role=tablist] [role=tab]").Select(static x => x.TextContent.Trim()).Should().Equal("Statement", "Paste a plan");
        page.Find("#ms-plan-tab-statement").GetAttribute("aria-selected").Should().Be("true");
        page.Find("#ms-plan-panel-statement").HasAttribute("hidden").Should().BeFalse();
        page.Find("#ms-plan-panel-paste").HasAttribute("hidden").Should().BeTrue("the paste box is hidden, never removed: its text stays while the other tab is open");
        page.Find("#ms-plan-panel-paste").GetAttribute("aria-labelledby").Should().Be("ms-plan-tab-paste");

        await page.Find("#ms-plan-tab-paste").ClickAsync();
        page.Find("#ms-plan-tab-paste").GetAttribute("aria-selected").Should().Be("true");
        page.Find("#ms-plan-panel-paste").HasAttribute("hidden").Should().BeFalse();
        page.Find("#ms-plan-panel-statement").HasAttribute("hidden").Should().BeTrue();
        page.FindAll(".ms-workbench-actions .ms-btn-primary").Should().ContainSingle("on the paste tab the bar's one primary button draws the plan")
            .Which.TextContent.Trim().Should().Be("Draw the plan");
        page.FindAll(".ms-plan-paste-actions").Should().BeEmpty("the box has no row of its own: the workbench's bar is the one between it and the plan");

        await PasteAsync(context, page, PlanFixtures.Get("analyzed-join"));
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);

        await page.Find("#ms-plan-tab-statement").ClickAsync();

        page.Find("#ms-plan-tab-statement").GetAttribute("aria-selected").Should().Be("true");
        page.FindAll(".ms-plan-tree").Should().ContainSingle("a pasted plan that was drawn stays drawn");
        page.Find(".ms-workbench-actions .ms-btn-primary").TextContent.Trim().Should().Be("Explain");
        context.SqlConsole.Plans.Should().BeEmpty();
    }

    [Fact]
    public async Task With_the_console_off_only_the_paste_box_is_the_input_and_no_tablist_is_drawn()
    {
        await using PostgresComponentContext context = await ReadyAsync(runSql: false);

        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        page.FindAll("[role=tablist], [role=tab]").Should().BeEmpty();
        page.FindAll(".ms-workbench-input #ms-plan-paste").Should().ContainSingle();
        page.Find("#ms-plan-panel-paste").HasAttribute("hidden").Should().BeFalse();
        page.Find("#ms-plan-panel-paste").HasAttribute("role").Should().BeFalse("a lone box is not a tab's panel");
        page.FindAll(".ms-workbench-actions .ms-btn").Should().ContainSingle("the bar holds the paste's button and nothing of the console").Which.TextContent.Trim().Should().Be("Draw the plan");
        page.FindAll(".ms-hint").Should().ContainSingle("the one hint on the page is the paste's")
            .Which.ParentElement!.ClassList.Should().Contain("ms-workbench-actions");
        page.FindAll(".ms-plan-paste-actions").Should().BeEmpty("one bar between the box and the plan");
        page.Find(".ms-capability-disabled").TextContent.Trim().Should().Be("Planning a statement is not available here.");
        page.Find(".ms-plan-paste-only").TextContent.Should().Be(PlanPage.PasteOnlyNote);
        page.Find(".ms-about .ms-plan-page-lead").TextContent.Should().Contain("plan Postgres printed");
    }

    [Fact]
    public async Task What_changes_how_the_screen_is_read_stays_visible_without_opening_anything()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        context.SqlConsole.NextPlan = Ran(["MEMORY"]);

        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        // The findings from the text, before any run: a strip under the editor, in the input.
        await page.Find("#ms-plan-sql").ChangeAsync("select id\nfrom orders\nwhere customer_id not in (select id from blocked)");
        IElement lint = page.Find(".ms-workbench-input .ms-plan-lint");
        lint.TextContent.Should().Contain("From the statement text, not the plan");
        lint.QuerySelectorAll(".ms-plan-insight").Should().NotBeEmpty();

        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);

        page.Find(".ms-workbench-status .ms-plan-left-out").TextContent.Should().Contain("Left out on this server (PostgreSQL 16)").And.Contain("MEMORY");
        page.Find(".ms-workbench-status .ms-query-status-text").TextContent.Should().Be("Planned in 12 ms; nothing ran.");

        // The error is the first thing in the result zone, and the editor is described by it.
        context.SqlConsole.NextPlan = PlanRunResult.Refused(new SqlRejection("DisallowedStatement", "The console only runs select.", "delete", 0), 0);
        await page.Find("#ms-plan-sql").ChangeAsync("delete from t");
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());

        page.WaitForAssertion(() => page.Find(".ms-workbench-result").FirstElementChild!.ClassList.Should().Contain("ms-query-error"), Wait);
        string? errorId = page.Find(".ms-workbench-result .ms-query-error").Id;
        errorId.Should().NotBeNullOrEmpty();
        page.Find("#ms-plan-sql").GetAttribute("aria-describedby").Should().Contain(errorId!);
    }

    [Fact]
    public async Task A_paste_error_and_an_unreadable_plan_come_first_in_the_result()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        // The paste tab is open while the paste fails: the error is shown, as the first thing in the result.
        await page.Find("#ms-plan-tab-paste").ClickAsync();
        await PasteAsync(context, page, "[\"not a plan\"]");

        page.WaitForAssertion(() => page.Find(".ms-workbench-result").FirstElementChild!.ClassList.Should().Contain("ms-plan-paste-unreadable"), Wait);
        page.Find("#ms-plan-tab-paste").GetAttribute("aria-selected").Should().Be("true");

        // A statement whose plan cannot be drawn: the alert of that is the first thing in the result (no error, no paste error above it).
        await page.Find("#ms-plan-tab-statement").ClickAsync();
        context.SqlConsole.NextPlan = new PlanRunResult { PlanUnavailable = QueryPlanReader.TooLarge(9_000_000) };
        await page.Find("#ms-plan-sql").ChangeAsync("select 1");
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());

        page.WaitForAssertion(() => page.Find(".ms-workbench-result").FirstElementChild!.ClassList.Should().Contain("ms-plan-unavailable"), Wait);
        page.Find(".ms-workbench-result > .ms-plan-unavailable").TextContent.Should().Contain("9,000,000 characters");
        page.FindAll(".ms-plan-paste-unreadable").Should().BeEmpty("a run forgets the paste error: it was about the other tab");
    }

    [Fact]
    public async Task A_paste_error_does_not_stand_over_the_plan_of_a_statement_that_was_planned_after_it()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        context.SqlConsole.NextPlan = Ran();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        await page.Find("#ms-plan-tab-paste").ClickAsync();
        await PasteAsync(context, page, "[\"not a plan\"]");
        page.WaitForAssertion(() => page.FindAll(".ms-plan-paste-unreadable").Should().ContainSingle(), Wait);

        await page.Find("#ms-plan-tab-statement").ClickAsync();
        await page.Find("#ms-plan-sql").ChangeAsync("select o.id from orders o");
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);

        page.FindAll(".ms-plan-paste-unreadable, [role=alert]").Should().BeEmpty("no alert about the hidden paste box stands above a good plan");
        page.Find(".ms-workbench-result").FirstElementChild!.ClassList.Should().NotContain("ms-plan-paste-unreadable");
    }

    [Fact]
    public async Task The_primary_buttons_title_is_the_modes_sentence_and_the_chord_and_the_radios_titles_are_not()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        page.Find(".ms-workbench-actions .ms-query-run").GetAttribute("title").Should().Be(
            "Plans the statement with EXPLAIN (FORMAT JSON) and draws the plan. Nothing runs. (Ctrl+Enter)");

        await page.FindAll("input[name=ms-plan-mode]")[1].ChangeAsync(true);
        page.Find(".ms-workbench-actions .ms-query-run").GetAttribute("title").Should().EndWith(" (Ctrl+Enter)").And.Contain("Runs the statement under EXPLAIN ANALYZE");
        page.FindAll(".ms-plan-mode").Select(static x => x.GetAttribute("title")).Should().NotContain(static x => x != null && x.Contains("Ctrl+Enter", StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_can_be_pasted_is_a_hint_beside_the_draw_button_with_the_same_text_and_name_with_and_without_the_tabs()
    {
        foreach (bool runSql in new[] { true, false })
        {
            await using PostgresComponentContext context = await ReadyAsync(runSql);
            IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

            if (page.FindAll("#ms-plan-tab-paste").Count > 0)
            {
                await page.Find("#ms-plan-tab-paste").ClickAsync();
            }

            IElement hint = page.Find(".ms-workbench-actions .ms-hint-button");
            hint.GetAttribute("aria-label").Should().Be("What can be pasted");
            hint.QuerySelector(".ms-hint-text")!.TextContent.Should().Be("What can be pasted");
            hint.ParentElement!.PreviousElementSibling!.ClassList.Should().Contain("ms-plan-paste-draw", "the hint stands beside the button it explains");
            string text = string.Join(' ', page.Find(".ms-plan-paste-help").TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            text.Should().Be(
                "What EXPLAIN printed - its default text format, or the JSON of EXPLAIN (FORMAT JSON) - from auto_explain, a log, a SQL client or another server. "
                + "It is drawn from the text alone: nothing is sent to the database and nothing is audited, so the database's own facts - its statistics, indexes and "
                + "settings - are not available for it. At most 2,000 nodes, 200 levels and 4 MB are read.");
            page.FindAll("p.ms-plan-paste-help").Should().BeEmpty("it is not standing text any more");

            // The box is still described by its note: aria-describedby names the hint's panel, which exists and holds the help text.
            string describedBy = page.Find("#ms-plan-paste").GetAttribute("aria-describedby")!;
            describedBy.Should().Be("ms-plan-paste-note");
            IElement panel = page.Find("#" + describedBy);
            panel.ClassList.Should().Contain("ms-hint-popover");
            panel.Id.Should().Be(hint.GetAttribute("popovertarget"));
            panel.TextContent.Should().Contain("nothing is sent to the database");
        }
    }

    [Fact]
    public async Task With_no_database_selected_the_empty_state_stands_over_a_paste_only_workbench()
    {
        await using PostgresComponentContext context = new PostgresComponentContext().WithAllCapabilities();
        context.Options.SourceAuthorizationPolicy = "source-policy";
        context.AuthorizationService.Allow(static _ => false);
        await context.ReadyAsync();
        context.State.ActiveScope.Should().BeNull("every source is refused, so there is no database to plan against");

        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        page.WaitForAssertion(() => page.Find(".ms-empty-title").TextContent.Should().Be("No database selected"), Wait);
        page.Find(".ms-empty-description").TextContent.Should().Be("Pick a database in the header to plan a statement against it.");
        page.FindAll("[role=tablist], [role=tab], #ms-plan-sql, .ms-plan-modes, .ms-plan-options, .ms-plan-timeout, .ms-query-run, .ms-write-refusal, .ms-capability-disabled").Should().BeEmpty();
        page.FindAll(".ms-workbench-input #ms-plan-paste").Should().ContainSingle("pasting reads nothing, so the box is offered");
        page.Find("#ms-plan-panel-paste").HasAttribute("hidden").Should().BeFalse();
        page.Find(".ms-plan-paste-draw").HasAttribute("disabled").Should().BeFalse();
        page.FindAll(".ms-workbench-status .ms-hint").Should().BeEmpty("the read-only note is the console's");

        // And what is pasted is drawn.
        await PasteAsync(context, page, PlanFixtures.Get("analyzed-join"));
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);
        context.SqlConsole.Plans.Should().BeEmpty("a pasted plan reads nothing and asks the console for nothing");
    }

    [Fact]
    public async Task Before_and_After_are_the_bars_tools()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        context.SqlConsole.NextPlan = Ran();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        page.FindAll(".ms-plan-pin").Should().BeEmpty();

        await page.Find("#ms-plan-sql").ChangeAsync("select 1");
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());
        page.WaitForAssertion(() => page.FindAll(".ms-workbench-tools .ms-plan-pin .ms-plan-keep").Should().ContainSingle(), Wait);
        page.Find(".ms-plan-keep").ClassList.Should().NotContain("ms-btn-primary");
    }

    /// <summary>The bar's primary button is wired to the editor's click method, which reads the box from the browser first (jzpn).</summary>
    [Fact]
    public async Task The_bars_primary_button_plans_the_text_the_box_holds_and_not_the_copy_the_server_held()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();
        context.JSInterop.Setup<string?>("martenStudio.query.readValue", _ => true).SetResult("select 11");
        await page.Find("#ms-plan-sql").ChangeAsync("select 22");

        await page.InvokeAsync(() => page.Find(".ms-workbench-actions .ms-query-run").Click());

        page.WaitForAssertion(() => context.SqlConsole.Plans.Should().ContainSingle(), Wait);
        context.SqlConsole.Plans[0].Request.Statement.Should().Be("select 11");
    }

    /// <summary>
    /// Ctrl+S in the Plan page's box reaches the editor's save callback, which the page does not give: the chord does nothing, whatever
    /// the editor's old <c>ShowSave</c> said (nothing ever read it).
    /// </summary>
    [Fact]
    public async Task Ctrl_S_in_the_statement_box_does_nothing_because_the_page_offers_no_save()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();
        await page.Find("#ms-plan-sql").ChangeAsync("select 22");
        QueryEditor editor = page.FindComponent<QueryEditor>().Instance;

        await page.InvokeAsync(() => editor.SaveAsync("select 33"));

        context.SqlConsole.Plans.Should().BeEmpty("saving is not planning");
        context.SqlConsole.Runs.Should().BeEmpty();
        page.Find("#ms-plan-sql").GetAttribute("value").Should().Be("select 33", "the chord only takes the live text");
        page.FindAll(".ms-query-save, #ms-query-save-name").Should().BeEmpty("the page has no Save");
    }

    // ---- UX3-PLAN-VIEW: the bar says whether the statement ran, once --------------------------------------------------------

    [Fact]
    public async Task A_plain_EXPLAIN_is_said_to_have_run_nothing_by_the_bar_alone_and_the_heading_holds_its_options()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        context.SqlConsole.NextPlan = Ran();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        await page.Find("#ms-plan-sql").ChangeAsync("select 1");
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);

        page.Find(".ms-workbench-status .ms-query-status-text").TextContent.Should().Be("Planned in 12 ms; nothing ran.");
        page.FindAll(".ms-plan-caption").Should().NotContain(static x => x.TextContent.Contains("Nothing ran", StringComparison.Ordinal), "the bar says it, once");
        page.Find(".ms-plan-summary .ms-plan-summary-item").TextContent.Should().Be("EXPLAIN (ANALYZE, BUFFERS)");
    }

    [Fact]
    public async Task Explain_analyze_is_said_to_have_run_and_rolled_back_by_the_bar_alone()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        context.SqlConsole.NextPlan = Ran();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        await page.FindAll("input[name=ms-plan-mode]")[1].ChangeAsync(true);
        await page.Find("#ms-plan-sql").ChangeAsync("select 1");
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);

        page.Find(".ms-workbench-status .ms-query-status-text").TextContent.Should().Be("Ran under EXPLAIN ANALYZE in 12 ms, and rolled back.");
        page.FindAll(".ms-plan-caption").Should().NotContain(static x => x.TextContent.Contains("Ran under", StringComparison.Ordinal), "the bar says it, once");
    }

    [Fact]
    public async Task A_generic_plan_keeps_its_caption_because_it_says_more_than_the_bar_does()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        context.SqlConsole.NextPlan = Ran();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        await page.Find("#ms-plan-sql").ChangeAsync("select * from t where id = $1");
        await page.FindAll("input[name=ms-plan-mode]")[2].ChangeAsync(true);
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);

        page.Find(".ms-workbench-status .ms-query-status-text").TextContent.Should().Be("Planned generically in 12 ms; nothing ran.");
        page.FindAll(".ms-plan-caption").Should().Contain(static x => x.TextContent.Contains("force_generic_plan", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_pasted_plans_caption_is_drawn_as_it_was()
    {
        await using PostgresComponentContext context = await ReadyAsync(runSql: false);
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        await PasteAsync(context, page, PlanFixtures.Get("analyzed-join"));
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);

        page.Find(".ms-plan-caption").TextContent.Should().Be(PlanPage.PastedCaption);
    }

    // ---- UX3-PLAN-VIEW (2/2): the paste tab has one bar ---------------------------------------------------------------------

    [Fact]
    public async Task On_each_tab_the_bars_actions_hold_that_tabs_one_primary_button_and_the_paste_tab_adds_its_hint()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        // The statement tab: Explain, and no paste hint.
        page.FindAll(".ms-workbench-actions .ms-btn-primary").Should().ContainSingle().Which.TextContent.Trim().Should().Be("Explain");
        page.FindAll(".ms-workbench-actions > .ms-hint, .ms-plan-paste-draw").Should().BeEmpty("the hint of the timeout is the timeout's, inside its own cell");

        // The paste tab: Draw the plan and "What can be pasted", the same bar, and no row of the box's own.
        await page.Find("#ms-plan-tab-paste").ClickAsync();
        page.FindAll(".ms-workbench-actions .ms-btn-primary").Should().ContainSingle().Which.TextContent.Trim().Should().Be("Draw the plan");
        page.FindAll(".ms-workbench-actions .ms-hint-button").Should().ContainSingle().Which.GetAttribute("aria-label").Should().Be("What can be pasted");
        page.FindAll(".ms-query-run, .ms-plan-paste-actions").Should().BeEmpty();
        page.Find(".ms-workbench-input #ms-plan-paste").Should().NotBeNull();
        page.Find("#ms-plan-panel-paste").QuerySelectorAll(".ms-btn, .ms-hint, button").Should().BeEmpty("the box is the box alone: its button and its hint are the bar's");
    }

    [Fact]
    public async Task The_paste_tabs_status_says_the_paste_and_never_the_read_only_chip_or_the_options_left_out()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        context.SqlConsole.NextPlan = Ran(["MEMORY"]);
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        // A statement was planned: its status, its left-out options and the read-only note are the statement tab's.
        await page.Find("#ms-plan-sql").ChangeAsync("select 1");
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);
        page.FindAll(".ms-workbench-status .ms-hint-button-text").Should().ContainSingle();

        page.FindAll(".ms-plan-caption").Should().NotContain(static x => x.TextContent.Contains("Nothing ran", StringComparison.Ordinal), "the bar says it, so the plan does not");

        await page.Find("#ms-plan-tab-paste").ClickAsync();
        page.FindAll(".ms-workbench-status .ms-hint, .ms-workbench-status .ms-plan-left-out").Should().BeEmpty("a pasted plan touches no database");
        page.Find(".ms-workbench-status .ms-query-status-text").TextContent.Trim().Should().BeEmpty("nothing is pasted yet");

        // ... and with the bar speaking of the paste, the statement's plan on screen says itself that nothing ran (D32: it is never lost).
        page.FindAll(".ms-plan-caption").Should().Contain(static x => x.TextContent.Contains("Nothing ran", StringComparison.Ordinal));

        await PasteAsync(context, page, PlanFixtures.Get("analyzed-join"));
        page.WaitForAssertion(() => page.Find(".ms-workbench-status .ms-query-status-text").TextContent.Should().Be("Drawn from its text alone."), Wait);
        page.FindAll(".ms-workbench-status .ms-hint, .ms-workbench-status .ms-plan-left-out").Should().BeEmpty();

        // Back on the statement tab: its own bar again, with the chip.
        await page.Find("#ms-plan-tab-statement").ClickAsync();
        page.FindAll(".ms-workbench-status .ms-hint-button-text").Should().ContainSingle();
    }

    [Fact]
    public async Task An_unreadable_paste_is_the_first_thing_in_the_result_and_the_box_is_invalid_and_described_by_it_until_the_next_edit()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();
        await page.Find("#ms-plan-tab-paste").ClickAsync();

        page.Find("#ms-plan-paste").HasAttribute("aria-invalid").Should().BeFalse();
        page.Find("#ms-plan-paste").GetAttribute("aria-describedby").Should().Be("ms-plan-paste-note");

        await PasteAsync(context, page, "[\"not a plan\"]");
        page.WaitForAssertion(() => page.Find(".ms-workbench-result").FirstElementChild!.ClassList.Should().Contain("ms-plan-paste-unreadable"), Wait);

        IElement alert = page.Find(".ms-workbench-result > .ms-plan-paste-unreadable");
        alert.GetAttribute("role").Should().Be("alert");
        alert.TextContent.Should().StartWith(PlanPage.PasteUnreadable);
        IElement box = page.Find("#ms-plan-paste");
        box.GetAttribute("aria-invalid").Should().Be("true");
        box.GetAttribute("aria-describedby").Should().Be("ms-plan-paste-note " + alert.Id, "the note stays, and the alert joins it in the same attribute");

        // The next edit (the browser says so, with no text) takes the alert and the marks away.
        await page.InvokeAsync(() => page.FindComponent<PlanPaste>().Instance.Edited());
        page.FindAll(".ms-plan-paste-unreadable").Should().BeEmpty();
        page.Find("#ms-plan-paste").HasAttribute("aria-invalid").Should().BeFalse();
        page.Find("#ms-plan-paste").GetAttribute("aria-describedby").Should().Be("ms-plan-paste-note");
    }

    [Fact]
    public async Task Nothing_to_draw_is_refused_in_the_result_zone_like_an_unreadable_plan_and_the_box_is_marked()
    {
        await using PostgresComponentContext context = await ReadyAsync(runSql: false);
        JSRuntimeInvocationHandler<int> sending = context.JSInterop.Setup<int>("martenStudio.query.sendInChunks", static _ => true);
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        page.Find(".ms-plan-paste-draw").Click();
        sending.SetResult(0);

        page.WaitForAssertion(() => page.Find(".ms-workbench-result").FirstElementChild!.TextContent.Should().Contain("nothing to draw"), Wait);
        page.Find("#ms-plan-paste").GetAttribute("aria-invalid").Should().Be("true");
        page.FindAll(".ms-plan-paste-actions, .ms-plan-paste-section > .ms-alert").Should().BeEmpty("the box draws no alert of its own");
    }

    [Fact]
    public async Task Ctrl_Enter_in_the_box_draws_as_the_button_does_and_the_button_reads_while_it_does()
    {
        await using PostgresComponentContext context = await ReadyAsync(runSql: false);
        JSRuntimeInvocationHandler<int> sending = context.JSInterop.Setup<int>("martenStudio.query.sendInChunks", static _ => true);
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();
        PlanPaste paste = page.FindComponent<PlanPaste>().Instance;

        Task drawing = page.InvokeAsync(() => paste.DrawRequested());

        page.WaitForAssertion(() => page.Find(".ms-plan-paste-draw").TextContent.Trim().Should().Be("Reading…"), Wait);
        page.Find(".ms-plan-paste-draw").HasAttribute("disabled").Should().BeTrue();

        await page.InvokeAsync(() => paste.BeginPaste());
        await page.InvokeAsync(() => paste.PasteChunk(PlanFixtures.Get("analyzed-join")));
        sending.SetResult(PlanFixtures.Get("analyzed-join").Length);
        await drawing;

        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);
        page.Find(".ms-plan-paste-draw").TextContent.Trim().Should().Be("Draw the plan");
        context.JSInterop.Invocations["martenStudio.query.enhancePasteBox"].Should().ContainSingle("the browser is asked to carry Ctrl+Enter and the edit signal to the box");
    }

    [Fact]
    public async Task Keep_as_Before_says_what_it_does_in_its_title_which_is_its_description()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        context.SqlConsole.NextPlan = Ran();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        await page.Find("#ms-plan-sql").ChangeAsync("select 1");
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());
        page.WaitForAssertion(() => page.FindAll(".ms-plan-keep").Should().ContainSingle(), Wait);

        IElement keep = page.Find(".ms-plan-keep");
        keep.TextContent.Trim().Should().Be("Keep as Before", "the name is its text");
        keep.GetAttribute("title").Should().Be("Keeps this plan as Before; the next plan this page runs or is given becomes After, and the two are compared", "the title is its accessible description");
    }

    [Fact]
    public async Task A_pasted_plan_can_be_kept_as_Before_and_compared_with_a_statements_plan_in_the_one_result_zone()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        context.SqlConsole.NextPlan = Ran();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        await page.Find("#ms-plan-tab-paste").ClickAsync();
        await PasteAsync(context, page, PlanFixtures.Get("analyzed-join"));
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);
        await page.Find(".ms-plan-keep").ClickAsync();

        await page.Find("#ms-plan-tab-statement").ClickAsync();
        await page.Find("#ms-plan-sql").ChangeAsync("select 1");
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());

        page.WaitForAssertion(() => page.FindAll(".ms-plan-compare").Should().ContainSingle("the statement's plan is After, the pasted one Before"), Wait);
        page.FindAll(".ms-workbench-result").Should().ContainSingle("one result zone for both tabs");
    }

    // ---- UX3-PLAN-VIEW fixes: "it ran" is never lost -----------------------------------------------------------------------

    [Fact]
    public async Task An_analyzed_plan_says_that_it_ran_itself_whenever_the_bar_is_not_saying_it()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        context.SqlConsole.NextPlan = Ran();
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        await page.FindAll("input[name=ms-plan-mode]")[1].ChangeAsync(true);
        await page.Find("#ms-plan-sql").ChangeAsync("select 1");
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle(), Wait);

        // The bar says it: the plan does not.
        page.Find(".ms-workbench-status .ms-query-status-text").TextContent.Should().Be("Ran under EXPLAIN ANALYZE in 12 ms, and rolled back.");
        page.FindAll(".ms-plan-caption").Should().NotContain(static x => x.TextContent.Contains("Ran under", StringComparison.Ordinal));

        // On the paste tab the bar speaks of the paste: the analyzed plan on screen says that it ran, and that it was rolled back.
        await page.Find("#ms-plan-tab-paste").ClickAsync();
        page.Find(".ms-workbench-status .ms-query-status-text").TextContent.Trim().Should().BeEmpty();
        page.FindAll(".ms-plan-caption").Should().Contain(static x => x.TextContent.Contains("Ran under EXPLAIN (ANALYZE, BUFFERS)", StringComparison.Ordinal)
            && x.TextContent.Contains("rolled back", StringComparison.Ordinal));

        // Back on the statement tab the bar says it again, and the caption goes.
        await page.Find("#ms-plan-tab-statement").ClickAsync();
        page.FindAll(".ms-plan-caption").Should().NotContain(static x => x.TextContent.Contains("Ran under", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_settings_what_if_that_is_refused_leaves_the_plan_before_it_saying_that_nothing_ran()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        PlanRunResult first = Ran();
        context.SqlConsole.NextPlan = new PlanRunResult
        {
            PlanJson = first.PlanJson,
            Duration = first.Duration,
            Options = "verbose, format json",
            ServerMajor = 17,
            SettingOffers = [new("work_mem", "4096", "kB", "integer", "64", "2147483647")],
        };
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        await page.Find("#ms-plan-sql").ChangeAsync("select 1");
        await page.InvokeAsync(() => page.Find(".ms-query-run").Click());
        page.WaitForAssertion(() => page.FindAll(".ms-plan-whatif-settings").Should().ContainSingle(), Wait);
        page.FindAll(".ms-plan-caption").Should().NotContain(static x => x.TextContent.Contains("Nothing ran", StringComparison.Ordinal), "the bar says it");

        // The what-if is refused: the bar now holds the refusal, not that plan's sentence, so the plan on screen says it itself.
        context.SqlConsole.NextPlan = PlanRunResult.Refused(new SqlRejection("DisallowedStatement", "Refused for the test.", "select", 0), 0);
        await page.FindAll(".ms-plan-whatif-setting-pick input")[0].ChangeAsync(true);
        await page.Find("#ms-plan-setting-work_mem").ChangeAsync("64MB");
        await page.InvokeAsync(() => page.Find(".ms-plan-whatif-settings-run").Click());

        page.WaitForAssertion(() => page.Find(".ms-workbench-result").FirstElementChild!.ClassList.Should().Contain("ms-query-error"), Wait);
        page.FindAll(".ms-plan-tree").Should().ContainSingle("the plan before it is still drawn");
        page.FindAll(".ms-plan-caption").Should().Contain(static x => x.TextContent.Contains("Planned with EXPLAIN (VERBOSE). Nothing ran.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_pasted_run_that_throws_does_not_leave_the_draw_button_reading()
    {
        await using PostgresComponentContext context = await ReadyAsync(runSql: false);
        JSRuntimeInvocationHandler<int> sending = context.JSInterop.Setup<int>("martenStudio.query.sendInChunks", static _ => true);
        IRenderedComponent<PlanPage> page = context.Render<PlanPage>();

        Task drawing = page.InvokeAsync(() => page.FindComponent<PlanPaste>().Instance.DrawAsync());
        page.WaitForAssertion(() => page.Find(".ms-plan-paste-draw").TextContent.Trim().Should().Be("Reading…"), Wait);

        sending.SetException(new NotSupportedException("not an interop failure"));
        Func<Task> draw = () => drawing;
        await draw.Should().ThrowAsync<NotSupportedException>();

        page.WaitForAssertion(() => page.Find(".ms-plan-paste-draw").TextContent.Trim().Should().Be("Draw the plan"), Wait);
        page.Find(".ms-plan-paste-draw").HasAttribute("disabled").Should().BeFalse("the busy flag is released whatever was thrown");
    }
}
