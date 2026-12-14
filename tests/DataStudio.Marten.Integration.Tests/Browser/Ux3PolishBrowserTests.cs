using System.Text.Json;

using Microsoft.Playwright;
using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// UX3-POLISH (D55), in a real browser against the sample host: the pages' leftovers. Exact pixels are recorded, in the same measurement file the page-anatomy tests write, and only what holds in any font is asserted
/// (CI runs Linux, whose fallback fonts are wider). Waits are on a condition, never a delay.
/// </summary>
[Collection(BrowserSuite.Name)]
public class Ux3PolishBrowserTests(BrowserSuiteFixture fixture)
{
    private const string Statement = "select id, data ->> 'Email' as email from studio_sample.mt_doc_customer order by 2";

    private static readonly int[] PlanWidths = [1440, 390];

    private static readonly PageWaitForFunctionOptions Wait = new() { Timeout = 30_000 };

    private static readonly string MeasurementsPath = Path.Combine(AppContext.BaseDirectory, "browser-measurements", "page-anatomy.txt");

    private static void Record(string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MeasurementsPath)!);
        File.AppendAllText(MeasurementsPath, line + Environment.NewLine);
    }

    private const string EditorMetrics =
        """
        () => {
            const box = document.querySelector('#ms-query-sql');
            const style = getComputedStyle(box);
            const line = parseFloat(style.lineHeight);
            const padding = parseFloat(style.paddingTop) + parseFloat(style.paddingBottom);
            return {
                height: box.getBoundingClientRect().height,
                line,
                padding,
                overflows: box.scrollHeight > box.clientHeight + 1,
                barTop: document.querySelector('.ms-query-workbench .ms-workbench-bar').getBoundingClientRect().top,
                sizesToContent: typeof CSS !== 'undefined' && CSS.supports('field-sizing', 'content'),
            };
        }
        """;

    /// <summary>
    /// Item 1: the SQL editor is two rows (it was six, 135 px) for a short statement and grows with its text to twelve rows, then scrolls inside itself; a keystroke that adds no line
    /// moves nothing under it, and a line that is added moves the bar by exactly that line.
    /// </summary>
    [BrowserFact]
    public async Task The_sql_editor_is_two_rows_for_a_short_statement_grows_with_its_text_to_a_cap_and_a_keystroke_moves_nothing()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "polish-sql-editor-grows", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql&sql=" + Uri.EscapeDataString(Statement)));
            ILocator editor = page.Locator("#ms-query-sql");
            await editor.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-query-workbench .ms-workbench-bar') !== null", null, Wait);

            JsonElement one = await page.EvaluateAsync<JsonElement>(EditorMetrics);
            double line = one.GetProperty("line").GetDouble();
            double padding = one.GetProperty("padding").GetDouble();
            double oneHeight = one.GetProperty("height").GetDouble();
            Record($"sql editor, one line: {oneHeight:0.#} px (was 135), line {line:0.#}, padding {padding:0.#}, sizes to content {one.GetProperty("sizesToContent").GetBoolean()}");

            oneHeight.Should().BeLessThanOrEqualTo(2 * line + padding + 2, "a short statement is two rows, however wide the font");
            oneHeight.Should().BeGreaterThanOrEqualTo(2 * line + padding - 2, "two rows is the floor");

            // A keystroke that adds no line moves nothing under the editor.
            double barBefore = one.GetProperty("barTop").GetDouble();
            await editor.PressAsync("Control+End");
            await editor.PressSequentiallyAsync(" ");
            await page.WaitForFunctionAsync("() => document.querySelector('#ms-query-sql').value.endsWith(' ')", null, Wait);
            JsonElement typed = await page.EvaluateAsync<JsonElement>(EditorMetrics);
            typed.GetProperty("barTop").GetDouble().Should().Be(barBefore, "a keystroke that adds no line moves the bar under the editor by nothing");
            typed.GetProperty("height").GetDouble().Should().Be(oneHeight);

            // Five lines: the box is as tall as its text.
            await editor.FillAsync(string.Join('\n', Enumerable.Range(1, 5).Select(static i => "-- line " + i)));
            await page.WaitForFunctionAsync("(min) => document.querySelector('#ms-query-sql').getBoundingClientRect().height > min", oneHeight + 1, Wait);
            JsonElement five = await page.EvaluateAsync<JsonElement>(EditorMetrics);
            Record($"sql editor, five lines: {five.GetProperty("height").GetDouble():0.#} px, the bar moved {five.GetProperty("barTop").GetDouble() - barBefore:0.#} px");
            five.GetProperty("height").GetDouble().Should().BeGreaterThanOrEqualTo(5 * line + padding - 2).And.BeLessThanOrEqualTo(5 * line + padding + 2);
            five.GetProperty("overflows").GetBoolean().Should().BeFalse("five lines show whole");

            // The cap: thirty lines are twelve rows, and the rest scrolls inside the box.
            await editor.FillAsync(string.Join('\n', Enumerable.Range(1, 30).Select(static i => "-- line " + i)));
            await page.WaitForFunctionAsync("(min) => document.querySelector('#ms-query-sql').getBoundingClientRect().height > min", five.GetProperty("height").GetDouble() + 1, Wait);
            JsonElement thirty = await page.EvaluateAsync<JsonElement>(EditorMetrics);
            Record($"sql editor, thirty lines: {thirty.GetProperty("height").GetDouble():0.#} px (cap: twelve rows), scrolls inside itself {thirty.GetProperty("overflows").GetBoolean()}");
            thirty.GetProperty("height").GetDouble().Should().BeLessThanOrEqualTo(12 * line + padding + 2, "the cap is twelve rows");
            thirty.GetProperty("height").GetDouble().Should().BeGreaterThanOrEqualTo(12 * line + padding - 2);
            thirty.GetProperty("overflows").GetBoolean().Should().BeTrue("past the cap the text scrolls inside the box");

            await studio.AssertNoSidewaysScrollAsync("the SQL editor grown to its cap");
            studio.AssertClean("the SQL editor growing with its text");
        });
    }

    private const string OutcomeMetrics =
        """
        (statement) => {
            const probe = value => { const e = document.createElement('div'); e.style.backgroundColor = value; document.body.appendChild(e); const c = getComputedStyle(e).backgroundColor; e.remove(); return c; };
            const alert = document.querySelector('.ms-query-outcome');
            const style = getComputedStyle(alert);
            const excerpt = alert.querySelector('.ms-query-caret');
            const message = alert.querySelector('.ms-query-outcome-message');
            const text = alert.innerText.replace(/\s+/g, ' ');
            return {
                background: style.backgroundColor,
                surface: probe('var(--ms-color-surface)'),
                dangerFill: probe('var(--ms-color-danger-bg)'),
                leftWidth: style.borderLeftWidth,
                leftColour: style.borderLeftColor,
                danger: probe('var(--ms-color-danger)'),
                messageColour: getComputedStyle(message).color,
                text: probe('var(--ms-color-text)'),
                statementOccurrences: text.split(statement).length - 1,
                message: message.textContent.trim(),
                hasExcerpt: excerpt !== null,
                role: alert.getAttribute('role'),
                height: alert.getBoundingClientRect().height,
            };
        }
        """;

    private static void AssertLightNotice(JsonElement m)
    {
        m.GetProperty("background").GetString().Should().Be(m.GetProperty("surface").GetString(), "an error of the visitor's own action is the surface, not a fill");
        m.GetProperty("background").GetString().Should().NotBe(m.GetProperty("dangerFill").GetString());
        m.GetProperty("leftWidth").GetString().Should().Be("3px");
        m.GetProperty("leftColour").GetString().Should().Be(m.GetProperty("danger").GetString(), "the danger tone is the edge only");
        m.GetProperty("messageColour").GetString().Should().Be(m.GetProperty("text").GetString(), "the message is in the text colour");
        m.GetProperty("message").GetString().Should().NotBeNullOrWhiteSpace("every word that says why stays");
        m.GetProperty("role").GetString().Should().Be("alert");
    }

    /// <summary>
    /// Item 2: every error of the query alert is a light notice: the surface and a danger edge, not the danger fill. A statement the guard refuses at its first column has no excerpt (it would only
    /// repeat the editor's first line); an error further in has one, and the statement is said exactly once, beside the caret.
    /// </summary>
    [BrowserFact]
    public async Task An_error_of_the_query_alert_is_a_light_notice_and_its_excerpt_is_drawn_only_past_the_start_of_the_line()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "polish-sql-refusal", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql"));

            // The guard refuses a statement that starts with delete, at its first character: no excerpt.
            const string Refused = "delete from studio_sample.mt_doc_customer";
            await page.Locator("#ms-query-sql").FillAsync(Refused);
            await page.Locator(".ms-query-run").First.ClickAsync();
            await page.Locator(".ms-query-outcome").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            JsonElement guard = await page.EvaluateAsync<JsonElement>(OutcomeMetrics, Refused);
            Record($"sql error, the guard's refusal at column 0: {guard.GetProperty("height").GetDouble():0.#} px tall, excerpt {guard.GetProperty("hasExcerpt").GetBoolean()}, message \"{guard.GetProperty("message").GetString()}\"");
            AssertLightNotice(guard);
            guard.GetProperty("hasExcerpt").GetBoolean().Should().BeFalse("at column 0 the excerpt would only repeat the editor's first line");
            guard.GetProperty("statementOccurrences").GetInt32().Should().Be(0);

            // Postgres rejects a column that is not there, further in: the excerpt is drawn, and the statement is said exactly once.
            const string Rejected = "select nope from studio_sample.mt_doc_customer";
            await page.Locator("#ms-query-sql").FillAsync(Rejected);
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-query-outcome') === null", null, Wait);
            await page.Locator(".ms-query-run").First.ClickAsync();
            await page.Locator(".ms-query-outcome").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            JsonElement rejected = await page.EvaluateAsync<JsonElement>(OutcomeMetrics, Rejected);
            Record($"sql error, Postgres's at column 7: {rejected.GetProperty("height").GetDouble():0.#} px tall, excerpt {rejected.GetProperty("hasExcerpt").GetBoolean()}, message \"{rejected.GetProperty("message").GetString()}\"");
            AssertLightNotice(rejected);
            rejected.GetProperty("hasExcerpt").GetBoolean().Should().BeTrue("the caret is past the start of its line");
            rejected.GetProperty("statementOccurrences").GetInt32().Should().Be(1, "the statement is said once, in the excerpt beside the caret");

            studio.AssertClean("errors of the query alert in the SQL console");
        });
    }

    /// <summary>
    /// Item 1, where the browser cannot size a box to its text: the script fallback does it. An init script makes <c>CSS.supports('field-sizing', ...)</c> false and the box is given
    /// <c>field-sizing: fixed</c> inline, which is a browser without the property; the editor still grows with its text and caps at twelve rows.
    /// </summary>
    [BrowserFact]
    public async Task The_script_fallback_grows_the_editor_and_caps_it_where_the_browser_does_not_size_to_content()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "polish-sql-editor-fallback", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.AddInitScriptAsync(
                """
                (() => {
                    const supports = CSS.supports.bind(CSS);
                    CSS.supports = (...args) => args.join(' ').includes('field-sizing') ? false : supports(...args);
                })();
                """);
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql&sql=" + Uri.EscapeDataString(Statement)));
            ILocator editor = page.Locator("#ms-query-sql");
            await editor.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => document.querySelector('#ms-query-sql').dataset.msQueryEnhanced === 'true'", null, Wait);
            await page.EvaluateAsync("() => { document.querySelector('#ms-query-sql').style.setProperty('field-sizing', 'fixed'); }");

            JsonElement one = await page.EvaluateAsync<JsonElement>(EditorMetrics);
            one.GetProperty("sizesToContent").GetBoolean().Should().BeFalse("the page is the browser that cannot");
            double line = one.GetProperty("line").GetDouble();
            double padding = one.GetProperty("padding").GetDouble();
            double oneHeight = one.GetProperty("height").GetDouble();
            Record($"sql editor, script fallback, one line: {oneHeight:0.#} px");
            oneHeight.Should().BeLessThanOrEqualTo(2 * line + padding + 2);

            await editor.FillAsync(string.Join('\n', Enumerable.Range(1, 5).Select(static i => "-- line " + i)));
            await page.WaitForFunctionAsync("(min) => document.querySelector('#ms-query-sql').getBoundingClientRect().height > min", oneHeight + 1, Wait);
            JsonElement five = await page.EvaluateAsync<JsonElement>(EditorMetrics);
            Record($"sql editor, script fallback, five lines: {five.GetProperty("height").GetDouble():0.#} px");
            five.GetProperty("height").GetDouble().Should().BeGreaterThanOrEqualTo(5 * line + padding - 2).And.BeLessThanOrEqualTo(5 * line + padding + 2);

            await editor.FillAsync(string.Join('\n', Enumerable.Range(1, 30).Select(static i => "-- line " + i)));
            await page.WaitForFunctionAsync("(min) => document.querySelector('#ms-query-sql').getBoundingClientRect().height > min", five.GetProperty("height").GetDouble() + 1, Wait);
            JsonElement thirty = await page.EvaluateAsync<JsonElement>(EditorMetrics);
            Record($"sql editor, script fallback, thirty lines: {thirty.GetProperty("height").GetDouble():0.#} px, scrolls inside itself {thirty.GetProperty("overflows").GetBoolean()}");
            thirty.GetProperty("height").GetDouble().Should().BeLessThanOrEqualTo(12 * line + padding + 2, "the cap is twelve rows");
            thirty.GetProperty("height").GetDouble().Should().BeGreaterThanOrEqualTo(12 * line + padding - 2);
            thirty.GetProperty("overflows").GetBoolean().Should().BeTrue();

            // And back to a short text: the box gives the room back.
            await editor.FillAsync("select 1");
            await page.WaitForFunctionAsync("(max) => document.querySelector('#ms-query-sql').getBoundingClientRect().height < max", thirty.GetProperty("height").GetDouble() - 1, Wait);
            (await page.EvaluateAsync<JsonElement>(EditorMetrics)).GetProperty("height").GetDouble().Should().BeLessThanOrEqualTo(2 * line + padding + 2);

            studio.AssertClean("the SQL editor's script fallback");
        });
    }

    /// <summary>
    /// Item 3: the Plan page's options. At 1440 px the options are one row and the Explain button stands in the bar with the timeout, so the bar is one row; at 390 px the options wrap in even columns.
    /// </summary>
    [BrowserFact]
    public async Task The_plan_options_are_one_row_with_the_run_button_and_its_timeout_at_1440_and_wrap_evenly_at_390()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "polish-plan-options", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;

            foreach (int width in PlanWidths)
            {
                await page.SetViewportSizeAsync(width, 900);
                await studio.GoAsync(fixture.Root.StudioUrl("postgres/plan"));
                await page.Locator("#ms-plan-sql").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
                await page.WaitForFunctionAsync("() => document.querySelector('.ms-plan-workbench .ms-workbench-actions .ms-query-run') !== null", null, Wait);

                JsonElement m = await page.EvaluateAsync<JsonElement>(
                    """
                    () => {
                        const rect = q => document.querySelector(q).getBoundingClientRect();
                        const rowsOf = q => { const tops = [...document.querySelectorAll(q)].map(e => Math.round(e.getBoundingClientRect().top)); return [...new Set(tops)].map(t => tops.filter(x => x === t).length); };
                        const run = rect('.ms-plan-workbench .ms-query-run');
                        const timeout = rect('.ms-plan-workbench .ms-plan-timeout');
                        const bar = rect('.ms-plan-workbench .ms-workbench-bar');
                        const choices = rect('.ms-plan-workbench .ms-plan-choices');
                        return {
                            choicesHeight: choices.height,
                            barHeight: bar.height,
                            runTop: run.top, timeoutTop: timeout.top,
                            runAndTimeoutShareARow: Math.abs((run.top + run.height / 2) - (timeout.top + timeout.height / 2)) < 12,
                            optionRows: rowsOf('.ms-plan-workbench .ms-plan-option'),
                            modeRows: rowsOf('.ms-plan-workbench .ms-plan-mode'),
                            resultTop: rect('.ms-plan-workbench .ms-workbench-result').top,
                        };
                    }
                    """);
                int[] options = [.. m.GetProperty("optionRows").EnumerateArray().Select(static x => x.GetInt32())];
                int[] modes = [.. m.GetProperty("modeRows").EnumerateArray().Select(static x => x.GetInt32())];
                Record($"plan page at {width}: options row {m.GetProperty("choicesHeight").GetDouble():0.#} px, bar {m.GetProperty("barHeight").GetDouble():0.#} px, run and timeout on one row {m.GetProperty("runAndTimeoutShareARow").GetBoolean()}, options per row [{string.Join(", ", options)}], modes per row [{string.Join(", ", modes)}], result top {m.GetProperty("resultTop").GetDouble():0.#} px");

                m.GetProperty("runAndTimeoutShareARow").GetBoolean().Should().BeTrue("the button and the timeout it bounds are one row of the bar");

                if (width >= 1024)
                {
                    m.GetProperty("choicesHeight").GetDouble().Should().BeLessThan(100, "the options are at most two lines in any font");
                    m.GetProperty("barHeight").GetDouble().Should().BeLessThan(60, "the bar is one row: the button and its timeout do not stand alone");
                    modes.Should().HaveCount(1, "the modes are one row");
                }
                else
                {
                    // Even columns: every row but the last holds the same number, and the last holds no more.
                    options.Take(options.Length - 1).Distinct().Should().HaveCountLessThanOrEqualTo(1, "the options wrap in even columns");
                    options[^1].Should().BeLessThanOrEqualTo(options[0]);
                    modes.Take(modes.Length - 1).Distinct().Should().HaveCountLessThanOrEqualTo(1);
                    await studio.AssertNoSidewaysScrollAsync("the Plan page's options at 390 px");
                }
            }

            studio.AssertClean("the Plan page's options");
        });
    }

    /// <summary>Item 5: a long table comment is one line that may open, so the tabs stay where they were; the comment opens whole.</summary>
    [BrowserFact]
    public async Task A_long_table_comment_is_one_line_that_opens_and_the_tabs_do_not_move()
    {
        string comment = string.Concat(Enumerable.Repeat("The triggers of the scheduler, one row each, with the state the scheduler last left them in. ", 8)).Trim();

        // A host of its own: the catalog is read once and kept, so a comment set on the shared host's table after another scenario read it would not be seen.
        string database = await BrowserSuiteFixture.CreateDatabaseAsync(fixture.Postgres, "browser_polish_comment");
        await using SampleHost host = await SampleHost.StartAsync(database);
        await SampleHost.WaitForSeedAsync(database);
        await BrowserSuiteFixture.WarmUpAsync(fixture.Browser, host);

        await using (var connection = new NpgsqlConnection(database))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var set = new NpgsqlCommand("comment on table quartz.qrtz_triggers is '" + comment + "'", connection);
            await set.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        await BrowserScenario.RunAsync(fixture.Browser, "polish-table-comment", host, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(host.StudioUrl("postgres/database/object?schema=quartz&name=qrtz_triggers"));
            await page.Locator(".ms-db-object-comment").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.Locator(".ms-row-grid tbody tr.ms-row-item").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            const string Measure =
                """
                () => {
                    const line = document.querySelector('.ms-db-object-comment');
                    const text = line.querySelector('.ms-line-disclosure-text');
                    return {
                        lineHeight: line.getBoundingClientRect().height,
                        open: line.open,
                        cut: text.scrollWidth > text.clientWidth,
                        mainTop: document.querySelector('[data-ms-main]').getBoundingClientRect().top,
                        textContent: text.textContent,
                    };
                }
                """;
            JsonElement closed = await page.EvaluateAsync<JsonElement>(Measure);
            Record($"table page with a {comment.Length}-character comment: the comment line {closed.GetProperty("lineHeight").GetDouble():0.#} px, main content top {closed.GetProperty("mainTop").GetDouble():0.#} px");

            closed.GetProperty("open").GetBoolean().Should().BeFalse();
            closed.GetProperty("lineHeight").GetDouble().Should().BeLessThan(40, "closed, the comment is one line");
            closed.GetProperty("cut").GetBoolean().Should().BeTrue("a long comment is cut to its line");
            closed.GetProperty("mainTop").GetDouble().Should().BeLessThanOrEqualTo(300, "the tabs stay on the first screen");
            closed.GetProperty("textContent").GetString().Should().Be(comment, "the whole comment is the line's content");

            await page.Locator(".ms-db-object-comment > summary").ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-db-object-comment').open", null, Wait);
            JsonElement opened = await page.EvaluateAsync<JsonElement>(Measure);
            Record($"  opened: {opened.GetProperty("lineHeight").GetDouble():0.#} px, main content top {opened.GetProperty("mainTop").GetDouble():0.#} px");
            opened.GetProperty("lineHeight").GetDouble().Should().BeGreaterThan(closed.GetProperty("lineHeight").GetDouble(), "opened, the comment is whole");
            opened.GetProperty("cut").GetBoolean().Should().BeFalse();

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the Table page with a long comment at 390 px");
            studio.AssertClean("the Table page with a long comment");
        });
    }

    /// <summary>
    /// Item 6: the Event feed's follow switch is in the filter row. The sample shows no DCB tags, so the tag filter and the tenant cell are given to the row exactly as the filter draws them, and the
    /// rows' top is measured with every filter drawn.
    /// </summary>
    [BrowserFact]
    public async Task The_feed_holds_its_budget_with_every_filter_drawn_because_the_follow_switch_is_in_the_filter_row()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "polish-feed-filters", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/events/feed"));
            await page.WaitForFunctionAsync("() => document.querySelector('[data-ms-main] .ms-timeline-item, .ms-timeline[data-ms-main] .ms-timeline-item') !== null", null, Wait);

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const filters = document.querySelector('.ms-event-filters');
                    const main = document.querySelector('[data-ms-main]');
                    const follow = document.querySelector('.ms-follow-bar');
                    const tops = [...filters.querySelectorAll(':scope > .ms-event-filter')].map(e => Math.round(e.getBoundingClientRect().top));
                    const measure = () => ({ rows: new Set([...filters.querySelectorAll(':scope > .ms-event-filter')].map(e => Math.round(e.getBoundingClientRect().bottom))).size, mainTop: main.getBoundingClientRect().top, filtersHeight: filters.getBoundingClientRect().height });
                    const plain = measure();
                    // The type chips' box holds two whole rows of chips: the bottom of the second row lies inside the box, under its border.
                    const typesBox = document.querySelector('.ms-lists-feed-types');
                    const chipLabels = [...typesBox.querySelectorAll('.ms-event-filter-type')];
                    const chipTops = [...new Set(chipLabels.map(l => Math.round(l.getBoundingClientRect().top)))].sort((a, b) => a - b);
                    const secondRow = chipTops.length > 1 ? chipLabels.filter(l => Math.round(l.getBoundingClientRect().top) === chipTops[1]) : [];
                    const boxRect = typesBox.getBoundingClientRect();
                    const chips = {
                        rows: chipTops.length,
                        secondRowBottom: secondRow.length ? Math.max(...secondRow.map(l => l.getBoundingClientRect().bottom)) : -1,
                        boxInnerBottom: boxRect.bottom - parseFloat(getComputedStyle(typesBox).borderBottomWidth),
                        boxHeight: boxRect.height,
                        chipHeight: chipLabels[0].getBoundingClientRect().height,
                    };
                    // The DCB tag filter and the tenant cell, as EventFilters draws them (the sample's store has neither).
                    const tag = document.createElement('div');
                    tag.className = 'ms-event-filter ms-event-tag-filter';
                    tag.innerHTML = '<label class="ms-event-filter-label" for="ms-probe-tag">DCB tag</label><div class="ms-event-tag-filter-row"><input id="ms-probe-tag" class="ms-input ms-input-mono" placeholder="type:value" /></div>';
                    filters.insertBefore(tag, filters.querySelector('.ms-event-filter-trailing'));
                    if (![...filters.querySelectorAll('.ms-event-filter-label')].some(l => l.textContent === 'Tenant')) {
                        const tenant = document.createElement('div');
                        tenant.className = 'ms-event-filter';
                        tenant.innerHTML = '<span class="ms-event-filter-label">Tenant</span><span class="ms-mono">all tenants</span>';
                        filters.insertBefore(tenant, filters.querySelector('.ms-event-filter-trailing'));
                    }
                    const full = measure();
                    return {
                        followInFilterRow: follow.closest('.ms-event-filters') !== null,
                        followBarOutsideFilters: [...document.querySelectorAll('.ms-page > .ms-follow-bar')].length,
                        plain, full, filterCells: tops.length, chips,
                    };
                }
                """);
            Record("  cells: " + await page.EvaluateAsync<string>("() => [...document.querySelectorAll('.ms-event-filters > .ms-event-filter')].map(e => { const b = e.getBoundingClientRect(); return e.className.replace('ms-event-filter', 'f') + '@' + Math.round(b.left) + ',' + Math.round(b.top) + ' ' + Math.round(b.width) + 'x' + Math.round(b.height); }).join(' | ') + ' filters ' + Math.round(document.querySelector('.ms-event-filters').getBoundingClientRect().height)"));
            JsonElement chipsBox = m.GetProperty("chips");
            Record($"event feed type chips: {chipsBox.GetProperty("rows").GetInt32()} row(s) in a {chipsBox.GetProperty("boxHeight").GetDouble():0.#} px box (a chip is {chipsBox.GetProperty("chipHeight").GetDouble():0.#} px), the second row ends at {chipsBox.GetProperty("secondRowBottom").GetDouble():0.#} px of {chipsBox.GetProperty("boxInnerBottom").GetDouble():0.#}");
            chipsBox.GetProperty("rows").GetInt32().Should().BeGreaterThanOrEqualTo(2, "the sample has enough event types for two rows of chips");
            chipsBox.GetProperty("secondRowBottom").GetDouble().Should().BeLessThanOrEqualTo(chipsBox.GetProperty("boxInnerBottom").GetDouble(), "the second row of chips is whole inside the box, not cut by it");
            JsonElement plain = m.GetProperty("plain");
            JsonElement full = m.GetProperty("full");
            Record($"event feed at 1440x900: filters {plain.GetProperty("rows").GetInt32()} row(s), {plain.GetProperty("filtersHeight").GetDouble():0.#} px, rows start at {plain.GetProperty("mainTop").GetDouble():0.#} px (was a filter block and a follow bar of their own); with a tag filter and a tenant: {full.GetProperty("rows").GetInt32()} row(s), rows start at {full.GetProperty("mainTop").GetDouble():0.#} px");

            m.GetProperty("followInFilterRow").GetBoolean().Should().BeTrue("the follow switch stands in the filter row");
            m.GetProperty("followBarOutsideFilters").GetInt32().Should().Be(0, "no bar of its own under the filters");
            plain.GetProperty("mainTop").GetDouble().Should().BeLessThanOrEqualTo(300);
            full.GetProperty("mainTop").GetDouble().Should().BeLessThanOrEqualTo(300, "the rows hold the first screen with a tag filter and a tenant drawn");
            full.GetProperty("rows").GetInt32().Should().BeLessThanOrEqualTo(2, "every filter drawn is at most two rows, whatever the font");

            studio.AssertClean("the event feed's filter row");
        });
    }

    /// <summary>Item 9: the Statements page with no <c>pg_stat_statements</c> (the shared sample host has none loaded) has one visible main content, its status notice, which starts near the top.</summary>
    [BrowserFact]
    public async Task Statements_with_no_pg_stat_statements_has_its_status_notice_as_the_one_main_content()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "polish-statements-empty", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/statements"));
            await page.Locator(".ms-stmts-status").WaitForAsync(new LocatorWaitForOptions { Timeout = 60_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const mains = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility());
                    return { count: mains.length, isStatus: mains.length === 1 && mains[0].classList.contains('ms-stmts-status'), top: mains.length ? mains[0].getBoundingClientRect().top : -1 };
                }
                """);
            Record($"statements without pg_stat_statements (1440x900): {m.GetProperty("count").GetInt32()} main content, the status notice at {m.GetProperty("top").GetDouble():0.#} px");
            m.GetProperty("count").GetInt32().Should().Be(1);
            m.GetProperty("isStatus").GetBoolean().Should().BeTrue("the empty state carries the main content");
            m.GetProperty("top").GetDouble().Should().BeLessThanOrEqualTo(300);

            studio.AssertClean("the Statements page without pg_stat_statements");
        });
    }
}
