using System.Text.Json;

using DataStudio.Sample.Marten.Domain;

using Microsoft.Playwright;
using Npgsql;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// UX3-QUERY (D55), in a real browser against the sample host at 1440x900: the Query page is a workbench. The SQL console, after a statement
/// that returns the sample's 25 customers, has its result touching its editor and filling the window under a header row that stays; the
/// where-clause mode has the same shape; and the saved-queries panel is closed until its button opens it and the browser remembers it. The
/// scripts the shape relies on (<c>martenStudio.remember</c> and <c>martenStudio.workbench</c>) are exercised here for what text cannot
/// show: a script that is broken still passes every text test.
/// </summary>
[Collection(BrowserSuite.Name)]
public class PageAnatomyScenarioTests(BrowserSuiteFixture fixture)
{
    private const string Statement = "select id, data ->> 'Email' as email, mt_last_modified from studio_sample.mt_doc_customer order by 2";

    private static readonly string[] Themes = ["light", "dark"];

    private static readonly int[] BarWidths = [1024, 390];

    private static readonly int[] NarrowWidths = [390, 360, 320];

    private static readonly int[] PhoneWidths = [390, 375];

    private static readonly int[] Widths = [1440, 1100, 1030];

    private static readonly int[] OptionsWidths = [1440, 1280, 1024];

    private static readonly PageWaitForFunctionOptions Wait = new() { Timeout = 30_000 };

    private static readonly string MeasurementsPath = Path.Combine(AppContext.BaseDirectory, "browser-measurements", "page-anatomy.txt");

    private static void Record(string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MeasurementsPath)!);
        File.AppendAllText(MeasurementsPath, line + Environment.NewLine);
    }

    /// <summary>What the page looks like now, in px: the editor's bottom, the grid's top, and how many body rows lie wholly inside the window.</summary>
    private const string Measure =
        """
        (args) => {
            const editor = document.querySelector(args.editor).getBoundingClientRect();
            const region = document.querySelector(args.region).getBoundingClientRect();
            const rows = [...document.querySelectorAll(args.rows)].map(r => r.getBoundingClientRect());
            return {
                editorBottom: editor.bottom,
                regionTop: region.top,
                gap: region.top - editor.bottom,
                rowsInside: rows.filter(r => r.top >= 0 && r.bottom <= window.innerHeight).length,
                rowCount: rows.length,
                visibleMains: [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility()).length,
            };
        }
        """;

    private async Task OpenConsoleAndRunAsync(StudioPage studio)
    {
        await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql&sql=" + Uri.EscapeDataString(Statement)));
        await studio.Page.Locator("#ms-query-sql").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
        await studio.Page.Locator(".ms-query-run").First.ClickAsync();
        await studio.Page.WaitForFunctionAsync("() => document.querySelectorAll('table.ms-query-grid tbody tr').length === 25", null, Wait);

        // The rows can be counted between Blazor's batch and the script's pass: whatever measures next waits for the regions to be measured.
        await studio.Page.WaitForFunctionAsync(RegionsMeasured, null, Wait);
    }

    [BrowserFact]
    public async Task The_sql_console_result_touches_its_editor_and_fills_the_window_under_a_header_that_stays()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-console", fixture.Root, "admin", async studio =>
        {
            await OpenConsoleAndRunAsync(studio);

            MeasureResult m = await MeasureAsync(studio.Page, Measure, new { editor = "#ms-query-sql", region = ".ms-query-grid-scroll", rows = "table.ms-query-grid tbody tr" });
            Record($"console: gap between editor and grid {m.Gap:0.#} px (was 341), rows wholly in the window {m.RowsInside} of {m.RowCount} (was 2), editor bottom {m.EditorBottom:0.#}, grid top {m.RegionTop:0.#}");

            // (a) one bar between the editor and the result, and nothing else.
            m.Gap.Should().BeLessThanOrEqualTo(48, "the result touches its editor with one bar between them");

            // (b) the grid fills the window: twelve of the twenty-five rows are on screen without scrolling the page.
            m.RowsInside.Should().BeGreaterThanOrEqualTo(12);

            // (d) one main content.
            m.VisibleMains.Should().Be(1);

            // (c) the region scrolls inside itself: its last row comes into the window, and the header row stays at the top of the region.
            await studio.Page.EvaluateAsync("() => { const r = document.querySelector('.ms-query-grid-scroll'); r.scrollTop = r.scrollHeight; }");
            LastRowResult last = await LastRowAsync(studio.Page,
                """
                () => {
                    const region = document.querySelector('.ms-query-grid-scroll').getBoundingClientRect();
                    const rows = [...document.querySelectorAll('table.ms-query-grid tbody tr')];
                    const last = rows[rows.length - 1].getBoundingClientRect();
                    const head = document.querySelector('table.ms-query-grid thead th').getBoundingClientRect();
                    return { lastBottom: last.bottom, innerHeight: window.innerHeight, regionTop: region.top, headTop: head.top, headBottom: head.bottom, lastTop: last.top, scrolled: document.querySelector('.ms-query-grid-scroll').scrollTop };
                }
                """);
            last.Scrolled.Should().BeGreaterThan(0, "the result scrolls inside its own region");
            last.LastBottom.Should().BeLessThanOrEqualTo(last.InnerHeight, "the last row is reachable");
            last.HeadTop.Should().BeInRange(last.RegionTop - 1, last.RegionTop + 1, "the header row is held at the top of the region");
            last.LastTop.Should().BeGreaterThanOrEqualTo(last.HeadBottom - 1, "the last row is under the header row, not behind it");

            // (e) at most thirty words of explanation stand between the title and the result.
            int words = await studio.Page.EvaluateAsync<int>(
                """
                () => {
                    const main = document.querySelector('[data-ms-main]').getBoundingClientRect().top;
                    let total = 0;
                    for (const p of document.querySelectorAll('.ms-content p')) {
                        if (!p.checkVisibility() || p.closest('[popover]') || p.getBoundingClientRect().top >= main) { continue; }
                        total += p.textContent.trim().split(/\s+/).filter(Boolean).length;
                    }
                    return total;
                }
                """);
            Record("console: standing words between the title and the result " + words);
            words.Should().BeLessThanOrEqualTo(30);

            // (f) the statement is in the editor and nowhere else on the page.
            int occurrences = await studio.Page.EvaluateAsync<int>(
                """
                (statement) => {
                    const walker = document.createTreeWalker(document.querySelector('.ms-content'), NodeFilter.SHOW_TEXT);
                    let text = '';
                    for (let n = walker.nextNode(); n !== null; n = walker.nextNode()) {
                        const parent = n.parentElement;
                        if (!parent || parent.closest('textarea') || !parent.checkVisibility()) { continue; }
                        text += n.textContent + ' ';
                    }
                    const squashed = text.replace(/\s+/g, ' ');
                    return squashed.split(statement.replace(/\s+/g, ' ')).length - 1;
                }
                """,
                Statement);
            occurrences.Should().Be(0, "the console has no SQL tab: the statement is drawn once, in the editor (and a textarea's value is not text)");
            (await studio.Page.Locator("#ms-query-sql").InputValueAsync()).Should().Be(Statement);

            // And the rows and the time are said once: the status text in the bar, and nowhere else.
            (await studio.Page.Locator(".ms-query-status-text").InnerTextAsync()).Should().MatchRegex(@"^25 rows in [\d.]+ ms$");
            int said = await studio.Page.EvaluateAsync<int>("() => (document.querySelector('.ms-content').innerText.match(/25 rows/g) || []).length");
            said.Should().Be(1, "rows and duration are said once");

            studio.AssertClean("running a statement in the SQL console");
        });
    }

    [BrowserFact]
    public async Task The_where_clause_result_touches_its_editor_and_is_the_one_main_content()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-where", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=marten&type=customer"));
            await studio.Page.Locator("#ms-query-where").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await studio.Page.Locator(".ms-query-run").First.ClickAsync();
            await studio.Page.WaitForFunctionAsync("() => document.querySelectorAll('table.ms-query-marten-rows tbody tr').length >= 12", null, Wait);
            await studio.Page.WaitForFunctionAsync(RegionsMeasured, null, Wait);

            MeasureResult m = await MeasureAsync(studio.Page, Measure, new { editor = "#ms-query-where", region = ".ms-workbench-result .ms-table-scroll", rows = "table.ms-query-marten-rows tbody tr" });
            Record($"where: gap between editor and grid {m.Gap:0.#} px, rows wholly in the window {m.RowsInside} of {m.RowCount}, editor bottom {m.EditorBottom:0.#}, grid top {m.RegionTop:0.#}");

            // The documents start collapsed (UX3-JSON-PREVIEW measures how many rows the first screen holds): what holds here is that the result touches
            // its editor, starts high, scrolls inside itself while the document does not, and shows some rows.
            m.Gap.Should().BeLessThanOrEqualTo(48);
            m.RegionTop.Should().BeLessThanOrEqualTo(450, "the result is within 450 px of the top of the window");
            m.VisibleMains.Should().Be(1);

            int onFirstScreen = await studio.Page.EvaluateAsync<int>(
                "() => [...document.querySelectorAll('table.ms-query-marten-rows tbody tr')].filter(r => { const b = r.getBoundingClientRect(); return b.bottom > 0 && b.top < window.innerHeight; }).length");
            Record("where: rows on the first screen (whole or in part) " + onFirstScreen);
            onFirstScreen.Should().BeGreaterThanOrEqualTo(3, "at least three documents are on the first screen");

            string scroll = await studio.Page.EvaluateAsync<string>(
                "() => { const r = document.querySelector('.ms-workbench-result .ms-table-scroll'); return r.scrollHeight + '/' + r.clientHeight + '/' + document.documentElement.scrollHeight + '/' + window.innerHeight + '/' + r.className + '/' + getComputedStyle(r).maxHeight; }");
            Record("where: region scrollHeight/clientHeight/document/window/class/max-height " + scroll);
            string[] parts = scroll.Split('/');
            int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture).Should().BeGreaterThan(int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), "the rows' region scrolls inside itself: " + scroll);
            int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture).Should().BeLessThanOrEqualTo(int.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture), "the document does not scroll: " + scroll);

            studio.AssertClean("running a where clause on customer");
        });
    }

    [BrowserFact]
    public async Task The_linq_result_touches_its_input_and_is_the_one_main_content_with_the_rows_said_once()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-linq", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=linq&type=customer"));
            await studio.Page.Locator("#ms-query-linq-where").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await studio.Page.Locator(".ms-query-run").First.ClickAsync();
            await studio.Page.WaitForFunctionAsync("() => document.querySelectorAll('table.ms-query-linq-rows tbody tr').length === 25", null, Wait);
            await studio.Page.WaitForFunctionAsync(RegionsMeasured, null, Wait);

            // The input's last control is the members fold's summary, under the Order by box.
            MeasureResult m = await MeasureAsync(studio.Page, Measure, new { editor = ".ms-query-linq-reference", region = ".ms-workbench-result .ms-table-scroll", rows = "table.ms-query-linq-rows tbody tr" });
            Record($"linq: gap between the fold and the grid {m.Gap:0.#} px, rows wholly in the window {m.RowsInside} of {m.RowCount}, fold bottom {m.EditorBottom:0.#}, grid top {m.RegionTop:0.#}");

            m.Gap.Should().BeLessThanOrEqualTo(48, "the result touches its input with one bar between them");
            m.RegionTop.Should().BeLessThanOrEqualTo(450 - 30, "the result is within 450 px of the top of the window, with 30 px to spare for a one-line warning");
            m.VisibleMains.Should().Be(1);

            // The ordering stands on the filter row, beside the selects, and not on a row of its own under the editor.
            double orderTop = await studio.Page.EvaluateAsync<double>("() => document.querySelector('#ms-query-linq-orderby').getBoundingClientRect().top");
            double typeTop = await studio.Page.EvaluateAsync<double>("() => document.querySelector('#ms-query-linq-type').getBoundingClientRect().top");
            double orderWidth = await studio.Page.EvaluateAsync<double>("() => document.querySelector('#ms-query-linq-orderby').getBoundingClientRect().width");
            Record($"linq: order by top {orderTop:0.#} against the type select's {typeTop:0.#}, width {orderWidth:0.#}");
            Math.Abs(orderTop - typeTop).Should().BeLessThanOrEqualTo(8, "the Order by box is on the filter row");
            orderWidth.Should().BeGreaterThanOrEqualTo(16 * 16 - 1, "its input keeps at least 16rem");

            int onFirstScreen = await studio.Page.EvaluateAsync<int>(
                "() => [...document.querySelectorAll('table.ms-query-linq-rows tbody tr')].filter(r => { const b = r.getBoundingClientRect(); return b.bottom > 0 && b.top < window.innerHeight; }).length");
            Record("linq: rows on the first screen (whole or in part) " + onFirstScreen);
            onFirstScreen.Should().BeGreaterThanOrEqualTo(3, "at least three documents are on the first screen");

            string scroll = await studio.Page.EvaluateAsync<string>(
                "() => { const r = document.querySelector('.ms-workbench-result .ms-table-scroll'); return r.scrollHeight + '/' + r.clientHeight + '/' + document.documentElement.scrollHeight + '/' + window.innerHeight + '/' + getComputedStyle(r).maxHeight; }");
            Record("linq: region scrollHeight/clientHeight/document/window/max-height " + scroll);
            string[] parts = scroll.Split('/');
            int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture).Should().BeGreaterThan(int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), "the rows' region scrolls inside itself: " + scroll);
            int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture).Should().BeLessThanOrEqualTo(int.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture), "the document does not scroll, the pager included: " + scroll);

            // The pager is on the screen under the region, and the bar says the rows once.
            (await studio.Page.Locator(".ms-query-linq-pager").IsVisibleAsync()).Should().BeTrue();
            (await studio.Page.Locator(".ms-query-status-text").InnerTextAsync()).Should().MatchRegex(@"^25 documents in [\d.]+ ms$");
            int said = await studio.Page.EvaluateAsync<int>("() => (document.querySelector('.ms-content').innerText.match(/25 documents/g) || []).length");
            said.Should().Be(1, "rows and duration are said once");

            // The closed fold is one line, and the notes' hint is one button in the bar.
            (await studio.Page.Locator("details.ms-query-linq-reference").GetAttributeAsync("open")).Should().BeNull();
            (await studio.Page.Locator(".ms-workbench-status .ms-hint-button").GetAttributeAsync("aria-label")).Should().Be("How LINQ mode evaluates this");

            // The mode tabs still stand beside the title, now that a title may shrink (the header's title row).
            JsonElement head = await studio.Page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const title = document.querySelector('.ms-page-header h1.ms-page-title').getBoundingClientRect();
                    const tabs = document.querySelector('.ms-page-header .ms-query-modes').getBoundingClientRect();
                    return { gap: tabs.left - title.right, sameRow: Math.abs((tabs.top + tabs.bottom) / 2 - (title.top + title.bottom) / 2) < 24 };
                }
                """);
            Record("linq header: gap between title and tabs " + head.GetProperty("gap").GetDouble().ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            head.GetProperty("gap").GetDouble().Should().BeLessThanOrEqualTo(48, "the tabs follow the title");
            head.GetProperty("sameRow").GetBoolean().Should().BeTrue("the tabs stand beside the title, not under it");

            studio.AssertClean("running a LINQ query on customer");
        });
    }

    /// <summary>
    /// Where the filter row's parts are at the current width, in px: the selects' top, the ordering group's, its label's and its input's
    /// boxes, the content column's right edge, and how far the document and the content column scroll sideways.
    /// </summary>
    private const string FilterRow =
        """
        () => {
            const box = selector => { const r = document.querySelector(selector).getBoundingClientRect(); return { top: r.top, bottom: r.bottom, left: r.left, right: r.right, width: r.width }; };
            const content = document.querySelector('.ms-content');
            const column = content.getBoundingClientRect();
            return {
                type: box('#ms-query-linq-type'),
                group: box('.ms-query-linq-order-group'),
                label: box('label[for=ms-query-linq-orderby]'),
                input: box('#ms-query-linq-orderby'),
                columnRight: column.left + content.clientLeft + content.clientWidth,
                columnOverflow: content.scrollWidth - content.clientWidth,
                documentOverflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
                documentHeight: document.documentElement.scrollHeight,
                windowHeight: window.innerHeight,
                windowWidth: window.innerWidth,
            };
        }
        """;

    private async Task<JsonElement> MeasureFilterRowAsync(StudioPage studio, int width, int height)
    {
        await studio.Page.SetViewportSizeAsync(width, height);
        await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=linq&target=events"));
        await studio.Page.Locator("#ms-query-linq-orderby").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
        await studio.WaitForRunFieldChordAsync("#ms-query-linq-orderby");

        JsonElement e = await studio.Page.EvaluateAsync<JsonElement>(FilterRow);
        double D(string part, string side) => e.GetProperty(part).GetProperty(side).GetDouble();
        Record($"linq filter row at {width} px: selects top {D("type", "top"):0.#}, group top {D("group", "top"):0.#} left {D("group", "left"):0.#} width {D("group", "width"):0.#}, "
            + $"label [{D("label", "left"):0.#},{D("label", "right"):0.#}]x[{D("label", "top"):0.#},{D("label", "bottom"):0.#}], "
            + $"input [{D("input", "left"):0.#},{D("input", "right"):0.#}]x[{D("input", "top"):0.#},{D("input", "bottom"):0.#}] width {D("input", "width"):0.#}, "
            + $"column right {e.GetProperty("columnRight").GetDouble():0.#}, column overflow {e.GetProperty("columnOverflow").GetInt32()}, document overflow {e.GetProperty("documentOverflow").GetInt32()}");

        return e;
    }

    [BrowserFact]
    public async Task The_linq_filter_row_is_one_line_with_the_order_by_beside_the_selects_at_1024_px_and_the_page_does_not_scroll()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-linq-1024", fixture.Root, "admin", async studio =>
        {
            JsonElement e = await MeasureFilterRowAsync(studio, 1024, 800);
            double D(string part, string side) => e.GetProperty(part).GetProperty(side).GetDouble();

            // At 1024 px on the events target (Query, Rows and Archived, then the ordering) the row is one line: the ordering's group starts on
            // the selects' line and its label is beside its input.
            Math.Abs(D("group", "top") - D("type", "top")).Should().BeLessThanOrEqualTo(8, "at 1024 px the Order by is on the line of the selects");
            D("label", "right").Should().BeLessThanOrEqualTo(D("input", "left") + 1, "the label stands before its input");
            D("input", "right").Should().BeLessThanOrEqualTo(e.GetProperty("columnRight").GetDouble() + 0.5);
            e.GetProperty("columnOverflow").GetInt32().Should().Be(0);
            e.GetProperty("documentOverflow").GetInt32().Should().Be(0);

            await studio.Page.Locator(".ms-query-run").First.ClickAsync();
            await studio.Page.Locator(".ms-query-linq-events .ms-event-card").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            // The region's cap is written by the workbench script after the cards are drawn: measure once it is.
            await studio.Page.WaitForFunctionAsync(RegionsMeasured, null, Wait);
            JsonElement after = await studio.Page.EvaluateAsync<JsonElement>(FilterRow);
            after.GetProperty("documentHeight").GetInt32().Should().BeLessThanOrEqualTo(after.GetProperty("windowHeight").GetInt32(), "the document does not scroll with a result in");

            studio.AssertClean("LINQ mode at 1024 px");
        });
    }

    /// <summary>
    /// Every labelled control of the filter row, with its label's box and the content BOX's right edge (the column's right edge less its
    /// padding: the padding box is where the column starts to scroll, not where the text stops).
    /// </summary>
    private const string FilterRowControls =
        """
        () => {
            const content = document.querySelector('.ms-content');
            const column = content.getBoundingClientRect();
            const style = getComputedStyle(content);
            const boxRight = column.left + content.clientLeft + content.clientWidth - parseFloat(style.paddingRight);
            const rect = element => { const r = element.getBoundingClientRect(); return { top: r.top, bottom: r.bottom, left: r.left, right: r.right }; };
            return {
                boxRight,
                columnOverflow: content.scrollWidth - content.clientWidth,
                documentOverflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
                controls: [...document.querySelectorAll('.ms-query-toolbar label[for]')].map(label => {
                    const control = document.getElementById(label.htmlFor);
                    return { name: label.textContent.trim(), label: rect(label), control: rect(control), controlWidth: control.getBoundingClientRect().width };
                }),
            };
        }
        """;

    [BrowserFact]
    public async Task The_filter_row_of_both_modes_wraps_at_narrow_widths_with_every_label_on_the_line_of_its_control_inside_the_content_box()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-filter-row-narrow", fixture.Root, "admin", async studio =>
        {
            // The where mode on a soft-deleted type (Document type, Rows, Deleted), LINQ mode on that type (Query, Rows, Deleted, Order by) and
            // on the event log (Query, Rows, Archived, Order by). The sample's longest option is LINQ's "car - Car (subclass of vehicle)"; the
            // select's width is its longest option's, so every case below carries it.
            (string Name, string Url, string Anchor, int Controls)[] cases =
            [
                ("where", "postgres/query?mode=marten&type=order", "#ms-query-where", 3),
                ("linq documents", "postgres/query?mode=linq&type=order", "#ms-query-linq-orderby", 4),
                ("linq events", "postgres/query?mode=linq&target=events", "#ms-query-linq-orderby", 4),

                // The SQL console has no filter row; its empty state is the kit's own examples panel, which the where mode shares.
                ("console", "postgres/query?mode=sql", "#ms-query-sql", 0),
            ];

            List<string> failures = [];

            foreach (int width in NarrowWidths)
            {
                foreach ((string name, string url, string anchor, int expected) in cases)
                {
                    await studio.Page.SetViewportSizeAsync(width, 800);
                    await studio.GoAsync(fixture.Root.StudioUrl(url));
                    await studio.Page.Locator(anchor).WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

                    JsonElement e = await studio.Page.EvaluateAsync<JsonElement>(FilterRowControls);
                    double boxRight = e.GetProperty("boxRight").GetDouble();
                    string at = $" ({name} at {width} px)";
                    List<string> record = [];

                    int count = 0;
                    foreach (JsonElement c in e.GetProperty("controls").EnumerateArray())
                    {
                        count++;
                        string label = c.GetProperty("name").GetString()!;
                        double LabelOf(string side) => c.GetProperty("label").GetProperty(side).GetDouble();
                        double ControlOf(string side) => c.GetProperty("control").GetProperty(side).GetDouble();
                        record.Add($"{label} [{ControlOf("left"):0.#},{ControlOf("right"):0.#}]");

                        if (LabelOf("top") >= ControlOf("bottom") || ControlOf("top") >= LabelOf("bottom"))
                        {
                            failures.Add($"the label {label} is not on the line of its control" + at);
                        }

                        if (LabelOf("right") > ControlOf("left") + 1)
                        {
                            failures.Add($"the label {label} does not come before its control" + at);
                        }

                        if (ControlOf("right") > boxRight + 0.5)
                        {
                            failures.Add($"the control of {label} is outside the content box" + at);
                        }
                    }

                    if (count < expected)
                    {
                        failures.Add($"the row has {count} labelled controls, not {expected}" + at);
                    }

                    int column = e.GetProperty("columnOverflow").GetInt32();
                    int document = e.GetProperty("documentOverflow").GetInt32();
                    Record($"filter row {name} at {width} px: content box right {boxRight:0.#}; controls {string.Join("; ", record)}; content column sideways overflow {column}, document {document}");

                    if (column != 0)
                    {
                        failures.Add($"the content column scrolls sideways by {column} px" + at);
                    }

                    if (document != 0)
                    {
                        failures.Add($"the document scrolls sideways by {document} px" + at);
                    }
                }
            }

            failures.Should().BeEmpty("every control of the filter row stands in the content box, and nothing scrolls sideways, in every mode at every narrow width");

            studio.AssertClean("the filter row at narrow widths");
        });
    }

    [BrowserFact]
    public async Task The_linq_type_select_is_as_wide_as_its_selected_option_at_1440_px()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-linq-type-width", fixture.Root, "admin", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=linq&type=order"));
            await studio.Page.Locator("#ms-query-linq-type").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            // The sample's longest name: a subclass, "car - Car (subclass of vehicle)".
            await studio.Page.Locator("#ms-query-linq-type").SelectOptionAsync(new SelectOptionValue { Value = "car" });
            await studio.Page.WaitForFunctionAsync("() => document.querySelector('#ms-query-linq-type').selectedOptions[0].value === 'car'", null, Wait);

            JsonElement e = await studio.Page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const select = document.querySelector('#ms-query-linq-type');
                    const text = select.selectedOptions[0].textContent.trim();
                    const style = getComputedStyle(select);
                    const context = document.createElement('canvas').getContext('2d');
                    context.font = style.fontStyle + ' ' + style.fontWeight + ' ' + style.fontSize + ' ' + style.fontFamily;
                    return { text, textWidth: context.measureText(text).width, width: select.getBoundingClientRect().width, clientWidth: select.clientWidth, groupWidth: select.parentElement.getBoundingClientRect().width };
                }
                """);
            string text = e.GetProperty("text").GetString()!;
            double textWidth = e.GetProperty("textWidth").GetDouble(), width = e.GetProperty("width").GetDouble();
            Record($"linq type select at 1440 px: '{text}' text {textWidth:0.#} px, select {width:0.#} px, group {e.GetProperty("groupWidth").GetDouble():0.#} px");

            text.Should().Contain("subclass of");
            width.Should().BeGreaterThanOrEqualTo(textWidth, "the closed select shows its selected option whole: it grows to its longest option, and is not capped at 220 px");

            // The sample's names are shorter than the select's floor, so a longer one is put in: a closed select is as wide as its longest
            // option, up to the column, and is not held at 220 px.
            JsonElement longer = await studio.Page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const select = document.querySelector('#ms-query-linq-type');
                    const option = document.createElement('option');
                    option.value = 'a-probe';
                    option.textContent = 'averylongdocumenttypealias - AVeryLongDocumentTypeName (subclass of anotherverylongroot)';
                    select.appendChild(option);
                    const style = getComputedStyle(select);
                    const context = document.createElement('canvas').getContext('2d');
                    context.font = style.fontStyle + ' ' + style.fontWeight + ' ' + style.fontSize + ' ' + style.fontFamily;
                    const column = document.querySelector('.ms-content').getBoundingClientRect().width;
                    return { textWidth: context.measureText(option.textContent).width, width: select.getBoundingClientRect().width, column };
                }
                """);
            Record($"linq type select at 1440 px with a long option: text {longer.GetProperty("textWidth").GetDouble():0.#} px, select {longer.GetProperty("width").GetDouble():0.#} px, column {longer.GetProperty("column").GetDouble():0.#} px");
            longer.GetProperty("width").GetDouble().Should().BeGreaterThanOrEqualTo(longer.GetProperty("textWidth").GetDouble(), "a long type name is shown whole where the column has room");

            studio.AssertClean("the LINQ type select at 1440 px");
        });
    }

    [BrowserFact]
    public async Task The_linq_members_fold_is_closed_and_what_the_visitor_opens_is_still_open_after_a_reload()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-linq-fold", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=linq&target=events"));
            await page.Locator("#ms-query-linq-where").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.EvaluateAsync("() => window.localStorage.removeItem('ms_open')");
            await page.ReloadAsync();
            await studio.WaitForInteractiveAsync();

            ILocator fold = page.Locator("details.ms-query-linq-reference");
            (await fold.GetAttributeAsync("open")).Should().BeNull("the server renders the fold closed");
            (await fold.Locator("summary").InnerTextAsync()).Should().Contain("Members you can use").And.Contain("withheld", "what is withheld is readable without opening");

            await fold.Locator("summary").ClickAsync();
            (await fold.GetAttributeAsync("open")).Should().NotBeNull();

            await page.ReloadAsync();
            await studio.WaitForInteractiveAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('details.ms-query-linq-reference')?.open === true", null, Wait);

            studio.AssertClean("opening the members fold");
        });
    }

    [BrowserFact]
    public async Task The_saved_panel_is_closed_opens_from_its_button_and_is_remembered_across_pages_and_a_reload()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-saved", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql"));
            await page.Locator("#ms-query-sql").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.EvaluateAsync("() => window.localStorage.removeItem('ms_open')");
            await page.ReloadAsync();
            await studio.WaitForInteractiveAsync();

            ILocator side = page.Locator("#ms-query-side");
            ILocator toggle = page.Locator(".ms-query-saved-toggle");
            (await side.IsVisibleAsync()).Should().BeFalse("the panel is closed until the visitor asks");
            (await toggle.GetAttributeAsync("aria-expanded")).Should().Be("false");

            await toggle.ClickAsync();
            await side.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });
            (await toggle.GetAttributeAsync("aria-expanded")).Should().Be("true");

            // Another page and back, client-side: the panel is drawn again, and it is still open.
            await page.Locator("a.ms-nav-link:has-text('Tables')").First.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('#ms-query-side') === null", null, Wait);
            await page.GoBackAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('#ms-query-side') !== null && document.querySelector('#ms-query-side').checkVisibility()", null, Wait);

            // A reload: the server draws it closed, and the script opens it before it is seen.
            await page.ReloadAsync();
            await studio.WaitForInteractiveAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('#ms-query-side') !== null && document.querySelector('#ms-query-side').checkVisibility()", null, Wait);
            (await page.Locator(".ms-query-saved-toggle").GetAttributeAsync("aria-expanded")).Should().Be("true");

            // The script's own entry points: hide closes and says so, and a key that is on no button says false.
            (await page.EvaluateAsync<bool>("() => martenStudio.remember.hide('query-saved')")).Should().BeTrue();
            (await page.Locator("#ms-query-side").IsVisibleAsync()).Should().BeFalse();
            (await page.EvaluateAsync<bool>("() => martenStudio.remember.show('no-such-key')")).Should().BeFalse();
            await page.ReloadAsync();
            await studio.WaitForInteractiveAsync();
            (await page.Locator("#ms-query-side").IsVisibleAsync()).Should().BeFalse("what the script closed stays closed");

            // Save… brings the panel up with its name field, whatever was remembered.
            await page.Locator("#ms-query-sql").FillAsync("select 1");
            await page.Locator("#ms-query-sql").BlurAsync();
            await page.Locator(".ms-query-save").ClickAsync();
            await page.Locator("#ms-query-save-name").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });

            studio.AssertClean("opening and remembering the saved panel");
        });
    }

    /// <summary>The Plan page's geometry: where the bar ends, where the drawn plan starts (in the window and in the document), how many main contents are visible and the About's box.</summary>
    private const string MeasurePlan =
        """
        () => {
            const bar = document.querySelector('.ms-plan-workbench .ms-workbench-bar').getBoundingClientRect();
            const plan = document.querySelector('.ms-plan-workbench .ms-plan-result').getBoundingClientRect();
            const input = document.querySelector('.ms-plan-workbench .ms-workbench-input').getBoundingClientRect();
            const about = document.querySelector('.ms-about');
            return {
                barBottom: bar.bottom,
                planTop: plan.top,
                planDocumentTop: plan.top + window.scrollY,
                gap: plan.top - bar.bottom,
                inputHeight: input.height,
                aboutHeight: about.checkVisibility() ? about.getBoundingClientRect().height : 0,
                visibleMains: [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility()).length,
            };
        }
        """;

    private static async Task<JsonElement> RunPlanAsync(StudioPage studio)
    {
        IPage page = studio.Page;
        await page.Locator("#ms-plan-sql").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
        await page.Locator(".ms-query-run").First.ClickAsync();
        await page.Locator(".ms-plan-workbench .ms-plan-tree").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
        return await page.EvaluateAsync<JsonElement>(MeasurePlan);
    }

    [BrowserFact]
    public async Task The_plan_page_is_a_workbench_whose_plan_touches_its_bar_and_whose_about_opens_pushes_it_down_and_is_remembered()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-plan", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            string address = fixture.Root.StudioUrl("postgres/plan?sql=" + Uri.EscapeDataString("select id from studio_sample.mt_doc_customer where id is not null"));

            await studio.GoAsync(address);
            await page.Locator("#ms-plan-sql").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.EvaluateAsync("() => window.localStorage.removeItem('ms_open')");
            await page.ReloadAsync();
            await studio.WaitForInteractiveAsync();

            // The About is closed until asked for.
            (await page.Locator(".ms-about").IsVisibleAsync()).Should().BeFalse("the lead is the About's, closed by default");
            (await page.Locator(".ms-about-toggle").GetAttributeAsync("aria-expanded")).Should().Be("false");

            JsonElement closed = await RunPlanAsync(studio);
            double gap = closed.GetProperty("gap").GetDouble();
            double top = closed.GetProperty("planDocumentTop").GetDouble();
            Record($"plan: bar bottom {closed.GetProperty("barBottom").GetDouble():0.#} px, plan top {closed.GetProperty("planTop").GetDouble():0.#} px in the window and {top:0.#} px in the document, gap {gap:0.#} px, the input is {closed.GetProperty("inputHeight").GetDouble():0.#} px tall");

            gap.Should().BeLessThanOrEqualTo(48, "the drawn plan touches the bar");
            top.Should().BeLessThanOrEqualTo(450, "the plan starts on the first screen: the input is six editor rows and one options row");
            closed.GetProperty("visibleMains").GetInt32().Should().Be(1, "exactly one visible main content");

            // Opening the About moves the plan down by the About's height, and the browser remembers it across a reload.
            await page.Locator(".ms-about-toggle").ClickAsync();
            await page.Locator(".ms-about").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });
            JsonElement open = await page.EvaluateAsync<JsonElement>(MeasurePlan);
            double aboutHeight = open.GetProperty("aboutHeight").GetDouble();
            double moved = open.GetProperty("planTop").GetDouble() - closed.GetProperty("planTop").GetDouble();
            Record($"plan: the About is {aboutHeight:0.#} px tall and the plan moved down {moved:0.#} px");
            aboutHeight.Should().BeGreaterThan(0);
            // The About is one more child of the page's flex column: the plan moves down by its height and that column's one gap, read from the page.
            double pageGap = await page.EvaluateAsync<double>("() => parseFloat(getComputedStyle(document.querySelector('.ms-plan-page')).rowGap)");
            pageGap.Should().BeGreaterThan(0);
            moved.Should().BeInRange(aboutHeight + pageGap - 2, aboutHeight + pageGap + 2, "the plan moves down by the About's height and the page's one gap");

            await page.ReloadAsync();
            await studio.WaitForInteractiveAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-about') !== null && document.querySelector('.ms-about').checkVisibility()", null, Wait);
            (await page.Locator(".ms-about-toggle").GetAttributeAsync("aria-expanded")).Should().Be("true");

            JsonElement reopened = await RunPlanAsync(studio);
            reopened.GetProperty("planTop").GetDouble().Should().BeApproximately(open.GetProperty("planTop").GetDouble(), 2, "after the reload the About is still open and the plan stands where it did");

            // A pasted plan (a small EXPLAIN in the default text format) is drawn, and survives a switch of tab.
            await page.Locator("#ms-plan-tab-paste").ClickAsync();
            await page.Locator("#ms-plan-paste").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });
            (await page.Locator("#ms-plan-sql").IsVisibleAsync()).Should().BeFalse();
            await page.Locator("#ms-plan-paste").FillAsync("Seq Scan on orders  (cost=0.00..1834.00 rows=100000 width=40)\n  Filter: (id > 5)");
            await page.Locator(".ms-plan-paste-draw").ClickAsync();
            await page.Locator(".ms-plan-caption", new PageLocatorOptions { HasTextString = "A pasted plan" }).WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            (await page.Locator(".ms-plan-workbench .ms-plan-tree").CountAsync()).Should().Be(1);

            await page.Locator("#ms-plan-tab-statement").ClickAsync();
            await page.Locator("#ms-plan-sql").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });
            (await page.Locator("#ms-plan-paste").IsVisibleAsync()).Should().BeFalse();
            (await page.Locator(".ms-plan-caption", new PageLocatorOptions { HasTextString = "A pasted plan" }).CountAsync()).Should().Be(1, "the pasted plan stays drawn under the Statement tab");
            (await page.Locator(".ms-plan-workbench .ms-plan-tree").CountAsync()).Should().Be(1);

            // ... and the paste box still holds what was pasted.
            await page.Locator("#ms-plan-tab-paste").ClickAsync();
            await page.Locator("#ms-plan-paste").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });
            (await page.Locator("#ms-plan-paste").InputValueAsync()).Should().StartWith("Seq Scan on orders");

            studio.AssertClean("the Plan page as a workbench");
        });
    }

    /// <summary>
    /// UX3-PLAN-VIEW: a plain EXPLAIN of a two-node plan leads with the plan. The first node is within 120 px under the bar and within 530 px of the
    /// top of the document (it was about 260 px under the bar: a heading, a card of ten statistics of which nine were dashes, a sentence the bar
    /// says, the controls and a standing sentence); and in the console's Plan tab the first node is on the first screen.
    /// </summary>
    [BrowserFact]
    public async Task The_plan_view_leads_with_the_plan_on_the_plan_page_and_in_the_consoles_plan_tab()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-plan-view", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            const string twoNodes = "select id from studio_sample.mt_doc_customer limit 5";

            await studio.GoAsync(fixture.Root.StudioUrl("postgres/plan?sql=" + Uri.EscapeDataString(twoNodes)));
            await page.Locator("#ms-plan-sql").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.EvaluateAsync("() => window.localStorage.removeItem('ms_open')");
            await page.ReloadAsync();
            await studio.WaitForInteractiveAsync();
            await page.Locator(".ms-query-run").First.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelectorAll('.ms-plan-workbench .ms-plan-tree .ms-plan-node').length === 2", null, Wait);

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const bar = document.querySelector('.ms-plan-workbench .ms-workbench-bar').getBoundingClientRect();
                    const node = document.querySelector('.ms-plan-workbench .ms-plan-tree .ms-plan-node').getBoundingClientRect();
                    return {
                        gap: node.top - bar.bottom,
                        documentTop: node.top + window.scrollY,
                        facts: document.querySelectorAll('.ms-plan-strip-item').length,
                        dashes: [...document.querySelectorAll('.ms-plan-strip-item dd')].filter(d => d.textContent.trim() === '').length,
                        caption: [...document.querySelectorAll('.ms-plan-caption')].filter(c => /Nothing ran/.test(c.textContent)).length,
                    };
                }
                """);
            double gap = m.GetProperty("gap").GetDouble();
            double documentTop = m.GetProperty("documentTop").GetDouble();
            Record($"plan view: first node {gap:0.#} px under the bar and {documentTop:0.#} px from the top of the document (was about 260 under the bar), {m.GetProperty("facts").GetInt32()} fact(s)");

            gap.Should().BeLessThanOrEqualTo(120, "the plan view leads with the plan");
            documentTop.Should().BeLessThanOrEqualTo(530);
            m.GetProperty("facts").GetInt32().Should().Be(1, "a plain EXPLAIN measured its estimated cost and nothing else");
            m.GetProperty("dashes").GetInt32().Should().Be(0);
            m.GetProperty("caption").GetInt32().Should().Be(0, "the bar says that nothing ran");
            (await page.Locator(".ms-workbench-status .ms-query-status-text").InnerTextAsync()).Should().MatchRegex(@"^Planned in [\d.]+ ms; nothing ran\.$");

            // The console's Plan tab: the first node is on the first screen.
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql&sql=" + Uri.EscapeDataString(twoNodes)));
            await page.Locator("#ms-query-sql").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.Locator(".ms-query-explain").First.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelectorAll('.ms-query-result-panel .ms-plan-tree .ms-plan-node').length === 2", null, Wait);
            double nodeBottom = await page.EvaluateAsync<double>("() => document.querySelector('.ms-query-result-panel .ms-plan-tree .ms-plan-node').getBoundingClientRect().bottom");
            double innerHeight = await page.EvaluateAsync<double>("() => window.innerHeight");
            Record($"console plan tab: first node bottom {nodeBottom:0.#} px of {innerHeight:0.#}");
            nodeBottom.Should().BeLessThanOrEqualTo(innerHeight, "the first node is on the first screen");

            studio.AssertClean("the plan view on the Plan page and in the console's Plan tab");
        });
    }

    /// <summary>
    /// UX3-PLAN-VIEW (2/2): the options are one line at 1440 px; on the paste tab the workbench's bar is the one bar between the box and the plan
    /// (the plan starts within 48 px of it); Ctrl+Enter in the box draws; and a refusal marks the box invalid until the next edit - the script
    /// carries both signals with no text on the wire.
    /// </summary>
    [BrowserFact]
    public async Task The_paste_tab_has_one_bar_and_the_options_are_one_line_at_1440()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-plan-paste", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            const string plan = "Limit  (cost=0.00..0.14 rows=5 width=16)\n  ->  Seq Scan on mt_doc_customer  (cost=0.00..14.90 rows=490 width=16)";

            await studio.GoAsync(fixture.Root.StudioUrl("postgres/plan"));
            await page.Locator("#ms-plan-sql").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            // The options row, at three widths. At 1440 px it is one line on the fonts this was measured with, which is recorded and not asserted: the
            // font stack falls back to a wider sans on Linux. What holds in any font is asserted: at most two lines, nothing past the panel's edge,
            // and the timeout's label and box standing together.
            foreach (int width in OptionsWidths)
            {
                await page.SetViewportSizeAsync(width, StudioPage.ViewportHeight);
                JsonElement row = await page.EvaluateAsync<JsonElement>(
                    """
                    () => {
                        const rect = q => document.querySelector(q).getBoundingClientRect();
                        const centre = r => r.top + r.height / 2;
                        const choices = rect('.ms-plan-choices');
                        const compose = rect('.ms-plan-compose');
                        const label = rect('.ms-plan-timeout-label');
                        const box = rect('.ms-plan-timeout-input');
                        const rights = ['.ms-plan-modes', '.ms-plan-options', '.ms-plan-timeout'].map(q => rect(q).right);
                        return {
                            widths: ['.ms-plan-modes', '.ms-plan-options', '.ms-plan-timeout'].map(q => Math.round(rect(q).width)).join('+') + ' of ' + Math.round(choices.width),
                            height: choices.height,
                            overhang: Math.max(...rights) - compose.right,
                            pair: Math.abs(centre(label) - centre(box)),
                            pairGap: box.left - label.right,
                        };
                    }
                    """);
                double height = row.GetProperty("height").GetDouble();
                Record($"plan options row at {width}: widths {row.GetProperty("widths").GetString()}, the row is {height:0.#} px tall ({(height < 48 ? "one line" : "wrapped")}), overhang {row.GetProperty("overhang").GetDouble():0.#} px");

                height.Should().BeLessThan(100, $"the options are at most two lines at {width} px, whatever the font");
                row.GetProperty("overhang").GetDouble().Should().BeLessThanOrEqualTo(1, $"nothing ends past the compose panel's edge at {width} px");
                row.GetProperty("pair").GetDouble().Should().BeLessThanOrEqualTo(4, "the timeout's label and its box are on one line");
                row.GetProperty("pairGap").GetDouble().Should().BeInRange(0, 24, "they stand together");
                await studio.AssertNoSidewaysScrollAsync($"the Plan page's options at {width} px");
            }

            await page.SetViewportSizeAsync(StudioPage.ViewportWidth, StudioPage.ViewportHeight);

            // The paste tab: one bar. The box's own row is gone; the bar holds the one primary button and the hint.
            await page.Locator("#ms-plan-tab-paste").ClickAsync();
            await page.Locator("#ms-plan-paste").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });
            (await page.Locator(".ms-plan-paste-actions").CountAsync()).Should().Be(0);
            (await page.Locator(".ms-workbench-actions .ms-btn-primary").AllInnerTextsAsync()).Should().Equal("Draw the plan");
            (await page.Locator(".ms-workbench-status .ms-hint-button-text").CountAsync()).Should().Be(0, "no read-only chip on the paste tab");

            await page.Locator("#ms-plan-paste").FillAsync(plan);
            await page.Locator(".ms-plan-paste-draw").ClickAsync();
            await page.Locator(".ms-plan-workbench .ms-plan-tree .ms-plan-node").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const bar = document.querySelector('.ms-plan-workbench .ms-workbench-bar').getBoundingClientRect();
                    const result = document.querySelector('.ms-plan-workbench .ms-plan-result').getBoundingClientRect();
                    return { gap: result.top - bar.bottom, mains: [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility()).length };
                }
                """);
            double gap = m.GetProperty("gap").GetDouble();
            Record($"plan paste tab: the plan starts {gap:0.#} px under the bar");
            gap.Should().BeLessThanOrEqualTo(48, "one bar between the box and the plan");
            m.GetProperty("mains").GetInt32().Should().Be(1);
            (await page.Locator(".ms-workbench-status .ms-query-status-text").InnerTextAsync()).Should().Be("Drawn from its text alone.");

            // Ctrl+Enter in the box draws too: clear the plan by replacing it with another, and press the chord.
            await page.Locator("#ms-plan-paste").FillAsync("Seq Scan on orders  (cost=0.00..1834.00 rows=100000 width=40)");
            await page.Locator("#ms-plan-paste").PressAsync("Control+Enter");
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-plan-workbench .ms-plan-tree .ms-plan-node-head')?.textContent.includes('orders')", null, Wait);

            // A refusal: first in the result, the box is invalid and described by it, and the next keystroke takes both away.
            await page.Locator("#ms-plan-paste").FillAsync("this is not a plan");
            await page.Locator(".ms-plan-paste-draw").ClickAsync();
            await page.Locator(".ms-workbench-result > .ms-plan-paste-unreadable").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            (await page.Locator("#ms-plan-paste").GetAttributeAsync("aria-invalid")).Should().Be("true");
            string errorId = (await page.Locator(".ms-workbench-result > .ms-plan-paste-unreadable").GetAttributeAsync("id"))!;
            (await page.Locator("#ms-plan-paste").GetAttributeAsync("aria-describedby")).Should().Be("ms-plan-paste-note " + errorId);

            await page.Locator("#ms-plan-paste").PressSequentiallyAsync("x");
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-plan-paste-unreadable') === null && document.querySelector('#ms-plan-paste').getAttribute('aria-invalid') === null", null, Wait);
            (await page.Locator("#ms-plan-paste").GetAttributeAsync("aria-describedby")).Should().Be("ms-plan-paste-note");

            studio.AssertClean("the paste tab as one bar");
        });
    }

    [BrowserFact]
    public async Task The_results_distance_from_the_top_is_the_measured_one_at_rest_and_after_switching_modes_and_does_not_flicker()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-workbench-top", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await OpenConsoleAndRunAsync(studio);

            const string AtRest =
                """
                () => [...document.querySelectorAll('.ms-workbench-result > .ms-table-scroll, .ms-workbench-result .ms-workbench-scroll')].every(region =>
                    parseFloat(region.style.getPropertyValue('--ms-workbench-top')) === Math.ceil(region.getBoundingClientRect().top + window.scrollY))
                """;
            await page.WaitForFunctionAsync(AtRest, null, Wait);

            await page.Locator("#ms-query-mode-marten").ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('#ms-query-where') !== null", null, Wait);
            await page.WaitForFunctionAsync(AtRest, null, Wait);

            await page.Locator("#ms-query-mode-sql").ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('#ms-query-sql') !== null", null, Wait);
            await page.WaitForFunctionAsync(AtRest, null, Wait);

            // The boundary: a window in which the bar wraps, and a scrollbar that appears or goes with the result. Over sixty frames the
            // value must hold still, or the page is flickering between two layouts.
            foreach (int width in Widths)
            {
                await page.SetViewportSizeAsync(width, 900);
                await page.WaitForFunctionAsync(AtRest, null, Wait);

                int distinct = await page.EvaluateAsync<int>(
                    """
                    () => new Promise(resolve => {
                        const seen = new Set();
                        let frames = 0;
                        const tick = () => {
                            const region = document.querySelector('.ms-workbench-result .ms-workbench-scroll');
                            seen.add(region.style.getPropertyValue('--ms-workbench-top') + '|' + Math.round(region.getBoundingClientRect().top + window.scrollY));
                            if (++frames >= 60) { resolve(seen.size); } else { requestAnimationFrame(tick); }
                        };
                        requestAnimationFrame(tick);
                    })
                    """);
                Record($"workbench top at {width} px: {distinct} distinct value(s) over 60 frames");
                distinct.Should().Be(1, $"at {width} px the result's top does not flicker between two layouts");
            }

            studio.AssertClean("switching modes on the Query page");
        });
    }

    [BrowserFact]
    public async Task The_page_does_not_scroll_while_the_result_does_even_with_a_block_above_the_grid()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-no-double-scroll", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await OpenConsoleAndRunAsync(studio);

            // The region's own top, measured, and whether the document scrolls as well as the region.
            const string Settled =
                """
                () => {
                    const region = document.querySelector('.ms-workbench-result .ms-workbench-scroll');
                    const written = parseFloat(region.style.getPropertyValue('--ms-workbench-top'));
                    return written === Math.ceil(region.getBoundingClientRect().top + window.scrollY)
                        && document.documentElement.scrollHeight <= window.innerHeight
                        && region.scrollHeight > region.clientHeight;
                }
                """;

            await page.WaitForFunctionAsync(Settled, null, Wait);
            Record("plain 25-row result: document " + await page.EvaluateAsync<int>("() => document.documentElement.scrollHeight") + " px of " + await page.EvaluateAsync<int>("() => window.innerHeight"));

            // Any block above the grid in the result zone - an error, a notice - is above the region too: the page still does not scroll.
            await page.EvaluateAsync(
                """
                () => {
                    const zone = document.querySelector('.ms-workbench-result');
                    const block = document.createElement('div');
                    block.id = 'ms-probe-above';
                    block.style.height = '120px';
                    zone.insertBefore(block, zone.firstChild);
                }
                """);
            await page.WaitForFunctionAsync(Settled, null, Wait);
            Record("with a 120 px block above the grid: document " + await page.EvaluateAsync<int>("() => document.documentElement.scrollHeight") + " px of " + await page.EvaluateAsync<int>("() => window.innerHeight"));

            await page.EvaluateAsync("() => document.getElementById('ms-probe-above').remove()");
            await page.WaitForFunctionAsync(Settled, null, Wait);

            studio.AssertClean("a block above the result grid");
        });
    }

    [BrowserFact]
    public async Task Every_control_of_the_bar_is_inside_the_window_at_1024_and_at_390_px()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-bar-fits", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await OpenConsoleAndRunAsync(studio);

            foreach (int width in BarWidths)
            {
                await page.SetViewportSizeAsync(width, 900);
                await page.WaitForFunctionAsync("() => document.querySelector('.ms-workbench-bar') !== null", null, Wait);

                // The bar's own controls and chips: none starts left of the window or ends right of it (.ms-main hides what overflows, so a
                // control past the edge is a control nobody can reach).
                string outside = await page.EvaluateAsync<string>(
                    """
                    () => [...document.querySelectorAll('.ms-workbench-bar button, .ms-workbench-bar a, .ms-workbench-bar .ms-chip, .ms-workbench-bar [role=tab]')]
                        .filter(e => e.checkVisibility() && !e.closest('[popover]'))
                        .map(e => ({ e, r: e.getBoundingClientRect() }))
                        .filter(x => x.r.width > 0 && (x.r.left < -0.5 || x.r.right > window.innerWidth + 0.5))
                        .map(x => x.e.className + ' ' + (x.e.textContent || x.e.title || '').trim().slice(0, 20) + ' [' + Math.round(x.r.left) + ',' + Math.round(x.r.right) + '] of ' + window.innerWidth)
                        .join(' | ')
                    """);
                outside.Should().BeEmpty($"every control of the bar is inside the window at {width} px");
                await studio.AssertNoSidewaysScrollAsync($"the Query page at {width} px");
            }

            studio.AssertClean("the bar at narrow widths");
        });
    }

    [BrowserFact]
    public async Task The_menus_beside_explain_and_export_open_under_their_buttons_inside_the_window()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-menus", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await OpenConsoleAndRunAsync(studio);

            await AssertMenuAtButtonAsync(page, ".ms-query-more-explain-button", ".ms-query-more-explain .ms-menu-popover:popover-open", "the menu beside Explain");
            await page.Keyboard.PressAsync("Escape");
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-query-more-explain .ms-menu-popover:popover-open') === null", null, Wait);

            await AssertMenuAtButtonAsync(page, ".ms-query-export-menu > button", ".ms-query-export-menu .ms-menu-popover:popover-open", "the Export menu");

            studio.AssertClean("opening the console's menus");
        });
    }

    private static async Task AssertMenuAtButtonAsync(IPage page, string button, string popover, string what)
    {
        await page.Locator(button).ClickAsync();
        await page.Locator(popover).WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

        JsonElement e = await page.EvaluateAsync<JsonElement>(
            """
            (args) => {
                const b = document.querySelector(args.button).getBoundingClientRect();
                const p = document.querySelector(args.popover).getBoundingClientRect();
                return { bl: b.left, br: b.right, bt: b.top, bb: b.bottom, pl: p.left, pr: p.right, pt: p.top, pb: p.bottom, w: window.innerWidth, h: window.innerHeight };
            }
            """,
            new { button, popover });
        double bl = e.GetProperty("bl").GetDouble(), br = e.GetProperty("br").GetDouble(), bt = e.GetProperty("bt").GetDouble(), bb = e.GetProperty("bb").GetDouble();
        double pl = e.GetProperty("pl").GetDouble(), pr = e.GetProperty("pr").GetDouble(), pt = e.GetProperty("pt").GetDouble(), pb = e.GetProperty("pb").GetDouble();
        double width = e.GetProperty("w").GetDouble(), height = e.GetProperty("h").GetDouble();
        Record($"{what}: button [{bl:0},{br:0}]x[{bt:0},{bb:0}], menu [{pl:0},{pr:0}]x[{pt:0},{pb:0}]");

        pl.Should().BeGreaterThanOrEqualTo(-1, what + " stays inside the window on the left");
        pr.Should().BeLessThanOrEqualTo(width + 1, what + " stays inside the window on the right");
        pt.Should().BeGreaterThanOrEqualTo(-1, what + " stays inside the window above");
        pb.Should().BeLessThanOrEqualTo(height + 1, what + " stays inside the window below");

        bool below = pt >= bb - 1 && pt - bb <= 8;
        bool above = pb <= bt + 1 && bt - pb <= 8;
        (below || above).Should().BeTrue(what + " opens against its button (below it, or above it where there is no room)");

        bool leftAligned = Math.Abs(pl - bl) <= 2;
        bool rightAligned = Math.Abs(pr - br) <= 2;
        (leftAligned || rightAligned).Should().BeTrue(what + " shares an edge with its button");

        // The rail is to the left of the content: a menu over it is a menu in the wrong place.
        double contentLeft = await page.EvaluateAsync<double>("() => document.querySelector('.ms-content').getBoundingClientRect().left");
        pl.Should().BeGreaterThanOrEqualTo(contentLeft - 1, what + " does not cover the rail");
    }

    [BrowserFact]
    public async Task The_mode_tabs_follow_the_title_and_the_saved_button_stands_alone_at_the_right()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-header", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql"));
            await studio.Page.Locator("#ms-query-sql").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            JsonElement e = await studio.Page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const title = document.querySelector('.ms-page-header h1.ms-page-title').getBoundingClientRect();
                    const tabs = document.querySelector('.ms-page-header .ms-query-modes').getBoundingClientRect();
                    const saved = document.querySelector('.ms-query-saved-toggle').getBoundingClientRect();
                    return { titleRight: title.right, tabsLeft: tabs.left, tabsRight: tabs.right, savedLeft: saved.left, savedRight: saved.right };
                }
                """);
            double titleRight = e.GetProperty("titleRight").GetDouble(), tabsLeft = e.GetProperty("tabsLeft").GetDouble(), tabsRight = e.GetProperty("tabsRight").GetDouble();
            double savedLeft = e.GetProperty("savedLeft").GetDouble();
            Record($"header: title right {titleRight:0}, tabs [{tabsLeft:0},{tabsRight:0}], saved left {savedLeft:0}");

            (tabsLeft - titleRight).Should().BeLessThanOrEqualTo(48, "the tabs follow the title");
            (savedLeft - tabsRight).Should().BeGreaterThan(100, "the Saved button is alone at the right, not the fourth tab");

            studio.AssertClean("the Query page header");
        });
    }

    [BrowserFact]
    public async Task A_nested_table_of_the_plan_view_keeps_its_own_header_and_the_run_button_is_the_same_in_both_modes_in_dark()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-plan-dark", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await OpenConsoleAndRunAsync(studio);

            await page.Locator(".ms-query-explain").ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('#ms-query-tab-plan.ms-query-tab-active') !== null && document.querySelector('.ms-query-result-panel .ms-plan-tree') !== null", null, Wait);

            // The console's plan view draws no table today, so a nested table of the kind the analyzer's view draws (a table in a TableScroll)
            // is put into the Plan tab: the rule that holds a header row is the region's own table's, and not any table inside it.
            string nested = await page.EvaluateAsync<string>(
                """
                () => {
                    const panel = document.querySelector('.ms-query-result-panel.ms-workbench-scroll');
                    const holder = document.createElement('div');
                    holder.className = 'ms-table-scroll';
                    holder.innerHTML = '<table class="ms-table"><thead><tr><th id="ms-probe-th">Node</th></tr></thead><tbody><tr><td>x</td></tr></tbody></table>';
                    panel.appendChild(holder);
                    return getComputedStyle(document.getElementById('ms-probe-th')).position;
                }
                """);
            Record("plan tab: a nested table's header cell is " + nested);
            nested.Should().NotBe("sticky", "a nested table of the plan view keeps its own header style");
            await page.Locator(".ms-query-run").ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelectorAll('table.ms-query-grid tbody tr').length === 25", null, Wait);
            (await page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('table.ms-query-grid thead th')).position")).Should().Be("sticky", "the region's own table holds its header row");

            await studio.SetThemeAsync("dark");
            string consoleRun = await RunButtonLookAsync(page);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=marten&type=customer"));
            await page.Locator("#ms-query-where").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => { const b = document.querySelector('.ms-query-run'); return b !== null && !b.disabled; }", null, Wait);
            string whereRun = await RunButtonLookAsync(page);
            Record("dark run button, console: " + consoleRun + "; where mode: " + whereRun);
            whereRun.Should().Be(consoleRun, "the Run button is one control in both modes");
            whereRun.Should().StartWith("opacity=1;");

            studio.AssertClean("the plan tab and the dark theme");
        });
    }

    /// <summary>
    /// How the Run button looks once it has stopped changing: the colours transition when a theme is switched, so a read taken at once
    /// can be a frame of the transition. Read again on each frame until sixty frames in a row agree.
    /// </summary>
    private static Task<string> RunButtonLookAsync(IPage page) =>
        page.EvaluateAsync<string>(
            """
            () => new Promise(resolve => {
                const look = () => { const b = document.querySelector('.ms-query-run'); const s = getComputedStyle(b); return 'opacity=' + s.opacity + ';background=' + s.backgroundColor + ';color=' + s.color + ';disabled=' + b.disabled; };
                let last = look();
                let same = 0;
                const tick = () => {
                    const now = look();
                    same = now === last ? same + 1 : 0;
                    last = now;
                    if (same >= 60) { resolve(now); } else { requestAnimationFrame(tick); }
                };
                requestAnimationFrame(tick);
            })
            """);

    [BrowserFact]
    public async Task The_sticky_header_row_and_the_bars_chips_read_in_both_themes()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-themes", fixture.Root, "admin", async studio =>
        {
            await OpenConsoleAndRunAsync(studio);

            foreach (string theme in Themes)
            {
                await studio.SetThemeAsync(theme);

                double[] ratios = await studio.Page.EvaluateAsync<double[]>(
                    """
                    () => {
                        const parse = value => { const m = value.match(/rgba?\(([^)]+)\)/); if (!m) { return null; } const p = m[1].split(/[ ,\/]+/).filter(Boolean).map(Number); return p.slice(0, 3).concat(p.length > 3 ? [p[3]] : [1]); };
                        const channel = c => { const s = c / 255; return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4); };
                        const luminance = c => 0.2126 * channel(c[0]) + 0.7152 * channel(c[1]) + 0.0722 * channel(c[2]);
                        const ratio = (a, b) => { const hi = Math.max(luminance(a), luminance(b)); const lo = Math.min(luminance(a), luminance(b)); return (hi + 0.05) / (lo + 0.05); };
                        const backdrop = element => { for (let e = element; e !== null; e = e.parentElement) { const c = parse(getComputedStyle(e).backgroundColor); if (c && c[3] > 0) { return c; } } return parse(getComputedStyle(document.body).backgroundColor); };
                        const pair = element => ratio(parse(getComputedStyle(element).color), backdrop(element));
                        return [
                            pair(document.querySelector('table.ms-query-grid thead th')),
                            pair(document.querySelector('.ms-workbench-status .ms-hint-text')),
                            pair(document.querySelector('.ms-workbench-tools .ms-query-tab-active')),
                        ];
                    }
                    """);
                Record($"{theme}: contrast sticky header {ratios[0]:0.##}, read-only hint {ratios[1]:0.##}, active tab {ratios[2]:0.##}");
                ratios[0].Should().BeGreaterThanOrEqualTo(4.5, $"the sticky header row reads in the {theme} theme");
                ratios[1].Should().BeGreaterThanOrEqualTo(4.5, $"the read-only hint reads in the {theme} theme");
                ratios[2].Should().BeGreaterThanOrEqualTo(4.5, $"the active tab reads in the {theme} theme");

                string background = await studio.Page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('table.ms-query-grid thead th')).backgroundColor");
                background.Should().NotBe("rgba(0, 0, 0, 0)", "a sticky header is opaque, or the rows scroll through it");
            }

            studio.AssertClean("reading the console in both themes");
        });
    }

    private static async Task<MeasureResult> MeasureAsync(IPage page, string script, object arguments)
    {
        JsonElement e = await page.EvaluateAsync<JsonElement>(script, arguments);
        return new MeasureResult(e.GetProperty("editorBottom").GetDouble(), e.GetProperty("regionTop").GetDouble(), e.GetProperty("gap").GetDouble(), e.GetProperty("rowsInside").GetInt32(), e.GetProperty("rowCount").GetInt32(), e.GetProperty("visibleMains").GetInt32());
    }

    private static async Task<LastRowResult> LastRowAsync(IPage page, string script)
    {
        JsonElement e = await page.EvaluateAsync<JsonElement>(script);
        return new LastRowResult(e.GetProperty("lastBottom").GetDouble(), e.GetProperty("innerHeight").GetDouble(), e.GetProperty("regionTop").GetDouble(), e.GetProperty("headTop").GetDouble(), e.GetProperty("headBottom").GetDouble(), e.GetProperty("lastTop").GetDouble(), e.GetProperty("scrolled").GetDouble());
    }

    private sealed record MeasureResult(double EditorBottom, double RegionTop, double Gap, int RowsInside, int RowCount, int VisibleMains);

    private sealed record LastRowResult(double LastBottom, double InnerHeight, double RegionTop, double HeadTop, double HeadBottom, double LastTop, double Scrolled);

    /// <summary>
    /// UX3-KIT-2: what the region's two measures say, and whether the page agrees with them. The region's top is the one measured, rounded up; what
    /// follows it is the distance from its bottom edge to the content's bottom edge; and the document does not scroll as well as the region.
    /// </summary>
    private const string RegionSettled =
        """
        () => {
            const region = document.querySelector('.ms-workbench-result .ms-workbench-scroll');
            const content = document.querySelector('.ms-content').getBoundingClientRect();
            const box = region.getBoundingClientRect();
            return parseFloat(region.style.getPropertyValue('--ms-workbench-top')) === Math.ceil(box.top + window.scrollY)
                && parseFloat(region.style.getPropertyValue('--ms-workbench-below')) === Math.ceil(content.bottom - box.bottom)
                && document.documentElement.scrollHeight <= window.innerHeight;
        }
        """;

    /// <summary>The same for a page with one scroll region of either kind: both properties are on it and say what the page says now.</summary>
    private const string RegionsMeasured =
        """
        () => {
            // A region that takes no room (inside a closed disclosure) is not measured, as the script does not measure it.
            const regions = [...document.querySelectorAll('.ms-workbench-result > .ms-table-scroll, .ms-workbench-result .ms-workbench-scroll')].filter(region => region.checkVisibility());
            const content = document.querySelector('.ms-content').getBoundingClientRect();
            return regions.length > 0 && regions.every(region => {
                const box = region.getBoundingClientRect();
                return parseFloat(region.style.getPropertyValue('--ms-workbench-top')) === Math.ceil(box.top + window.scrollY)
                    && parseFloat(region.style.getPropertyValue('--ms-workbench-below')) === Math.ceil(content.bottom - box.bottom);
            });
        }
        """;

    /// <summary>
    /// Two regions on the page, measured the way the script measures them: from the last to the first, the heights of the regions after one
    /// taken out of what follows it.
    /// </summary>
    private const string TwoRegionsSettled =
        """
        () => {
            const regions = [...document.querySelectorAll('.ms-workbench-result .ms-workbench-scroll')].filter(region => region.checkVisibility());
            const content = document.querySelector('.ms-content').getBoundingClientRect();
            let later = 0;
            for (let i = regions.length - 1; i >= 0; i--) {
                const box = regions[i].getBoundingClientRect();
                if (parseFloat(regions[i].style.getPropertyValue('--ms-workbench-top')) !== Math.ceil(box.top + window.scrollY)
                    || parseFloat(regions[i].style.getPropertyValue('--ms-workbench-below')) !== Math.ceil(content.bottom - box.bottom - later)) {
                    return false;
                }
                later += box.height;
            }
            return regions.length === 2;
        }
        """;

    private const string RegionBottom = "() => document.querySelector('.ms-workbench-result .ms-workbench-scroll').getBoundingClientRect().bottom";

    [BrowserFact]
    public async Task What_follows_the_region_is_left_room_and_the_region_takes_it_back_when_it_goes()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-room-below", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await OpenConsoleAndRunAsync(studio);
            await page.WaitForFunctionAsync(RegionSettled, null, Wait);
            double before = await page.EvaluateAsync<double>(RegionBottom);

            // A block after the workbench, inside the content (a disclosure opening, a pager): the region gives up its height for it.
            await page.EvaluateAsync(
                """
                () => {
                    const block = document.createElement('div');
                    block.id = 'ms-probe-below';
                    block.style.height = '60px';
                    document.querySelector('.ms-content').appendChild(block);
                }
                """);
            await page.WaitForFunctionAsync(RegionSettled, null, Wait);
            double during = await page.EvaluateAsync<double>(RegionBottom);
            Record($"60 px block after the workbench: region bottom {before:0.#} -> {during:0.#} px of {await page.EvaluateAsync<int>("() => window.innerHeight")}");
            (await page.EvaluateAsync<double>("() => window.innerHeight") - during).Should().BeGreaterThanOrEqualTo(60, "the room below the region holds the block, so the document does not scroll");

            // And it takes the height back when the block goes.
            await page.EvaluateAsync("() => document.getElementById('ms-probe-below').remove()");
            await page.WaitForFunctionAsync(RegionSettled, null, Wait);
            (await page.EvaluateAsync<double>(RegionBottom)).Should().BeInRange(before - 1, before + 1, "the region grows back to what it was");

            // No loop: once settled, a measure that is right writes nothing, over sixty frames.
            int writes = await page.EvaluateAsync<int>(
                """
                () => new Promise(resolve => {
                    const region = document.querySelector('.ms-workbench-result .ms-workbench-scroll');
                    let writes = 0;
                    const watcher = new MutationObserver(records => { writes += records.length; });
                    watcher.observe(region, { attributes: true, attributeFilter: ['style'] });
                    let frames = 0;
                    const tick = () => { if (++frames >= 60) { watcher.disconnect(); resolve(writes); } else { requestAnimationFrame(tick); } };
                    requestAnimationFrame(tick);
                })
                """);
            writes.Should().Be(0, "the properties are written only when their value changed, so the passes stop");

            studio.AssertClean("a block after the result region");
        });
    }

    /// <summary>
    /// Two frames of quiet, so that no pass has run in the frame the next lines run in; then the change, one microtask, and what the measure says.
    /// The scripts' pass runs in the observer's microtask, so what a frame-only schedule would leave empty is already there.
    /// </summary>
    private const string QuietFrames = "await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));";

    [BrowserFact]
    public async Task A_block_inserted_before_the_region_has_its_top_measured_before_the_next_frame()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-sibling-above", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await OpenConsoleAndRunAsync(studio);
            await page.WaitForFunctionAsync(RegionSettled, null, Wait);

            // A new sibling in front of the region, not an existing one resizing: the region's own box did not change, the node added did.
            // One microtask after the insertion, in the same task: no frame has run, so a measure that waited for one would show the old top.
            JsonElement now = await page.EvaluateAsync<JsonElement>(
                "async () => {" + QuietFrames +
                """
                    const region = document.querySelector('.ms-workbench-result .ms-workbench-scroll');
                    const before = region.getBoundingClientRect().top + window.scrollY;
                    const block = document.createElement('div');
                    block.id = 'ms-probe-sibling';
                    block.style.height = '40px';
                    region.before(block);
                    await Promise.resolve();
                    return {
                        before,
                        top: region.getBoundingClientRect().top + window.scrollY,
                        written: region.style.getPropertyValue('--ms-workbench-top'),
                    };
                }
                """);
            double moved = now.GetProperty("top").GetDouble();
            moved.Should().BeGreaterThanOrEqualTo(now.GetProperty("before").GetDouble() + 39, "the block stands above the region");
            now.GetProperty("written").GetString().Should().Be(Math.Ceiling(moved) + "px", "the top was measured in the microtask of the insertion, before any frame");

            await page.WaitForFunctionAsync(RegionSettled, null, Wait);
            await page.EvaluateAsync("() => document.getElementById('ms-probe-sibling').remove()");
            await page.WaitForFunctionAsync(RegionSettled, null, Wait);

            studio.AssertClean("a block inserted before the result region");
        });
    }

    [BrowserFact]
    public async Task A_region_the_renderer_re_creates_gets_both_measures_before_the_next_frame()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-region-recreated", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await OpenConsoleAndRunAsync(studio);
            await page.WaitForFunctionAsync(RegionSettled, null, Wait);

            // A new element, as a renderer that draws the region again would leave it: no style of its own. One microtask later, in the same task,
            // both properties are on it and say what the layout says.
            JsonElement now = await page.EvaluateAsync<JsonElement>(
                "async () => {" + QuietFrames +
                """
                    const old = document.querySelector('.ms-workbench-result .ms-workbench-scroll');
                    const fresh = old.cloneNode(true);
                    fresh.removeAttribute('style');
                    old.replaceWith(fresh);
                    await Promise.resolve();
                    const box = fresh.getBoundingClientRect();
                    const content = document.querySelector('.ms-content').getBoundingClientRect();
                    return {
                        isNew: fresh !== old && document.querySelector('.ms-workbench-result .ms-workbench-scroll') === fresh,
                        top: fresh.style.getPropertyValue('--ms-workbench-top'),
                        below: fresh.style.getPropertyValue('--ms-workbench-below'),
                        measuredTop: Math.ceil(box.top + window.scrollY),
                        measuredBelow: Math.ceil(content.bottom - box.bottom),
                    };
                }
                """);
            now.GetProperty("isNew").GetBoolean().Should().BeTrue();
            now.GetProperty("top").GetString().Should().Be(now.GetProperty("measuredTop").GetInt32() + "px", "the new element has its top before any frame");
            now.GetProperty("below").GetString().Should().Be(now.GetProperty("measuredBelow").GetInt32() + "px", "and its room below");

            await page.WaitForFunctionAsync(RegionSettled, null, Wait);
            studio.AssertClean("a region drawn again");
        });
    }

    [BrowserFact]
    public async Task Two_overflowing_regions_in_one_workbench_settle_and_stop_writing()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-two-regions", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await OpenConsoleAndRunAsync(studio);
            await page.WaitForFunctionAsync(RegionSettled, null, Wait);

            // A second region after the first, with the same 25 rows in it, so that both overflow; no style of its own. Heights, frame by frame, from
            // the insertion: each pass used to hand the other region the height it had just given up.
            string sequence = await page.EvaluateAsync<string>(
                """
                () => new Promise(resolve => {
                    const first = document.querySelector('.ms-workbench-result .ms-workbench-scroll');
                    const second = first.cloneNode(true);
                    second.removeAttribute('style');
                    second.id = 'ms-probe-second-region';
                    first.after(second);
                    const heights = [];
                    let frames = 0;
                    const tick = () => {
                        heights.push(Math.round(first.getBoundingClientRect().height) + '/' + Math.round(second.getBoundingClientRect().height));
                        if (++frames >= 14) { resolve(heights.join(' ')); } else { requestAnimationFrame(tick); }
                    };
                    tick();
                })
                """);
            Record("two overflowing regions, heights of the first/second frame by frame after the second is drawn: " + sequence);

            await SettleAndStopWritingAsync(page);

            studio.AssertClean("two scroll regions in one workbench");
        });
    }

    [BrowserFact]
    public async Task A_short_result_leaves_the_content_above_the_window_bottom_and_the_room_below_is_what_follows_the_region()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-short-result", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql&sql=" + Uri.EscapeDataString(Statement + " limit 3")));
            await page.Locator("#ms-query-sql").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.Locator(".ms-query-run").First.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelectorAll('table.ms-query-grid tbody tr').length === 3", null, Wait);
            await page.WaitForFunctionAsync(RegionsMeasured, null, Wait);

            // The distance below the region is measured to the content's own bottom edge. That is right only while .ms-content is as tall as its
            // content (the main column is auto-placed in the auto row and the empty 1fr row takes the slack); a stretched content would put the
            // slack into the distance, and a region that shrank would then never grow back.
            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const region = document.querySelector('.ms-workbench-result .ms-workbench-scroll');
                    const content = document.querySelector('.ms-content');
                    const box = region.getBoundingClientRect();
                    const end = content.lastElementChild.getBoundingClientRect().bottom + parseFloat(getComputedStyle(content).paddingBottom);
                    return {
                        contentBottom: content.getBoundingClientRect().bottom,
                        innerHeight: window.innerHeight,
                        documentHeight: document.documentElement.scrollHeight,
                        below: parseFloat(region.style.getPropertyValue('--ms-workbench-below')),
                        following: end - box.bottom,
                        scrolls: region.scrollHeight > region.clientHeight,
                    };
                }
                """);
            Record($"short result: content bottom {m.GetProperty("contentBottom").GetDouble():0.#} of {m.GetProperty("innerHeight").GetDouble():0.#} px, room below {m.GetProperty("below").GetDouble():0.#}, what follows {m.GetProperty("following").GetDouble():0.#}");

            m.GetProperty("scrolls").GetBoolean().Should().BeFalse("a few rows fit: the page is shorter than the window");
            m.GetProperty("contentBottom").GetDouble().Should().BeLessThan(m.GetProperty("innerHeight").GetDouble() - 1, "the content is not stretched to the window");
            m.GetProperty("below").GetDouble().Should().BeInRange(m.GetProperty("following").GetDouble() - 1, m.GetProperty("following").GetDouble() + 1, "the room below is what follows the region and the content's bottom padding");

            studio.AssertClean("a short result");
        });
    }

    /// <summary>
    /// Waits for the regions to settle without knowing the formula: each region's written top equals its measured top and every height is the
    /// same for two frames running, for at most ninety frames; then counts the writes to either property of any region over sixty frames. On a
    /// script whose regions keep handing each other the height (the alternation this guards against) the heights change every frame, the wait
    /// ends after ninety frames as "not settled" and the test fails on that, not on a thirty-second timeout.
    /// </summary>
    private static async Task SettleAndStopWritingAsync(IPage page)
    {
        string settled = await page.EvaluateAsync<string>(
            """
            () => new Promise(resolve => {
                const regions = () => [...document.querySelectorAll('.ms-workbench-result .ms-workbench-scroll')];
                let last = '';
                let stable = 0;
                let frames = 0;
                const history = [];
                const tick = () => {
                    const list = regions();
                    const heights = list.map(r => Math.round(r.getBoundingClientRect().height)).join('/');
                    const tops = list.every(r => parseFloat(r.style.getPropertyValue('--ms-workbench-top')) === Math.ceil(r.getBoundingClientRect().top + window.scrollY));
                    history.push(heights);
                    stable = tops && heights === last ? stable + 1 : 0;
                    last = heights;
                    if (stable >= 2) { resolve('settled ' + heights); }
                    else if (++frames >= 90) { resolve('not settled: ' + history.slice(-6).join(' ')); }
                    else { requestAnimationFrame(tick); }
                };
                tick();
            })
            """);
        Record("regions " + settled);
        settled.Should().StartWith("settled", "the regions stop moving: a script whose regions swap heights never does");

        int writes = await page.EvaluateAsync<int>(
            """
            () => new Promise(resolve => {
                let writes = 0;
                const watcher = new MutationObserver(records => { writes += records.length; });
                for (const region of document.querySelectorAll('.ms-workbench-result .ms-workbench-scroll')) {
                    watcher.observe(region, { attributes: true, attributeFilter: ['style'] });
                }
                let frames = 0;
                const tick = () => { if (++frames >= 60) { watcher.disconnect(); resolve(writes); } else { requestAnimationFrame(tick); } };
                requestAnimationFrame(tick);
            })
            """);
        writes.Should().Be(0, "settled regions write neither property over sixty frames");
    }

    [BrowserFact]
    public async Task Two_overflowing_regions_in_two_workbenches_settle_and_stop_writing()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-two-workbenches", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await OpenConsoleAndRunAsync(studio);
            await page.WaitForFunctionAsync(RegionSettled, null, Wait);

            // The whole workbench again, after the first, with its own region (and the same 25 rows): the rule is per page, so the first workbench's
            // region does not count the second one's height in its room below.
            await page.EvaluateAsync(
                """
                () => {
                    const first = document.querySelector('[data-ms-workbench]');
                    const second = first.cloneNode(true);
                    for (const region of second.querySelectorAll('.ms-workbench-scroll')) { region.removeAttribute('style'); }
                    first.after(second);
                }
                """);
            (await page.EvaluateAsync<int>("() => document.querySelectorAll('[data-ms-workbench]').length")).Should().Be(2);

            await SettleAndStopWritingAsync(page);
            await page.WaitForFunctionAsync(TwoRegionsSettled, null, Wait);

            studio.AssertClean("two workbenches with a scroll region each");
        });
    }

    [BrowserFact]
    public async Task A_region_inside_a_closed_disclosure_takes_no_room_and_is_measured_when_it_opens()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-closed-region", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await OpenConsoleAndRunAsync(studio);
            await page.WaitForFunctionAsync(RegionSettled, null, Wait);
            double alone = await page.EvaluateAsync<double>("() => parseFloat(document.querySelector('.ms-workbench-result .ms-workbench-scroll').style.getPropertyValue('--ms-workbench-below'))");

            // A second region after the first, in a closed <details>: it has a box of its own size and takes no room, so the first region keeps
            // what follows it (the summary now included) and nothing of the closed region's height.
            await page.EvaluateAsync(
                """
                () => {
                    const first = document.querySelector('.ms-workbench-result .ms-workbench-scroll');
                    const second = first.cloneNode(true);
                    second.removeAttribute('style');
                    const fold = document.createElement('details');
                    fold.id = 'ms-probe-fold';
                    const summary = document.createElement('summary');
                    summary.textContent = 'More rows';
                    fold.append(summary, second);
                    first.after(fold);
                }
                """);
            await page.WaitForFunctionAsync(RegionsMeasured, null, Wait);

            JsonElement closed = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const regions = [...document.querySelectorAll('.ms-workbench-result .ms-workbench-scroll')];
                    return {
                        count: regions.length,
                        firstBelow: parseFloat(regions[0].style.getPropertyValue('--ms-workbench-below')),
                        secondBelow: regions[1].style.getPropertyValue('--ms-workbench-below'),
                        secondTop: regions[1].style.getPropertyValue('--ms-workbench-top'),
                        secondHeight: regions[1].getBoundingClientRect().height,
                    };
                }
                """);
            closed.GetProperty("count").GetInt32().Should().Be(2);
            closed.GetProperty("secondBelow").GetString().Should().BeEmpty("a region that takes no room is not measured");
            closed.GetProperty("secondTop").GetString().Should().BeEmpty();
            double firstBelow = closed.GetProperty("firstBelow").GetDouble();
            firstBelow.Should().BeGreaterThan(alone, "the summary follows the first region now");
            firstBelow.Should().BeLessThan(alone + 100, "and the closed region's own height does not: " + closed.GetProperty("secondHeight").GetDouble() + " px");
            Record($"closed region: room below the first {alone:0.#} -> {firstBelow:0.#} px, the closed region's box {closed.GetProperty("secondHeight").GetDouble():0.#} px");

            // Opening it changes the content's size, which asks for a pass that measures both, the later one first.
            await page.EvaluateAsync("() => { document.getElementById('ms-probe-fold').open = true; }");
            await page.WaitForFunctionAsync(TwoRegionsSettled, null, Wait);

            studio.AssertClean("a region in a closed disclosure");
        });
    }

    /// <summary>
    /// UX3-JSON-PREVIEW: the first body row's document, measured: how many rows lie wholly in the window, whether the document scrolls, and the
    /// first document's JSON row - its height against its line, its preview's height, and whether the count stands inside the row.
    /// </summary>
    private const string CollapsedRows =
        """
        (rowsSelector) => {
            const rows = [...document.querySelectorAll(rowsSelector)];
            const first = rows[0].querySelector('.ms-json-row');
            const row = first.getBoundingClientRect();
            const preview = first.querySelector('.ms-json-peek');
            const count = first.querySelector('.ms-json-count').getBoundingClientRect();
            return {
                wholly: rows.filter(r => { const b = r.getBoundingClientRect(); return b.top >= 0 && b.bottom <= window.innerHeight; }).length,
                documentScrolls: document.documentElement.scrollHeight > window.innerHeight,
                jsonRows: rows[0].querySelectorAll('[role=treeitem]').length,
                rowHeight: row.height,
                lineHeight: parseFloat(getComputedStyle(first).lineHeight),
                previewHeight: preview ? preview.getBoundingClientRect().height : -1,
                previewText: preview ? preview.textContent : '',
                previewCut: preview ? preview.scrollWidth > preview.clientWidth : false,
                countInside: count.left >= row.left && count.right <= row.right + 0.5 && count.width > 0,
                tableRowHeight: rows[0].getBoundingClientRect().height,
                idWidth: rows[0].querySelector('.ms-query-row-id').getBoundingClientRect().width,
                rowBackground: getComputedStyle(first).backgroundColor,
                cellBackground: getComputedStyle(rows[0].querySelector('.ms-query-row-document')).backgroundColor,
                rowBar: getComputedStyle(first).borderLeftColor,
                rowHasFocusClass: first.classList.contains('ms-json-row-focused'),
                documentWithFocus: document.querySelector('.ms-json-tree:focus-within') !== null,
                previewWidth: preview ? preview.getBoundingClientRect().width : -1,
                documentCellWidth: rows[0].querySelector('.ms-query-row-document').getBoundingClientRect().width,
            };
        }
        """;

    private async Task AssertCollapsedRowsAsync(StudioPage studio, string label, string url, string input, string rows, int atLeast)
    {
        await studio.Page.SetViewportSizeAsync(1440, 900);
        await studio.GoAsync(fixture.Root.StudioUrl(url));
        await studio.Page.Locator(input).WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
        await studio.Page.Locator(".ms-query-run").First.ClickAsync();
        await studio.Page.WaitForFunctionAsync($"() => document.querySelectorAll('{rows}').length >= 12", null, Wait);
        await studio.Page.WaitForFunctionAsync(RegionsMeasured, null, Wait);

        JsonElement e = await studio.Page.EvaluateAsync<JsonElement>(CollapsedRows, rows);
        int wholly = e.GetProperty("wholly").GetInt32();
        double rowHeight = e.GetProperty("rowHeight").GetDouble();
        double previewHeight = e.GetProperty("previewHeight").GetDouble();
        Record($"{label} collapsed: rows wholly in the window at 1440x900 {wholly}, json rows in the first document {e.GetProperty("jsonRows").GetInt32()}, "
            + $"table row {e.GetProperty("tableRowHeight").GetDouble():0.#} px, json row {rowHeight:0.#} px (line {e.GetProperty("lineHeight").GetDouble():0.#}), preview {previewHeight:0.#} px, "
            + $"id column {e.GetProperty("idWidth").GetDouble():0.#} px, document column {e.GetProperty("documentCellWidth").GetDouble():0.#} px, preview width {e.GetProperty("previewWidth").GetDouble():0.#} px, "
            + $"row fill {e.GetProperty("rowBackground").GetString()}, "
            + $"preview cut {e.GetProperty("previewCut").GetBoolean()}, preview: {e.GetProperty("previewText").GetString()}");

        wholly.Should().BeGreaterThanOrEqualTo(atLeast, "the first screen holds that many collapsed documents");
        e.GetProperty("documentScrolls").GetBoolean().Should().BeFalse("the document does not scroll: the result's region does");
        e.GetProperty("jsonRows").GetInt32().Should().Be(1, "a document starts collapsed: one JSON row");
        previewHeight.Should().BePositive("the first row has a preview");

        // Nothing is focused: the row that holds the roving tabindex is not drawn as selected (its fill is the cell's, its bar is not drawn).
        e.GetProperty("documentWithFocus").GetBoolean().Should().BeFalse("no tree has focus");
        e.GetProperty("rowHasFocusClass").GetBoolean().Should().BeTrue("the first row still holds the roving tabindex, which is what used to paint it");
        string rowFill = e.GetProperty("rowBackground").GetString()!;
        (rowFill == "rgba(0, 0, 0, 0)" || rowFill == e.GetProperty("cellBackground").GetString()).Should().BeTrue($"the row has no focused fill: {rowFill} against the cell's {e.GetProperty("cellBackground").GetString()}");
        e.GetProperty("rowBar").GetString().Should().BeOneOf("rgba(0, 0, 0, 0)", "transparent");
        rowHeight.Should().BeLessThanOrEqualTo(e.GetProperty("lineHeight").GetDouble() + 1, "the preview is one line: the JSON row is one line high");
        previewHeight.Should().BeLessThanOrEqualTo(rowHeight, "the preview is one line");
        e.GetProperty("countInside").GetBoolean().Should().BeTrue("the count stands inside the row, after the preview");

        studio.AssertClean(label + " rows collapsed");
    }

    [BrowserFact]
    public async Task The_where_clause_rows_start_collapsed_so_the_first_screen_holds_many_documents()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-where-collapsed", fixture.Root, "admin", async studio =>
            await AssertCollapsedRowsAsync(studio, "where", "postgres/query?mode=marten&type=customer", "#ms-query-where", "table.ms-query-marten-rows tbody tr", WhereFirstScreen));
    }

    [BrowserFact]
    public async Task The_linq_rows_start_collapsed_so_the_first_screen_holds_many_documents()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-linq-collapsed", fixture.Root, "admin", async studio =>
            await AssertCollapsedRowsAsync(studio, "linq", "postgres/query?mode=linq&type=customer", "#ms-query-linq-where", "table.ms-query-linq-rows tbody tr", LinqFirstScreen));
    }

    /// <summary>Measured 12 of each at 1440x900 (UX3-QUERY-ROWS; 10 before its boxes were two rows tall, 3 whole or in part before UX3-JSON-PREVIEW).</summary>
    private const int WhereFirstScreen = 11;

    private const int LinqFirstScreen = 11;

    /// <summary>
    /// UX3-QUERY-ROWS: a click on a collapsed row's preview opens it, the click that ends a drag over a preview while text is selected does not, and the
    /// focused look of a row is drawn while its viewer holds focus and not otherwise. The events of one circuit run in order, so that click on row 2 is proved
    /// not to have opened it by row 2 still being closed once the click on row 3 has been answered.
    /// </summary>
    /// <remarks>
    /// The selection is made by script and the click that ends a drag is dispatched, not made with the mouse: whether a mouse drag selects text is the
    /// platform's input stack (it did on Windows and selected nothing on the Linux runner), and what the studio owns is the guard, which reads only whether
    /// the selection is collapsed when the click arrives.
    /// </remarks>
    [BrowserFact]
    public async Task A_click_on_a_collapsed_rows_preview_opens_it_a_click_while_text_is_selected_does_not_and_only_the_focused_viewer_shows_its_row()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-row-click", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=marten&type=customer"));
            await page.Locator("#ms-query-where").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.Locator(".ms-query-run").First.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelectorAll('table.ms-query-marten-rows tbody tr').length >= 12", null, Wait);
            await page.WaitForFunctionAsync(RegionsMeasured, null, Wait);

            ILocator rows = page.Locator("table.ms-query-marten-rows tbody tr");
            ILocator row2 = rows.Nth(1);
            ILocator row3 = rows.Nth(2);
            (await row2.Locator(".ms-json-peek").EvaluateAsync<string>("e => getComputedStyle(e.closest('.ms-json-summary')).cursor")).Should().Be("pointer");

            // Row 2's preview text is selected, and the click a drag over it ends with arrives: the guard stops it before the server hears it.
            ILocator peek2 = row2.Locator(".ms-json-peek");
            await peek2.EvaluateAsync("e => { const r = document.createRange(); r.selectNodeContents(e); const s = window.getSelection(); s.removeAllRanges(); s.addRange(r); }");
            (await page.EvaluateAsync<string>("() => window.getSelection().toString()")).Should().NotBeEmpty("the preview's text is selected");
            await peek2.DispatchEventAsync("click");
            (await page.EvaluateAsync<string>("() => window.getSelection().toString()")).Should().NotBeEmpty("the stopped click leaves the selection as it was");

            // A click on row 3's preview (it collapses the selection first, so it is a plain click) opens row 3; the events run in order,
            // so when row 3 is open the drag over row 2 has been answered, and row 2 is still closed.
            await row3.Locator(".ms-json-peek").ClickAsync(new LocatorClickOptions { Position = new Position { X = 4, Y = 4 }, Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => document.querySelectorAll('table.ms-query-marten-rows tbody tr')[2].querySelector('[role=treeitem]').getAttribute('aria-expanded') === 'true'", null, Wait);
            (await row2.Locator("[role=treeitem]").First.GetAttributeAsync("aria-expanded")).Should().Be("false", "the click while text was selected did not open row 2");
            (await row2.Locator("[role=treeitem]").CountAsync()).Should().Be(1);
            ILocator root3 = row3.Locator("[role=treeitem]").First;
            (await root3.Locator(".ms-json-peek").CountAsync()).Should().Be(0, "the open root draws its brace, not its preview");

            // The focus half: the viewer that was clicked into shows its row focused (the fill and the primary bar) ...
            const string Look = "e => { const s = getComputedStyle(e); return { fill: s.backgroundColor, bar: s.borderLeftColor }; }";
            JsonElement focused = await root3.EvaluateAsync<JsonElement>(Look);
            Record($"focus look in the clicked viewer: fill {focused.GetProperty("fill").GetString()}, bar {focused.GetProperty("bar").GetString()}");
            focused.GetProperty("fill").GetString().Should().NotBe("rgba(0, 0, 0, 0)", "the focused row of a viewer that has focus is filled");
            focused.GetProperty("bar").GetString().Should().NotBe("rgba(0, 0, 0, 0)", "and barred");

            // ... and no other viewer does, while the roving tabindex still sits on every viewer's first row.
            (await row2.Locator("[role=treeitem]").First.EvaluateAsync<JsonElement>(Look)).GetProperty("fill").GetString().Should().Be("rgba(0, 0, 0, 0)", "row 2's viewer holds no focus");

            // Clicking outside takes the look away from the first one too.
            await page.Locator(".ms-page-title").First.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-json:focus-within') === null", null, Wait);
            (await root3.EvaluateAsync<JsonElement>(Look)).GetProperty("fill").GetString().Should().Be("rgba(0, 0, 0, 0)", "a viewer nobody is in shows no focused row");

            studio.AssertClean("opening a collapsed row by a click");
        });
    }

    /// <summary>
    /// UX3-QUERY-ROWS: the result's tab strip stays inside the content box at every narrow width, in LINQ mode (where it was cut on the left, under
    /// the rail), the where mode and the SQL console.
    /// </summary>
    [BrowserFact]
    public async Task The_result_tab_strip_stays_inside_the_content_box_at_narrow_widths_in_every_mode()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-tab-strip-narrow", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            (string Name, string Url, string Input)[] modes =
            [
                ("where", "postgres/query?mode=marten&type=customer", "#ms-query-where"),
                ("linq", "postgres/query?mode=linq&type=customer", "#ms-query-linq-where"),
                ("console", "postgres/query?mode=sql&sql=" + Uri.EscapeDataString(Statement), "#ms-query-sql"),
            ];

            foreach ((string name, string url, string input) in modes)
            {
                await page.SetViewportSizeAsync(1440, 900);
                await studio.GoAsync(fixture.Root.StudioUrl(url));
                await page.Locator(input).WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
                await page.Locator(".ms-query-run").First.ClickAsync();
                await page.Locator(".ms-workbench-tools .ms-query-tabs").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

                foreach (int width in NarrowWidths)
                {
                    await page.SetViewportSizeAsync(width, 900);
                    await page.WaitForFunctionAsync(RegionsMeasured, null, Wait);

                    JsonElement e = await page.EvaluateAsync<JsonElement>(
                        """
                        () => {
                            const content = document.querySelector('.ms-content');
                            const column = content.getBoundingClientRect();
                            const style = getComputedStyle(content);
                            const boxLeft = column.left + content.clientLeft + parseFloat(style.paddingLeft);
                            const boxRight = column.left + content.clientLeft + content.clientWidth - parseFloat(style.paddingRight);
                            const strip = document.querySelector('.ms-workbench-tools .ms-query-tabs').getBoundingClientRect();
                            const tabs = [...document.querySelectorAll('.ms-workbench-tools .ms-query-tab')].map(t => t.getBoundingClientRect());
                            return {
                                boxLeft, boxRight, left: strip.left, right: strip.right,
                                tabLeft: Math.min(...tabs.map(t => t.left)), tabRight: Math.max(...tabs.map(t => t.right)),
                            };
                        }
                        """);
                    double boxLeft = e.GetProperty("boxLeft").GetDouble(), boxRight = e.GetProperty("boxRight").GetDouble();
                    double left = e.GetProperty("left").GetDouble(), right = e.GetProperty("right").GetDouble();
                    double tabLeft = e.GetProperty("tabLeft").GetDouble(), tabRight = e.GetProperty("tabRight").GetDouble();
                    Record($"{name} tab strip at {width} px: strip [{left:0.#},{right:0.#}], tabs [{tabLeft:0.#},{tabRight:0.#}], content box [{boxLeft:0.#},{boxRight:0.#}]");

                    left.Should().BeGreaterThanOrEqualTo(boxLeft - 0.5, $"{name}: the tab strip starts inside the content box at {width} px");
                    right.Should().BeLessThanOrEqualTo(boxRight + 0.5, $"{name}: the tab strip ends inside the content box at {width} px");
                    tabLeft.Should().BeGreaterThanOrEqualTo(boxLeft - 0.5, $"{name}: every tab starts inside the content box at {width} px");
                    tabRight.Should().BeLessThanOrEqualTo(boxRight + 0.5, $"{name}: every tab ends inside the content box at {width} px");
                }
            }

            studio.AssertClean("the result's tab strip at narrow widths");
        });
    }

    /// <summary>What a detail page looks like now, in px: where its one main content starts, how tall the document is, and how many main contents are visible.</summary>
    private const string MeasureDetail =
        """
        () => {
            const mains = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility());
            const doc = document.documentElement;
            return {
                mainTop: mains.length === 0 ? -1 : mains[0].getBoundingClientRect().top,
                documentHeight: doc.scrollHeight,
                visibleMains: mains.length,
                title: document.querySelector('.ms-page-head .ms-page-title')?.textContent ?? '',
                identityBottom: (document.querySelector('.ms-page-identity') ?? document.querySelector('.ms-page-head')).getBoundingClientRect().bottom,
            };
        }
        """;

    /// <summary>
    /// UX3-DETAIL-DB: the Table page (a table of the sample's Quartz schema) leads with its tab. The tab, its one main content, starts within 300 px of the top of the
    /// window at 1440x900, the page has one visible main content, and the document does not scroll sideways at 390 px.
    /// </summary>
    [BrowserFact]
    public async Task The_table_page_leads_with_its_tab_within_300_px_and_does_not_scroll_sideways_at_390()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-table", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/database/object?schema=quartz&name=qrtz_triggers"));
            await page.Locator(".ms-page-head .ms-page-title").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.Locator(".ms-row-grid tbody tr.ms-row-item").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureDetail);
            double top = m.GetProperty("mainTop").GetDouble();
            Record($"table page (qrtz_triggers, 1440x900): main content top {top:0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px, visible mains {m.GetProperty("visibleMains").GetInt32()}");

            m.GetProperty("title").GetString().Should().Be("qrtz_triggers");
            m.GetProperty("visibleMains").GetInt32().Should().Be(1, "exactly one visible main content");
            top.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(300, "the tab starts on the first screen");

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the Table page at 390 px");

            studio.AssertClean("the Table page as a detail");
        });
    }

    /// <summary>
    /// UX3-DETAIL-DB: the Row page leads with the row's values: they start within 300 px of the top of the window at 1440x900, one main content is visible, and the document
    /// does not scroll sideways at 390 px.
    /// </summary>
    [BrowserFact]
    public async Task The_row_page_leads_with_its_values_within_300_px_and_does_not_scroll_sideways_at_390()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-row", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/database/object?schema=quartz&name=qrtz_triggers"));
            await page.Locator(".ms-row-grid tbody a.ms-row-open-link").First.ClickAsync(new LocatorClickOptions { Timeout = 30_000 });
            await page.WaitForURLAsync(static url => url.Contains("/database/row", StringComparison.Ordinal));
            await page.Locator("[data-ms-main] .ms-row-kv .ms-row-kv-row").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureDetail);
            double top = m.GetProperty("mainTop").GetDouble();
            Record($"row page (qrtz_triggers, 1440x900): main content top {top:0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px, visible mains {m.GetProperty("visibleMains").GetInt32()}");

            m.GetProperty("title").GetString().Should().StartWith("qrtz_triggers (", "the h1 says which row it is: the table, then its key");
            m.GetProperty("visibleMains").GetInt32().Should().Be(1, "exactly one visible main content");
            top.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(300, "the values start on the first screen");

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the Row page at 390 px");

            studio.AssertClean("the Row page as a detail");
        });
    }

    // ------------------------------------------------------------------------------------------------
    // UX3-DETAIL-STORE (D55): the detail shape - the Stream, Time travel and Document pages
    // ------------------------------------------------------------------------------------------------

    private static async Task<(double MainTop, double DocHeight)> MeasureDetailAsync(StudioPage studio, string name)
    {
        JsonElement m = await studio.Page.EvaluateAsync<JsonElement>(MeasureDetail);
        double top = m.GetProperty("mainTop").GetDouble();
        double height = m.GetProperty("documentHeight").GetDouble();
        Record($"{name}: main content top {top:0.#} px, identity line bottom {m.GetProperty("identityBottom").GetDouble():0.#} px, document height {height:0.#} px, visible main contents {m.GetProperty("visibleMains").GetInt32()}");
        m.GetProperty("visibleMains").GetInt32().Should().Be(1, name + ": one main content");
        return (top, height);
    }

    [BrowserFact]
    public async Task The_stream_page_starts_its_timeline_under_one_identity_line()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-stream", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/events/streams/s?id=" + SampleDataSeeder.TypedOrderStreamId(1)));
            await page.Locator(".ms-stream-timeline-pane .ms-event-card").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            (double top, _) = await MeasureDetailAsync(studio, "stream (was 654)");
            top.Should().BeLessThanOrEqualTo(200, "the timeline starts within 200 px of the top, the plan's target");

            // The title is the stream's identity: the h1 is "Stream" and the id, drawn, with its copy button beside the heading and not in it.
            (await page.Locator("h1").InnerTextAsync()).Should().Contain("Stream").And.Contain(SampleDataSeeder.TypedOrderStreamId(1).ToString());
            (await page.Locator("h1").IsVisibleAsync()).Should().BeTrue("the heading is drawn");
            (await page.Locator(".ms-page-head-title > .ms-copy-button").CountAsync()).Should().Be(1);
            (await page.Locator("h1 button").CountAsync()).Should().Be(0);
            (await page.Locator("#ms-stream-more-button").CountAsync()).Should().Be(1);

            // The menu opens over the page and holds the two writes; the page keeps no section of them.
            await page.Locator("#ms-stream-more-button").ClickAsync();
            await page.Locator("#ms-stream-more-item-0").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });
            (await page.Locator(".ms-stream-more .ms-menu-item-label").AllInnerTextsAsync()).Select(static x => x.Trim()).Should().Equal("Archive…", "Compact…");
            await page.Keyboard.PressAsync("Escape");

            await page.SetViewportSizeAsync(390, 800);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the stream page at 390 px");

            studio.AssertClean("opening the stream page");
        });
    }

    [BrowserFact]
    public async Task The_time_travel_page_starts_its_stepper_under_one_identity_line()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-stepper", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);

            // A typed order stream, an aggregate type to step it into, and then the stepper through the panel's own link.
            await studio.GoAsync(fixture.Root.StudioUrl("marten/events/streams/s?id=" + SampleDataSeeder.TypedOrderStreamId(1)));
            await page.Locator("#ms-time-travel-type").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.Locator("#ms-time-travel-type").SelectOptionAsync(new SelectOptionValue { Index = 1 });
            await studio.WaitForLocationAsync("location.search.includes('agg=')");
            await page.Locator("a.ms-time-travel-step").ClickAsync();
            await studio.WaitForLocationAsync("location.pathname.endsWith('/events/streams/step')");
            await page.Locator(".ms-stepper-steps-item").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            (double top, _) = await MeasureDetailAsync(studio, "stepper");
            top.Should().BeLessThanOrEqualTo(300, "the stepper starts within 300 px of the top");

            (await page.Locator("h1").InnerTextAsync()).Should().Contain("Step through a stream").And.Contain(SampleDataSeeder.TypedOrderStreamId(1).ToString());
            (await page.Locator(".ms-page-head-title > .ms-copy-button").CountAsync()).Should().Be(1);
            (await page.Locator(".ms-about").IsHiddenAsync()).Should().BeTrue("the explanations are closed until asked for");
            await page.Locator(".ms-about-toggle").ClickAsync();
            (await page.Locator(".ms-about").InnerTextAsync()).Should().Contain("Each step is the aggregate as");

            await page.SetViewportSizeAsync(390, 800);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the stepper at 390 px");

            studio.AssertClean("opening the stepper");
        });
    }

    [BrowserFact]
    public async Task The_document_page_starts_its_json_under_one_identity_line_and_downloads_from_the_viewer()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-document", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/documents/customer/doc?id=" + SampleDataSeeder.CustomerId(1)));
            await page.Locator(".ms-doc-detail-json .ms-json").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            (double top, _) = await MeasureDetailAsync(studio, "document");
            top.Should().BeLessThanOrEqualTo(300, "the document starts within 300 px of the top");

            (await page.Locator("h1").InnerTextAsync()).Should().Contain("Document").And.Contain(SampleDataSeeder.CustomerId(1).ToString());
            (await page.Locator(".ms-page-head-title .ms-copy-button, .ms-page-head-title .ms-copy-badge").CountAsync()).Should().Be(0, "the Copy menu has Copy id");

            // One Download, the viewer's: none in the header.
            (await page.Locator(".ms-page-head-actions").GetByText("Download").CountAsync()).Should().Be(0);
            (await page.Locator("[data-ms-main]").GetByText("Download").CountAsync()).Should().BeGreaterThan(0, "the viewer's own toolbar");

            // Delete is an item of the menu, and opens the dialog that confirms it.
            await page.Locator("#ms-doc-more-button").ClickAsync();
            await page.Locator("#ms-doc-more-item-0").ClickAsync();
            await page.Locator("dialog.ms-confirm-overlay").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.Locator(".ms-confirm-actions button", new PageLocatorOptions { HasTextString = "Cancel" }).ClickAsync();

            await page.SetViewportSizeAsync(390, 800);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the document page at 390 px");

            studio.AssertClean("opening the document page");
        });
    }

    // ---- UX3-LISTS-STORE (D55): the store kit's list pages --------------------------------------------------------------------------

    /// <summary>Where the page's main content starts, and how tall the document is: the one visible main content, its top in the window, the document's height.</summary>
    private const string MeasureListPage =
        """
        () => {
            const mains = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility());
            const main = mains[0];
            return {
                visibleMains: mains.length,
                top: main ? main.getBoundingClientRect().top : -1,
                documentHeight: document.documentElement.scrollHeight,
                title: document.querySelector('.ms-page-header h1.ms-page-title')?.textContent.trim() ?? '',
                collection: [...document.querySelectorAll('.ms-doc-collection > *')].map(e => (e.className || e.tagName.toLowerCase()).toString().split(' ')[0] + ' ' + Math.round(e.getBoundingClientRect().top) + '-' + Math.round(e.getBoundingClientRect().bottom)).join(', '),
                above: [...document.querySelectorAll('.ms-page > *')].map(e => (e.className || e.tagName.toLowerCase()).toString().split(' ')[0] + ' ' + Math.round(e.getBoundingClientRect().top) + '-' + Math.round(e.getBoundingClientRect().bottom)).join(', '),
            };
        }
        """;

    /// <summary>
    /// One store-kit list page at 1440x900: its shared header is drawn, exactly one main content is visible and it starts within 300 px of the top of the
    /// window; then at 390 px the document does not scroll sideways. What is asserted is the shared header's title, exactly one visible main content, its
    /// top within 300 px, no sideways scroll, and that each notice named by <paramref name="notices" /> is visible. Every position is also recorded, with its
    /// siblings above it, so a different font on CI can be read from the output; the numbers vary with the font and only the 300 px limit is a rule.
    /// </summary>
    private async Task AssertListPageAsync(string name, string address, string waitFor, string title, string? notices = null)
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-list-" + name, fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl(address));
            await page.WaitForFunctionAsync(waitFor, null, Wait);

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureListPage);
            double top = m.GetProperty("top").GetDouble();
            Record($"{name}: page children (top-bottom): {m.GetProperty("above").GetString()}");
            if (m.GetProperty("collection").GetString() is { Length: > 0 } collection)
            {
                Record($"{name}: collection children (top-bottom): {collection}");
            }

            Record($"{name}: main content top {top:0.#} px at 1440x900, document {m.GetProperty("documentHeight").GetDouble():0.#} px tall, {m.GetProperty("visibleMains").GetInt32()} visible main content(s)");

            m.GetProperty("title").GetString().Should().Be(title, "the page draws the shared header");
            m.GetProperty("visibleMains").GetInt32().Should().Be(1, "a page has exactly one main content");
            top.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(300, "the list starts on the first screen, with only its own controls above it");

            if (notices is not null)
            {
                JsonElement seen = await page.EvaluateAsync<JsonElement>(
                    "(selector) => { const found = [...document.querySelectorAll(selector)]; return { count: found.length, visible: found.filter(e => e.checkVisibility()).length }; }",
                    notices);
                Record($"{name}: notices '{notices}': {seen.GetProperty("visible").GetInt32()} visible of {seen.GetProperty("count").GetInt32()}");
                seen.GetProperty("count").GetInt32().Should().BeGreaterThan(0, $"the sample shows at least one of '{notices}' on the {name} page");
                seen.GetProperty("visible").GetInt32().Should().Be(seen.GetProperty("count").GetInt32(), $"every notice '{notices}' on the {name} page is visible as it stands");
            }

            await page.SetViewportSizeAsync(390, 800);
            await page.WaitForFunctionAsync("() => document.querySelector('[data-ms-main]') !== null", null, Wait);
            await studio.AssertNoSidewaysScrollAsync($"the {name} page at 390 px");

            studio.AssertClean($"the {name} page");
        });
    }

    [BrowserFact]
    public Task The_documents_list_starts_within_300_px_and_does_not_scroll_sideways_at_390_px() =>
        AssertListPageAsync("documents", "marten/documents/customer?size=10", "() => document.querySelector('.ms-doc-table tbody tr') !== null", "Documents");

    [BrowserFact]
    public Task The_streams_list_starts_within_300_px_and_does_not_scroll_sideways_at_390_px() =>
        AssertListPageAsync("streams", "marten/events/streams", "() => document.querySelector('[data-ms-main] table tbody tr') !== null", "Streams");

    [BrowserFact]
    public Task The_event_types_list_starts_within_300_px_and_does_not_scroll_sideways_at_390_px() =>
        AssertListPageAsync("event-types", "marten/events/types", "() => document.querySelector('[data-ms-main] table tbody tr') !== null", "Event types");

    [BrowserFact]
    public Task The_tenants_list_starts_within_300_px_and_does_not_scroll_sideways_at_390_px() =>
        AssertListPageAsync("tenants", "marten/tenants", "() => document.querySelector('[data-ms-main] table tbody tr') !== null", "Tenants", ".ms-tenants-notes > p");

    [BrowserFact]
    public Task The_stores_list_starts_within_300_px_and_does_not_scroll_sideways_at_390_px() =>
        AssertListPageAsync("stores", "marten/stores", "() => document.querySelector('[data-ms-main] table tbody tr') !== null", "Stores");

    [BrowserFact]
    public Task The_event_feed_starts_within_300_px_and_does_not_scroll_sideways_at_390_px() =>
        AssertListPageAsync("feed", "marten/events/feed", "() => document.querySelector('[data-ms-main] .ms-timeline-item, .ms-timeline[data-ms-main] .ms-timeline-item') !== null", "Event feed", ".ms-follow-bar");

    /// <summary>
    /// UX3-HEALTH (D55): the Health page is a report. At 1440x900 its findings, one folded row each, are its main content and start within
    /// 300 px of the top; none is open; the page is short while they are folded; and at 390 px the document does not scroll sideways.
    /// Exact pixels are recorded, not asserted: they are one font's.
    /// </summary>
    [BrowserFact]
    public async Task The_health_page_leads_with_its_findings_folded_and_the_document_does_not_scroll_sideways_at_390()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-health", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/health"));
            await page.Locator("[data-ms-main] details.ms-finding-row").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-health .ms-loading-spinner') === null && document.querySelector('.ms-health-checks') !== null", null, Wait);

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const main = document.querySelector('[data-ms-main]');
                    const rows = [...main.querySelectorAll('details.ms-finding-row')];
                    const checks = document.querySelector('.ms-health-checks');
                    return {
                        mains: document.querySelectorAll('[data-ms-main]').length,
                        mainTop: main.getBoundingClientRect().top,
                        mainHeight: main.getBoundingClientRect().height,
                        rows: rows.length,
                        open: rows.filter(r => r.open).length,
                        headings: main.querySelectorAll('summary h3.ms-finding-heading').length,
                        checksTop: checks.getBoundingClientRect().top + window.scrollY,
                        documentHeight: document.documentElement.scrollHeight,
                        buttonsAboveMain: [...document.querySelectorAll('.ms-health button, .ms-health a')]
                            .filter(e => e.getBoundingClientRect().bottom <= main.getBoundingClientRect().top && !e.closest('.ms-page-head') && !e.closest('.ms-alert')).length,
                    };
                }
                """);

            double mainTop = m.GetProperty("mainTop").GetDouble();
            int rows = m.GetProperty("rows").GetInt32();
            Record($"health: main content top {mainTop:0.#} px (was 1,199 for the first finding), {rows} rows, {m.GetProperty("open").GetInt32()} open, main height {m.GetProperty("mainHeight").GetDouble():0.#}, status table top {m.GetProperty("checksTop").GetDouble():0.#}, document height {m.GetProperty("documentHeight").GetDouble():0.#} px (was 9,457)");

            m.GetProperty("mains").GetInt32().Should().Be(1, "one main content");
            mainTop.Should().BeLessThanOrEqualTo(300, "the findings start within 300 px of the top at 1440x900");
            rows.Should().BePositive("the sample has findings");
            m.GetProperty("open").GetInt32().Should().Be(0, "a finding is folded until the visitor, or an address, opens it");
            m.GetProperty("headings").GetInt32().Should().Be(rows, "each finding is still a heading, so a screen reader moves between them");
            m.GetProperty("buttonsAboveMain").GetInt32().Should().Be(0, "only the page's own header stands above the findings");

            // An h3 inside a summary whose own box is `display: contents` must still be a heading to a screen reader. Playwright's GetByRole uses its
            // own role engine (implicit ARIA roles, and it skips what is hidden), which is not the browser's accessibility tree and is no screen
            // reader: it asks whether the markup still reads as one level-3 heading per finding row, not whether any particular assistive technology
            // announces it.
            (await page.Locator("[data-ms-main]").GetByRole(AriaRole.Heading, new() { Level = 3 }).CountAsync())
                .Should().Be(rows, "each finding row is a heading in the accessibility tree");

            // A count in the header opens the row it leads to and puts focus on its summary: the browser raises no navigation event for a link that
            // only adds a fragment to the current address, so the link carries its own click.
            ILocator count = page.Locator(".ms-page-head a.ms-fact-link").First;
            string href = (await count.GetAttributeAsync("href"))!;
            string target = href[(href.IndexOf('#', StringComparison.Ordinal) + 1)..];
            await count.ClickAsync();
            await page.WaitForFunctionAsync(
                "id => { const row = document.getElementById(id); return row !== null && row.open && document.activeElement === row.querySelector(':scope > summary'); }",
                target,
                Wait);

            // A row opens in place, and what it holds is the card's: the explanation, the evidence, and Mute.
            ILocator first = page.Locator("[data-ms-main] details.ms-finding-row").First;
            if ((await first.GetAttributeAsync("open")) is null)
            {
                await first.Locator(":scope > summary").ClickAsync();
            }

            (await first.GetAttributeAsync("open")).Should().NotBeNull();
            (await first.Locator(".ms-health-why").IsVisibleAsync()).Should().BeTrue();
            (await first.Locator(".ms-health-mute").IsVisibleAsync()).Should().BeTrue();

            // Every row open, so the longest content is what the narrow window is measured with.
            ILocator folded = page.Locator("[data-ms-main] details.ms-finding-row:not([open]) > summary");
            while (await folded.CountAsync() > 0)
            {
                await folded.First.ClickAsync();
            }

            (await page.Locator("[data-ms-main] details.ms-finding-row:not([open])").CountAsync()).Should().Be(0);

            await page.SetViewportSizeAsync(390, 844);
            await page.WaitForFunctionAsync("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the Health page at 390 px");

            studio.AssertClean("the Health page's anatomy");
        });
    }

    // -----------------------------------------------------------------------------------------------------------------------
    // UX3-OVERVIEWS (D55): the store overview as a monitor
    // -----------------------------------------------------------------------------------------------------------------------

    /// <summary>The numbers the overview scenarios measure: the main content's top, the document's height, its sideways scroll, and each fact against its line.</summary>
    private const string MeasureOverview =
        """
        () => {
            const main = document.querySelector('[data-ms-main]');
            const lines = [...document.querySelectorAll('.ms-fact-line')];
            const facts = lines.flatMap(line => {
                const box = line.getBoundingClientRect();
                const items = [...line.querySelectorAll('.ms-fact')].map(f => ({ f, r: f.getBoundingClientRect() }));
                const rowStart = Math.min(...items.map(x => x.r.left));
                return items.map(({ f, r }) => {
                    const dot = parseFloat(getComputedStyle(f, '::before').left);
                    return {
                        text: f.textContent.trim().replace(/\s+/g, ' '),
                        overflow: r.right - box.right,
                        startsRow: Math.abs(r.left - rowStart) < 1,
                        dotLeftOfLine: (r.left + dot) - box.left,
                    };
                });
            });
            return {
                mainTop: main === null ? -1 : main.getBoundingClientRect().top,
                mains: [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility()).length,
                documentHeight: document.documentElement.scrollHeight,
                documentOverflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
                tileTops: [...document.querySelectorAll('.ms-stat-tile')].map(t => t.getBoundingClientRect().top),
                facts,
            };
        }
        """;

    private static async Task WaitForOverviewAsync(StudioPage studio)
    {
        await studio.Page.Locator("h1.ms-page-title", new PageLocatorOptions { HasTextString = "Overview" }).WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
        await studio.Page.Locator("[data-ms-main]").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

        // The Health tile says "checking" until the advisor has answered, and the store's own facts arrive with its card: the page is measured when both are in.
        await studio.Page.WaitForFunctionAsync(
            """
            () => {
                const t = [...document.querySelectorAll('.ms-stat-tile')].find(x => x.textContent.includes('Health'));
                const v = t?.querySelector('.ms-stat-tile-value');
                return v !== undefined && v !== null && v.textContent.trim() !== 'checking'
                    && [...document.querySelectorAll('.ms-fact-label')].some(x => /^databases?$/.test(x.textContent.trim()));
            }
            """,
            null,
            Wait);
    }

    [BrowserFact]
    public async Task The_store_overview_leads_with_its_main_content_within_300_px_at_1440_and_does_not_scroll_sideways()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-overview", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await WaitForOverviewAsync(studio);

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            double top = m.GetProperty("mainTop").GetDouble();
            Record($"overview at 1440x900: main content top {top:0.#} px (was 624 on the Marten overview), document height {m.GetProperty("documentHeight").GetDouble():0.#} px, visible mains {m.GetProperty("mains").GetInt32()}");

            top.Should().BeInRange(0, 300, "the main content starts within 300 px of the top");
            m.GetProperty("mains").GetInt32().Should().Be(1, "one main content");

            // The row of what needs attention is one row: every tile has the same top (nothing else measures it).
            double[] tileTops = [.. m.GetProperty("tileTops").EnumerateArray().Select(static x => x.GetDouble())];
            TestContext.Current.TestOutputHelper?.WriteLine($"Marten overview tile tops: {string.Join(", ", tileTops.Select(static x => x.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)))}");
            tileTops.Should().OnlyContain(x => Math.Abs(x - tileTops[0]) < 0.5, "every tile of the row of what needs attention has the same top");

            // What needs attention is a row of links above the facts, and no tile is a card any more.
            (await page.Locator(".ms-stat-tile").CountAsync()).Should().BeGreaterThanOrEqualTo(3);
            (await page.Locator(".ms-stat-card, .ms-stat-link").CountAsync()).Should().Be(0);

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            JsonElement narrow = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            Record($"overview at 390x900: document sideways scroll {narrow.GetProperty("documentOverflow").GetDouble():0.#} px");
            narrow.GetProperty("documentOverflow").GetDouble().Should().BeLessThanOrEqualTo(0, "the document does not scroll sideways at 390 px");

            studio.AssertClean("the store overview");
        });
    }

    [BrowserFact]
    public async Task The_longest_fact_of_the_store_overview_stays_on_its_line_at_375_px_and_a_wrapped_row_starts_with_no_dot()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-overview-facts", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(375, 800);
            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await WaitForOverviewAsync(studio);

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            JsonElement[] facts = [.. m.GetProperty("facts").EnumerateArray()];
            facts.Should().NotBeEmpty();

            JsonElement longest = facts.OrderByDescending(static x => x.GetProperty("text").GetString()!.Length).First();
            Record($"overview at 375 px: {facts.Length} facts, the longest \"{longest.GetProperty("text").GetString()}\" overflows its line by {longest.GetProperty("overflow").GetDouble():0.#} px, document sideways scroll {m.GetProperty("documentOverflow").GetDouble():0.#} px");

            foreach (JsonElement fact in facts)
            {
                fact.GetProperty("overflow").GetDouble().Should().BeLessThanOrEqualTo(0.5, $"the fact \"{fact.GetProperty("text").GetString()}\" ends inside its line");

                if (fact.GetProperty("startsRow").GetBoolean())
                {
                    fact.GetProperty("dotLeftOfLine").GetDouble().Should().BeLessThanOrEqualTo(0.5, $"the dot before \"{fact.GetProperty("text").GetString()}\", which starts a row, is outside the line's box where it is clipped");
                }
            }

            m.GetProperty("documentOverflow").GetDouble().Should().BeLessThanOrEqualTo(0);
            studio.AssertClean("the store overview at 375 px");
        });
    }

    /// <summary>
    /// UX3-CONNECTION: the Connection page leads with its report: the main content is the closed "Worth a look" rows and then the settings, and it starts within 300 px of the
    /// top of the window at 1440x900 (only the identity line stands above it; the settings section itself starts lower, which is recorded). The page has one visible main content,
    /// a closed row opens in place, and at 390 px the document does not scroll sideways and no fact of the identity line is clipped.
    /// </summary>
    [BrowserFact]
    public async Task The_connection_page_leads_with_its_report_within_300_px_and_does_not_scroll_sideways_or_clip_a_fact_at_390()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-connection", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/database/connection"));
            await page.Locator("#conn-settings tbody tr").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.Locator("#conn-observed dt").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureDetail);
            double top = m.GetProperty("mainTop").GetDouble();
            int rows = await page.Locator("#conn-worth details.ms-finding-row").CountAsync();
            Record($"connection page (1440x900): main content top {top:0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px, visible mains {m.GetProperty("visibleMains").GetInt32()}, worth-a-look rows {rows}");

            string tops = await page.EvaluateAsync<string>(
                "() => ['.ms-db-breadcrumb', '.ms-page-head', '.ms-page-identity', '#conn-worth', '#conn-worth > h2', '#conn-worth > details', '#conn-worth > p', '#conn-worth > .ms-collapsible', '.ms-conn-unreadable', '#conn-settings', '#conn-settings .ms-conn-toolbar', '#conn-settings .ms-conn-group']"
                + ".map(q => [...document.querySelectorAll(q)].map(e => q + ' ' + Math.round(e.getBoundingClientRect().top) + '+' + Math.round(e.getBoundingClientRect().height)).join(' | ')).filter(x => x).join('; ')");
            Record("connection page layout: " + tops);

            m.GetProperty("title").GetString().Should().Be("Connection");
            m.GetProperty("visibleMains").GetInt32().Should().Be(1, "exactly one visible main content");
            top.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(300, "the report starts on the first screen");

            // A row opens in place, with what it holds, and the page stays where it is. The sample has findings to open: a sample with none would make this a test of nothing.
            rows.Should().BeGreaterThan(0, "the sample's connection has things worth a look");
            ILocator first = page.Locator("#conn-worth > details.ms-finding-row").First;
            (await first.GetAttributeAsync("open")).Should().BeNull("a finding is one closed line");
            await first.Locator("summary").ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('#conn-worth > details.ms-finding-row').open", null, Wait);

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the Connection page at 390 px");
            await AssertNoFactClippedAsync(page, "the Connection page at 390 px");

            studio.AssertClean("the Connection page as a report");
        });
    }

    /// <summary>
    /// The identity line's facts at a narrow width: no fact is wider than its own box, and no value ends past the right edge of its line. One
    /// value is first made longer than any line (a sample's own values may be short on a set-up where the server sees a loopback peer), so
    /// the check fails on a stylesheet that clips, whatever the data.
    /// </summary>
    private static async Task AssertNoFactClippedAsync(IPage page, string where)
    {
        (await page.EvaluateAsync<bool>("() => { const v = document.querySelector('.ms-fact-line .ms-fact-value'); if (!v) return false; v.textContent += '/' + 'x'.repeat(120); return true; }"))
            .Should().BeTrue(where + " has a fact value to lengthen");

        JsonElement r = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const facts = [...document.querySelectorAll('.ms-fact')];
                const clipped = facts.filter(f => f.scrollWidth > f.clientWidth + 1).map(f => f.textContent.trim());
                const past = facts.filter(f => {
                    const line = f.closest('.ms-fact-line').getBoundingClientRect();
                    const value = f.querySelector('.ms-fact-value').getBoundingClientRect();
                    return value.right > line.right + 1;
                }).map(f => f.textContent.trim());
                return { count: facts.length, clipped, past };
            }
            """);

        r.GetProperty("count").GetInt32().Should().BeGreaterThan(0, where + " has facts to measure");
        r.GetProperty("clipped").GetArrayLength().Should().Be(0, where + ": no fact is clipped, but " + r.GetProperty("clipped"));
        r.GetProperty("past").GetArrayLength().Should().Be(0, where + ": no value ends past its line, but " + r.GetProperty("past"));
    }

    /// <summary>
    /// UX3-CONNECTION fixes: an address that names a note card of the Connection page opens the closed "Good to know" fold and the card, and brings the card into the window.
    /// </summary>
    [BrowserFact]
    public async Task An_address_naming_a_note_card_opens_the_fold_and_the_card_and_scrolls_to_it()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-connection-note", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/database/connection"));
            await page.Locator("#conn-settings tbody tr").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            // Which notes the server earns depends on how it is reached (a socket host, a pooler, the server's own timeout): a local Docker
            // gives the sample a note card in the "Good to know" fold, CI's runner may give it none. The address path is the same either way,
            // so with no note card the test names a "Worth a look" card, which starts closed too; the fold's own opening is proved in bUnit.
            ILocator notes = page.Locator("#conn-worth > .ms-collapsible details.ms-finding-row");
            bool inFold = await notes.CountAsync() > 0;
            ILocator card = inFold ? notes.First : page.Locator("#conn-worth details.ms-finding-row").First;
            string id = (await card.GetAttributeAsync("id", new LocatorGetAttributeOptions { Timeout = 30_000 }))!;
            id.Should().StartWith("conn-card-", "the sample has a card to name");
            Record($"connection note card: {id}, in the folded notes: {inFold}");
            (await card.GetAttributeAsync("open")).Should().BeNull("the card starts closed");
            if (inFold)
            {
                (await page.Locator("#conn-worth > .ms-collapsible").GetAttributeAsync("open")).Should().BeNull("the fold starts closed");
            }

            await studio.GoAsync(fixture.Root.StudioUrl("postgres/database/connection#" + id));
            try
            {
                // Scrolled to, a card's top is 0 give or take a fraction of a pixel (CI's Linux layout put it at -0.19), so the window test allows under a pixel.
                await page.WaitForFunctionAsync(
                    "(id) => { const c = document.getElementById(id); const f = c && c.closest('.ms-collapsible'); return !!c && c.open && (!f || f.open) && c.getBoundingClientRect().top > -1 && c.getBoundingClientRect().top < window.innerHeight; }",
                    id,
                    Wait);
            }
            catch (TimeoutException)
            {
                // What the page held when the wait ran out, so a failure on a slower machine says which part of the condition did not hold.
                string held = await page.EvaluateAsync<string>(
                    "(id) => { const c = document.getElementById(id); const f = c && c.closest('.ms-collapsible'); return 'url ' + location.href + '; card ' + (c ? 'open=' + c.open + ' top=' + c.getBoundingClientRect().top : 'absent') + '; fold ' + (f ? f.open : 'none') + '; rows ' + [...document.querySelectorAll('#conn-worth details.ms-finding-row')].map(d => d.id).join(','); }",
                    id);
                throw new InvalidOperationException("The card the address names was not revealed: " + held);
            }

            studio.AssertClean("an address that names a note card");
        });
    }

    /// <summary>
    /// UX3-CONNECTION: Relationships leads with its diagram. With the page's explanations in its About, the diagram starts within 300 px of the top of the window at 1440x900, the
    /// page has one visible main content, and the document does not scroll sideways at 390 px.
    /// </summary>
    [BrowserFact]
    public async Task The_relationships_page_leads_with_its_diagram_within_300_px_and_does_not_scroll_sideways_at_390()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-relationships", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/relationships"));
            await page.Locator("[data-ms-main] .ms-graph").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureDetail);
            double top = m.GetProperty("mainTop").GetDouble();
            Record($"relationships page (1440x900): main content top {top:0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px, visible mains {m.GetProperty("visibleMains").GetInt32()}");

            m.GetProperty("title").GetString().Should().Be("Relationships");
            m.GetProperty("visibleMains").GetInt32().Should().Be(1, "exactly one visible main content");
            top.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(300, "the diagram starts on the first screen");

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the Relationships page at 390 px");

            studio.AssertClean("the Relationships page");
        });
    }

    /// <summary>
    /// UX3-PROJECTIONS (D55), in a real browser against the sample host: the Projections page starts its table in the first screen (it was at 634 px: the
    /// daemon card, its buttons, its notes and the footnote stood above it), has one main content, and has no sideways scroll of the document at 390 px.
    /// </summary>
    [BrowserFact]
    public async Task The_projections_table_starts_in_the_first_screen_and_the_document_does_not_scroll_sideways()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-projections", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/projections"));
            await page.WaitForFunctionAsync("() => document.querySelectorAll('table.ms-projections-table tbody tr').length > 0", null, Wait);

            JsonElement e = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const mains = [...document.querySelectorAll('[data-ms-main]')].filter(x => x.checkVisibility());
                    const status = document.querySelector('.ms-daemon-status').getBoundingClientRect();
                    return {
                        mains: mains.length,
                        top: mains[0].getBoundingClientRect().top,
                        statusBottom: status.bottom,
                        height: document.documentElement.scrollHeight,
                        rows: document.querySelectorAll('table.ms-projections-table tbody tr').length,
                        panelOpen: document.querySelector('details.ms-collapsible[data-ms-remember="projections/daemon"]').open,
                    };
                }
                """);
            double top = e.GetProperty("top").GetDouble();
            Record($"projections at 1440x900: table top {top:0.#} px (was 634), status line bottom {e.GetProperty("statusBottom").GetDouble():0.#}, document height {e.GetProperty("height").GetInt32()} px, {e.GetProperty("rows").GetInt32()} rows");

            e.GetProperty("mains").GetInt32().Should().Be(1, "one main content");
            top.Should().BeLessThanOrEqualTo(300, "the table starts in the first screen");
            e.GetProperty("panelOpen").GetBoolean().Should().BeFalse("the daemon's controls are folded until the visitor opens them");

            // The rare action is in the row's menu, and opens the confirmation it always did.
            await page.Locator(".ms-projection-row .ms-menu-button > button").First.ClickAsync();
            (await page.Locator(".ms-projection-row .ms-menu-item").First.IsVisibleAsync()).Should().BeTrue("the menu opens");
            await page.Keyboard.PressAsync("Escape");

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth", null, Wait);
            JsonElement narrow = await page.EvaluateAsync<JsonElement>("() => ({ scrollWidth: document.documentElement.scrollWidth, clientWidth: document.documentElement.clientWidth })");
            Record($"projections at 390 px: document scrollWidth {narrow.GetProperty("scrollWidth").GetInt32()} of {narrow.GetProperty("clientWidth").GetInt32()}");
            narrow.GetProperty("scrollWidth").GetInt32().Should().BeLessThanOrEqualTo(narrow.GetProperty("clientWidth").GetInt32(), "the document does not scroll sideways");

            studio.AssertClean("the projections page");
        });
    }

    /// <summary>
    /// UX3-PROJECTIONS (D55): the parked identities page has its intro in an About (so the first content is the list, or its empty state), and the document
    /// does not scroll sideways at 390 px. The sample parks nothing, so the page is measured on its empty state; the table's <c>data-ms-main</c> is held by the
    /// component tests, where rows can be made.
    /// </summary>
    [BrowserFact]
    public async Task The_parked_identities_page_leads_with_its_list_and_the_document_does_not_scroll_sideways()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-parked", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/projections/parked?projection=DailySales"));
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-parked-identities .ms-about-toggle') !== null && document.querySelector('.ms-parked-identities .ms-loading') === null", null, Wait);

            JsonElement e = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const first = document.querySelector('[data-ms-main], .ms-parked-identities .ms-empty, .ms-parked-identities .ms-alert, .ms-parked-identities .ms-parked-not-created');
                    return {
                        top: first ? first.getBoundingClientRect().top : -1,
                        height: document.documentElement.scrollHeight,
                        intro: document.querySelector('.ms-parked-intro').checkVisibility(),
                    };
                }
                """);
            Record($"parked identities at 1440x900: first content top {e.GetProperty("top").GetDouble():0.#} px, document height {e.GetProperty("height").GetInt32()} px");

            e.GetProperty("top").GetDouble().Should().BeInRange(0, 300, "the list, or its empty state, starts in the first screen");
            e.GetProperty("intro").GetBoolean().Should().BeFalse("the intro is in the About, closed until asked for");

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth", null, Wait);

            studio.AssertClean("the parked identities page");
        });
    }

    /// <summary>
    /// UX3-LISTS-B (D55): Activity is a list. A read of the session details is audited (ViewDatabaseActivity), so the ring holds an entry and the page draws
    /// its table and not its empty state; the scenario that makes it runs first, and the ring is the process's.
    /// </summary>
    [BrowserFact]
    public async Task The_activity_list_starts_within_300_px_and_does_not_scroll_sideways_at_390_px()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-activity-seed", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/database/sessions"));
            await studio.Page.Locator(".ms-sessions-table").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
        });

        // Activity is a page of no module and keeps no scope in its address; GoAsync waits for one, so the address names the store it would not add.
        await AssertListPageAsync("activity", "activity?store=default", "() => document.querySelector('[data-ms-main] table tbody tr') !== null", "Activity", ".ms-page > p.ms-muted");
    }

    /// <summary>
    /// The object list's heading says the schema after the title ("Database studio_sample"). Its notices (the gate's, Marten's, a refused list's and a cut list's)
    /// are drawn only when they apply, and the sample shows none, so the shared helper cannot require one: whichever the page draws is checked here, and none is folded.
    /// </summary>
    [BrowserFact]
    public async Task The_database_objects_list_starts_within_300_px_and_does_not_scroll_sideways_at_390_px()
    {
        const string Address = "postgres/database?schema=studio_sample";
        const string Notices = ".ms-db-access, .ms-db-marten-notice, .ms-db-refused, .ms-db-truncated";

        await AssertListPageAsync("database-objects", Address, "() => document.querySelector('[data-ms-main] table tbody tr') !== null", "Database studio_sample");

        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-database-objects-notices", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl(Address));
            await studio.Page.WaitForFunctionAsync("() => document.querySelector('[data-ms-main] table tbody tr') !== null", null, Wait);

            JsonElement shown = await studio.Page.EvaluateAsync<JsonElement>(
                """
                (selector) => {
                    const found = [...document.querySelectorAll(selector)];
                    return { count: found.length, folded: found.filter(e => !e.checkVisibility() || e.closest('details:not([open]), [hidden], [popover]:not(:popover-open), .ms-about') !== null).map(e => e.className) };
                }
                """,
                Notices);
            Record($"database-objects: notices '{Notices}' drawn {shown.GetProperty("count").GetInt32()}");
            shown.GetProperty("folded").GetArrayLength().Should().Be(0, "every notice the object list draws is visible, never folded");

            studio.AssertClean("the object list's notices");
        });
    }

    /// <summary>
    /// What a monitor looks like now, in px: where its one main content starts, where its first table starts (the number that is comparable
    /// before the page was converted), how tall the document is, how many main contents are visible and whether a notice leads.
    /// </summary>
    private const string MeasureMonitor =
        """
        () => {
            const mains = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility());
            const tables = [...document.querySelectorAll('.ms-content table.ms-table')].filter(e => e.checkVisibility());
            return {
                mainTop: mains.length === 0 ? -1 : mains[0].getBoundingClientRect().top,
                tableTop: tables.length === 0 ? -1 : tables[0].getBoundingClientRect().top,
                documentHeight: document.documentElement.scrollHeight,
                visibleMains: mains.length,
                title: document.querySelector('.ms-page-head .ms-page-title')?.textContent ?? '',
                aboutHidden: document.querySelector('.ms-about')?.hidden ?? null,
                stack: [...document.querySelectorAll('.ms-page > *')].filter(e => e.checkVisibility()).map(e => {
                    const r = e.getBoundingClientRect();
                    return (e.tagName.toLowerCase() + '.' + [...e.classList].join('.') + ' ' + Math.round(r.top) + '+' + Math.round(r.height));
                }),
            };
        }
        """;

    /// <summary>
    /// The fact line is <c>overflow: hidden</c> and a fact never wraps, so a page can pass the no-sideways-scroll check while a long fact is cut:
    /// no fact may have more content than room.
    /// </summary>
    private static async Task AssertNoFactIsCutAsync(IPage page, string where)
    {
        JsonElement cut = await page.EvaluateAsync<JsonElement>(
            """
            () => [...document.querySelectorAll('.ms-fact')]
                .filter(e => e.checkVisibility() && e.scrollWidth > e.clientWidth + 1)
                .map(e => e.textContent.trim().replace(/\s+/g, ' ') + ' (' + e.scrollWidth + ' > ' + e.clientWidth + ')')
            """);
        string[] offenders = [.. cut.EnumerateArray().Select(static x => x.GetString()!)];
        offenders.Should().BeEmpty($"no fact is cut at {where}");
    }

    /// <summary>Opens a monitor at 1440x900 and 390 px wide, records where its main content starts and asserts what holds in any font.</summary>
    private async Task AssertMonitorAsync(string scenario, string label, string url, string ready, string title)
    {
        await BrowserScenario.RunAsync(fixture.Browser, scenario, fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl(url));
            await page.Locator(ready).First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureMonitor);
            double top = m.GetProperty("mainTop").GetDouble();
            Record($"{label} (1440x900): main content top {top:0.#} px, first table top {m.GetProperty("tableTop").GetDouble():0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px, visible mains {m.GetProperty("visibleMains").GetInt32()}");
            Record("  stack: " + string.Join(" | ", m.GetProperty("stack").EnumerateArray().Select(static x => x.GetString())));

            m.GetProperty("title").GetString().Should().Be(title);
            m.GetProperty("aboutHidden").GetBoolean().Should().BeTrue("the About is closed until it is asked for");
            m.GetProperty("visibleMains").GetInt32().Should().Be(1, "exactly one visible main content");
            top.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(300, "the main content starts on the first screen");

            foreach (int width in PhoneWidths)
            {
                await page.SetViewportSizeAsync(width, 900);
                await page.WaitForFunctionAsync($"() => document.documentElement.clientWidth <= {width}", null, Wait);
                await studio.AssertNoSidewaysScrollAsync($"{label} at {width} px");
                await AssertNoFactIsCutAsync(page, $"{label} at {width} px");
            }

            studio.AssertClean(label + " as a monitor");
        });
    }

    /// <summary>UX3-PG-MONITORS-A: Sessions leads with its sessions, within 300 px, and does not scroll sideways at 390 px.</summary>
    [BrowserFact]
    public Task The_sessions_page_leads_with_its_sessions_within_300_px_and_does_not_scroll_sideways_at_390() =>
        AssertMonitorAsync("page-anatomy-sessions", "sessions page", "postgres/database/sessions", "[data-ms-main] table.ms-sessions-table", "Sessions");

    /// <summary>
    /// UX3-PG-MONITORS-A: Server leads with its settings, within 300 px, and does not scroll sideways at 390 px.
    /// </summary>
    [BrowserFact]
    public Task The_server_page_leads_with_its_settings_within_300_px_and_does_not_scroll_sideways_at_390() =>
        AssertMonitorAsync("page-anatomy-server", "server page", "postgres/server", "[data-ms-main] table.ms-s2-settings-table", "Server");

    /// <summary>
    /// UX3-PG-MONITORS-A: Replication leads with its slots and replicas, within 300 px, and does not scroll sideways at 390 px.
    /// </summary>
    [BrowserFact]
    public Task The_replication_page_leads_with_its_slots_and_replicas_within_300_px_and_does_not_scroll_sideways_at_390() =>
        AssertMonitorAsync("page-anatomy-replication", "replication page", "postgres/replication", "[data-ms-main] #ms-repl-slots", "Replication");

    /// <summary>
    /// UX3-PG-MONITORS-A: Statements, on a server that has not loaded <c>pg_stat_statements</c> (the sample's), leads with its status, which says how to enable it, in plain sight within
    /// 300 px; its table is covered by the component tests, since this server has none to draw. The document does not scroll sideways at 390 px.
    /// </summary>
    [BrowserFact]
    public async Task The_statements_page_leads_with_its_status_or_its_statements_within_300_px_and_does_not_scroll_sideways_at_390()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-statements", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/statements"));
            await page.Locator(".ms-stmts-status, [data-ms-main], .ms-capability-disabled").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const lead = document.querySelector('[data-ms-main], .ms-stmts-status, .ms-capability-disabled');
                    return {
                        leadTop: lead.getBoundingClientRect().top,
                        leadIsMain: lead.hasAttribute('data-ms-main'),
                        documentHeight: document.documentElement.scrollHeight,
                        title: document.querySelector('.ms-page-head .ms-page-title')?.textContent ?? '',
                        aboutHidden: document.querySelector('.ms-about')?.hidden ?? null,
                    };
                }
                """);
            double top = m.GetProperty("leadTop").GetDouble();
            Record($"statements page (1440x900): {(m.GetProperty("leadIsMain").GetBoolean() ? "main content" : "status notice")} top {top:0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px");

            m.GetProperty("title").GetString().Should().Be("Statements");
            m.GetProperty("aboutHidden").GetBoolean().Should().BeTrue();
            top.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(300, "what the page leads with starts on the first screen");

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the Statements page at 390 px");
            await AssertNoFactIsCutAsync(page, "the Statements page at 390 px");

            studio.AssertClean("the Statements page as a monitor");
        });
    }

    /// <summary>
    /// UX3-PG-MONITORS-A fixes: a session that waits for a lock makes the attention tile appear. A second connection holds an advisory lock and a third
    /// waits for it; the Sessions page then draws a warning tile whose label says it, linking to the Blocking tab, and the sessions still lead. The
    /// 300 px budget is for the quiet page: the tile is a row of its own above the fact line, what the visitor came for when it appears, and its
    /// effect on where the main content starts is recorded here.
    /// </summary>
    [BrowserFact]
    public async Task A_session_waiting_for_a_lock_is_a_warning_tile_that_links_to_Blocking()
    {
        const long Key = 7_351_001;

        await using var holder = new NpgsqlConnection(fixture.RootConnectionString);
        await using var waiter = new NpgsqlConnection(fixture.RootConnectionString);
        await holder.OpenAsync(TestContext.Current.CancellationToken);
        await waiter.OpenAsync(TestContext.Current.CancellationToken);

        await using (var take = new NpgsqlCommand("select pg_advisory_lock(" + Key + ")", holder))
        {
            await take.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        Task waiting = Task.Run(
            async () =>
            {
                await using var wait = new NpgsqlCommand("select pg_advisory_lock(" + Key + ")", waiter);
                await wait.ExecuteNonQueryAsync(CancellationToken.None);
            },
            CancellationToken.None);

        try
        {
            await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-sessions-waiting", fixture.Root, "admin", async studio =>
            {
                IPage page = studio.Page;
                await page.SetViewportSizeAsync(1440, 900);
                await studio.GoAsync(fixture.Root.StudioUrl("postgres/database/sessions"));
                await page.Locator(".ms-fact-line").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

                ILocator tile = page.Locator(".ms-stat-tiles .ms-stat-tile", new PageLocatorOptions { HasTextString = "waiting for a lock" });

                // The service's snapshot is shared and at least ten seconds old before it is read again: ask again until one is read after the wait began.
                for (int attempt = 0; attempt < 4 && await tile.CountAsync() == 0; attempt++)
                {
                    await page.Locator(".ms-page-head-actions button", new PageLocatorOptions { HasTextString = "Refresh" }).ClickAsync();

                    try
                    {
                        await tile.First.WaitForAsync(new LocatorWaitForOptions { Timeout = 11_000 });
                    }
                    catch (TimeoutException)
                    {
                        // Not yet: the snapshot was too young to be read again.
                    }
                }

                await tile.First.WaitForAsync(new LocatorWaitForOptions { Timeout = 15_000 });

                JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureMonitor);
                Record($"sessions page with a waiting session (1440x900): main content top {m.GetProperty("mainTop").GetDouble():0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px");
                Record("  stack: " + string.Join(" | ", m.GetProperty("stack").EnumerateArray().Select(static x => x.GetString())));

                double tileRow = await page.EvaluateAsync<double>(
                    "() => { const row = document.querySelector('.ms-page > nav.ms-stat-tiles'); return row.getBoundingClientRect().height + parseFloat(getComputedStyle(row.parentElement).rowGap || '0'); }");
                double leadTop = m.GetProperty("mainTop").GetDouble();
                Record($"  tile row: {tileRow:0.#} px, so the budget is measured on {leadTop - tileRow:0.#} px");
                (leadTop - tileRow).Should().BeLessThanOrEqualTo(300, "the sessions start on the first screen, less the tile row that appears with what needs attention");

                (await tile.First.InnerTextAsync()).Should().Contain("waiting for a lock");
                (await tile.First.GetAttributeAsync("class")).Should().Contain("ms-stat-tile-warning");
                (await tile.First.GetAttributeAsync("href")).Should().Contain("view=blocking");
                m.GetProperty("visibleMains").GetInt32().Should().Be(1, "the sessions still lead the page under the tile");

                await tile.First.ClickAsync();
                await page.WaitForURLAsync(static url => url.Contains("view=blocking", StringComparison.Ordinal));
                await page.Locator(".ms-blocking-status").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

                studio.AssertClean("the tile that links to Blocking");

                // Leave the shared host's snapshot quiet again: the lock is released, and the page is refreshed until it says so, so the next scenario
                // that measures the quiet page does not read this one's snapshot (it is shared and ten seconds old before it is read again).
                await using (var release = new NpgsqlCommand("select pg_advisory_unlock_all()", holder))
                {
                    await release.ExecuteNonQueryAsync(CancellationToken.None);
                }

                await waiting.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
                await studio.GoAsync(fixture.Root.StudioUrl("postgres/database/sessions"));
                await page.Locator(".ms-fact-line").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

                for (int attempt = 0; attempt < 4 && await tile.CountAsync() > 0; attempt++)
                {
                    await page.Locator(".ms-page-head-actions button", new PageLocatorOptions { HasTextString = "Refresh" }).ClickAsync();

                    try
                    {
                        await tile.First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached, Timeout = 11_000 });
                    }
                    catch (TimeoutException)
                    {
                        // The snapshot was too young to be read again.
                    }
                }

                (await tile.CountAsync()).Should().Be(0, "the page is quiet again once the lock is released");
            });
        }
        finally
        {
            await using (var release = new NpgsqlCommand("select pg_advisory_unlock_all()", holder))
            {
                await release.ExecuteNonQueryAsync(CancellationToken.None);
            }

            await waiting.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        }
    }

    /// <summary>
    /// UX3-PG-MONITORS-B: the facts of a fact line fit the window. At 375 px the right edge of every fact is inside it and the document does not scroll sideways. It does not look at
    /// the separator dots: they are drawn by the stylesheet, and the shell's stylesheet test (UX3-PARTS) holds the rule that clips a row's first one.
    /// </summary>
    private static async Task AssertFactLineFitsAsync(StudioPage studio, string name)
    {
        await studio.Page.SetViewportSizeAsync(375, 800);
        await studio.Page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 375", null, Wait);

        double overflow = await studio.Page.EvaluateAsync<double>(
            "() => Math.max(0, ...[...document.querySelectorAll('.ms-fact')].map(f => f.getBoundingClientRect().right - document.documentElement.clientWidth))");
        overflow.Should().BeLessThanOrEqualTo(0.5, name + ": no fact of the line passes the window's right edge at 375 px");
        await studio.AssertNoSidewaysScrollAsync(name + " at 375 px");
    }

    /// <summary>
    /// UX3-PG-MONITORS-B: the Storage page is a monitor. At 1440x900 the largest tables, its one main content, start within 300 px of the top; the sizes are one line of
    /// facts, the explanations are the About (closed until asked for), and the document does not scroll sideways at 390 px.
    /// </summary>
    [BrowserFact]
    public async Task The_storage_page_leads_with_its_table_within_300_px_and_does_not_scroll_sideways_at_390()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-storage", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/storage"));
            await page.Locator(".ms-storage-table").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            (double top, _) = await MeasureDetailAsync(studio, "storage (was 653)");
            top.Should().BeLessThanOrEqualTo(300, "the largest tables start within 300 px of the top");

            (await page.Locator("h1").InnerTextAsync()).Should().Be("Storage");
            (await page.Locator(".ms-fact-line").CountAsync()).Should().Be(1, "the sizes are one line of facts");
            (await page.Locator(".ms-storage-tile").CountAsync()).Should().Be(0);
            (await page.Locator(".ms-fact-line .ms-fact-label").AllInnerTextsAsync()).Should().Contain(["database size", "growth a day", "statistics since"]);

            // The coverage sentence is a notice: drawn, and not inside anything closed.
            (await page.Locator("[data-notice=coverage]").IsVisibleAsync()).Should().BeTrue("what was judged stays on the page");

            (await page.Locator(".ms-about").IsHiddenAsync()).Should().BeTrue("the explanations are closed until asked for");
            await page.Locator(".ms-about-toggle").ClickAsync();
            (await page.Locator(".ms-about").InnerTextAsync()).Should().Contain("How big this database is").And.Contain("Sizes are the catalog's page counts");

            await AssertFactLineFitsAsync(studio, "the storage fact line");
            await page.SetViewportSizeAsync(390, 800);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the storage page at 390 px");

            studio.AssertClean("opening the storage page");
        });
    }

    /// <summary>
    /// UX3-PG-MONITORS-B: the Maintenance page is a monitor. At 1440x900 the triggers table, its one main content, starts within 300 px of the top; the status line is one
    /// line of facts, the workers, the freeze forecast and the vacuum horizon are folded and open on request, and the document does not scroll sideways at 390 px.
    /// </summary>
    [BrowserFact]
    public async Task The_maintenance_page_leads_with_its_triggers_within_300_px_and_does_not_scroll_sideways_at_390()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-maintenance", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/maintenance"));
            await page.Locator(".ms-maint-table").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            (double top, _) = await MeasureDetailAsync(studio, "maintenance (was 403)");
            top.Should().BeLessThanOrEqualTo(300, "the triggers table starts within 300 px of the top");

            (await page.Locator("h1").InnerTextAsync()).Should().Be("Maintenance");
            (await page.Locator(".ms-fact-line .ms-fact-label").AllInnerTextsAsync()).Should().Contain(["behind", "due"]);

            // Detail on request: the folded parts are closed, and one opens on a click.
            (await page.Locator("details.ms-collapsible[open]").CountAsync()).Should().Be(0);
            (await page.Locator("details.ms-collapsible").CountAsync()).Should().Be(3);
            await page.Locator("details.ms-maint-workers, .ms-maint-workers details.ms-collapsible").First.Locator("summary").ClickAsync();
            (await page.Locator(".ms-maint-workers details.ms-collapsible[open]").CountAsync()).Should().Be(1);

            (await page.Locator(".ms-about").IsHiddenAsync()).Should().BeTrue("the explanations are closed until asked for");
            await page.Locator(".ms-about-toggle").ClickAsync();
            (await page.Locator(".ms-about").InnerTextAsync()).Should().Contain("What autovacuum makes of each table").And.Contain("Each bar is a counter against twice its trigger");

            await AssertFactLineFitsAsync(studio, "the maintenance fact line");
            await page.SetViewportSizeAsync(390, 800);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the maintenance page at 390 px");

            studio.AssertClean("opening the maintenance page");
        });
    }

    // ------------------------------------------------------------------------------------------------
    // UX3-STORE-REPORTS (D55): Configuration, Schema, Dead letters and Event flow
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens <paramref name="path" /> at 1440x900, waits for <paramref name="ready" />, records where the page's one main content starts and how tall the document is, and
    /// proves the document does not scroll sideways at 390 px. The main content is the marked element when the page has one, else <paramref name="fallback" /> (the element
    /// that held the content before the conversion, so the same method measures the before and the after).
    /// </summary>
    /// <param name="scenario">The scenario's name.</param>
    /// <param name="path">The page's address below the mount.</param>
    /// <param name="ready">What the page shows when it is drawn.</param>
    /// <param name="fallback">The element that held the content before the page was converted.</param>
    /// <param name="beforeMeasure">What to do on the page before it is measured.</param>
    /// <param name="standingRow">
    /// Optional: the selector of a notice's row that stays above the main content and may push it down (a notice that stays, D55). The 300 px budget is measured on the quiet page: the main
    /// content's top minus that row and the one gap between it and the next block, when the row is on the page. Both numbers are recorded.
    /// </param>
    private async Task<(double Top, double Height)> MeasureReportAsync(string scenario, string path, string ready, string fallback, Func<StudioPage, Task>? beforeMeasure = null, string? standingRow = null)
    {
        double top = 0;
        double height = 0;

        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-" + scenario, fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl(path));
            await page.Locator(ready).First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            if (beforeMeasure is not null)
            {
                await beforeMeasure(studio);
            }

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                (args) => {
                    const mains = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility());
                    const main = mains[0] ?? document.querySelector(args.fallback);
                    const row = args.standingRow ? document.querySelector(args.standingRow) : null;
                    // The row and the one gap after it: from the row's top to where the next block starts.
                    const next = row?.nextElementSibling;
                    return {
                        mainTop: main.getBoundingClientRect().top,
                        documentHeight: document.documentElement.scrollHeight,
                        visibleMains: mains.length,
                        standingRowHeight: row && next ? next.getBoundingClientRect().top - row.getBoundingClientRect().top : 0,
                    };
                }
                """,
                new { fallback, standingRow });
            top = m.GetProperty("mainTop").GetDouble();
            height = m.GetProperty("documentHeight").GetDouble();
            double standing = m.GetProperty("standingRowHeight").GetDouble();
            double quiet = top - standing;
            Record($"{scenario} ({path}, 1440x900): main content top {top:0.#} px, quiet-page top {quiet:0.#} px (standing notice row and its gap {standing:0.#} px), document height {height:0.#} px, visible mains {m.GetProperty("visibleMains").GetInt32()}");

            m.GetProperty("visibleMains").GetInt32().Should().Be(1, scenario + ": one visible main content");
            quiet.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(300, scenario + ": the main content starts on the first screen of the quiet page");

            await page.SetViewportSizeAsync(390, 800);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync(scenario + " at 390 px");

            studio.AssertClean("opening " + scenario);
        });

        return (top, height);
    }

    [BrowserFact]
    public async Task The_configuration_page_leads_with_its_settings()
    {
        await MeasureReportAsync("configuration", "marten/config", ".ms-config-row", ".ms-config-card", async studio =>
        {
            // Every group heading, the ones with a hint beside them included, has the same space above it.
            double[] gaps = await studio.Page.EvaluateAsync<double[]>(
                """
                () => [...document.querySelectorAll('.ms-config-group-title')]
                    .map(h => h.parentElement.classList.contains('ms-heading-row') ? h.parentElement : h)
                    .filter(e => e.previousElementSibling && e.checkVisibility())
                    .map(e => Math.round((e.getBoundingClientRect().top - e.previousElementSibling.getBoundingClientRect().bottom) * 10) / 10)
                """);
            gaps.Should().HaveCountGreaterThan(3, "the Store card has groups with and without a hint");
            gaps.Should().OnlyContain(g => Math.Abs(g - gaps[0]) <= 1, "all the groups' headings have the same space above them: " + string.Join(", ", gaps));
        });
    }

    [BrowserFact]
    public async Task The_schema_page_leads_with_its_drift_tab()
    {
        await MeasureReportAsync("schema", "marten/schema", ".ms-schema-toolbar", ".ms-schema-toolbar", async studio =>
        {
            IPage page = studio.Page;

            // The About is closed until asked for and holds what the empty state's description said.
            (await page.Locator(".ms-about").IsHiddenAsync()).Should().BeTrue();

            // Apply is not in the first screen's toolbar: it stands after the preview it reads, so there is no menu on the page.
            (await page.Locator(".ms-menu-button").CountAsync()).Should().Be(0);
        });
    }

    [BrowserFact]
    public async Task The_dead_letters_page_leads_with_its_list()
    {
        await MeasureReportAsync("dead-letters", "marten/events/dead-letters", ".ms-event-filters, .ms-empty", "[aria-label='Dead letters table'], .ms-empty", standingRow: ".ms-dl-parked-notice");
    }

    /// <summary>The Dead letters page's filters as the browser lays them out: each label's height and line height, whether the filters share one row, whether each label stands above its box, and whether the page scrolls sideways.</summary>
    private const string FilterLabelsScript =
        """
        () => {
            const labels = [...document.querySelectorAll('.ms-compact-filters .ms-event-filter-label')].filter(e => e.checkVisibility());
            const filters = [...document.querySelectorAll('.ms-compact-filters .ms-event-filter')].filter(e => e.checkVisibility());
            return {
                labels: labels.map(e => ({ text: e.textContent.trim(), height: e.getBoundingClientRect().height, line: parseFloat(getComputedStyle(e).lineHeight) })),
                sameRow: new Set(filters.map(e => Math.round(e.getBoundingClientRect().top))).size === 1,
                labelsAbove: filters.every(f => f.querySelector('.ms-event-filter-label').getBoundingClientRect().bottom <= f.querySelector('input').getBoundingClientRect().top + 1),
                sideways: document.documentElement.scrollWidth > document.documentElement.clientWidth,
            };
        }
        """;

    /// <summary>
    /// UX3-FINAL 7: each of the Dead letters page's filter labels is one line tall at 1440 px, where the three filters stand in one row, and at 1024 px, where they are stacked as they were; the
    /// page does not scroll sideways at either.
    /// </summary>
    [BrowserFact]
    public async Task The_dead_letters_filter_labels_are_one_line_at_1440_and_at_1024()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-dead-letters-filters", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;

            foreach ((int width, bool inline) in new[] { (1440, true), (1024, false) })
            {
                await page.SetViewportSizeAsync(width, 900);
                await studio.GoAsync(fixture.Root.StudioUrl("marten/events/dead-letters"));
                await page.Locator(".ms-compact-filters .ms-event-filters").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

                JsonElement filters = await page.EvaluateAsync<JsonElement>(FilterLabelsScript);
                filters.GetProperty("labels").GetArrayLength().Should().Be(3, "the three filters are drawn");
                foreach (JsonElement label in filters.GetProperty("labels").EnumerateArray())
                {
                    label.GetProperty("height").GetDouble().Should().BeLessThanOrEqualTo(label.GetProperty("line").GetDouble() + 1, $"'{label.GetProperty("text").GetString()}' is one line at {width} px");
                }

                filters.GetProperty("labelsAbove").GetBoolean().Should().Be(!inline, $"each label is {(inline ? "beside" : "above")} its box at {width} px");
                if (inline)
                {
                    filters.GetProperty("sameRow").GetBoolean().Should().BeTrue("the three filters stand in one row at 1440 px");
                }
                filters.GetProperty("sideways").GetBoolean().Should().BeFalse($"the page does not scroll sideways at {width} px");
            }

            studio.AssertClean("opening the dead letters page");
        });
    }

    [BrowserFact]
    public async Task The_event_flow_page_leads_with_its_picture()
    {
        await MeasureReportAsync("event-flow", "marten/events/flow", "svg.ms-graph-svg", "svg.ms-graph-svg");
    }

    // ---- UX3-CHROME (D55): the rail's sections fold and are remembered -------------------------------------------------------------

    /// <summary>The address of the shell's script that loads at the end of the body, as Playwright matches it.</summary>
    private const string StudioScriptUrl = "**/_content/DataStudio/js/studio.js";

    /// <summary>
    /// Holds studio.js back for 1.5 s. The wait is a timer that completes a task, in the route's handler, which is the only place a delay of the page's own load can be put;
    /// nothing in the test's flow waits on a clock, and the test waits on its conditions as it always does.
    /// </summary>
    private static async Task DelayStudioScriptAsync(IPage page) =>
        await page.RouteAsync(
            StudioScriptUrl,
            async route =>
            {
                TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using Timer timer = new(static state => ((TaskCompletionSource) state!).TrySetResult(), released, 1_500, Timeout.Infinite);
                await released.Task;
                await route.ContinueAsync();
            });

    /// <summary>What the browser remembers of the folds (<c>ms_open</c>), read back from the page's text of it.</summary>
    private static JsonElement Stored(JsonElement state) => JsonDocument.Parse(state.GetProperty("stored").GetString()!).RootElement;

    private const string RailState =
        """
        () => {
            const folds = [...document.querySelectorAll('.ms-sidebar-inner details.ms-rail-fold')];
            return {
                keys: folds.map(f => f.getAttribute('data-ms-remember')),
                open: folds.map(f => f.open),
                current: folds.map(f => f.hasAttribute('data-ms-current')),
                entriesVisible: folds.map(f => [...f.querySelectorAll('a.ms-nav-link')].filter(a => a.checkVisibility()).length),
                entries: folds.map(f => f.querySelectorAll('a.ms-nav-link').length),
                railHeight: document.querySelector('.ms-sidebar-nav').getBoundingClientRect().height,
                stored: window.localStorage.getItem('ms_open') || '{}',
            };
        }
        """;

    /// <summary>
    /// UX3-CHROME 1 (D55), in a real browser: every section of the rail is a fold; a fold the visitor makes is stored and stays after a reload, with no frame in
    /// between that draws it open; the visitor arrives in the section of the page on screen open whatever was stored, and that is not stored; the current section
    /// folds like any other; going into a folded section opens it without storing, and leaving it gives it back its stored fold; and Enter and Space fold from the
    /// keyboard. The rail's own height is recorded folded and open. Exact pixels are one font's and are recorded, not asserted.
    /// </summary>
    [BrowserFact]
    public async Task The_rails_sections_fold_are_remembered_and_the_visitor_arrives_in_the_section_of_the_page_on_screen_open()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-rail-folds", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/documents"));
            await page.Locator(".ms-sidebar-inner details.ms-rail-fold").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            JsonElement before = await page.EvaluateAsync<JsonElement>(RailState);
            string[] keys = [.. before.GetProperty("keys").EnumerateArray().Select(static x => x.GetString()!)];
            bool[] current = [.. before.GetProperty("current").EnumerateArray().Select(static x => x.GetBoolean())];
            keys.Should().HaveCountGreaterThan(2).And.OnlyHaveUniqueItems();
            before.GetProperty("open").EnumerateArray().Should().OnlyContain(static x => x.GetBoolean(), "every section starts open");
            current.Count(static x => x).Should().Be(1, "exactly the section of the page on screen is marked");

            int other = Array.FindIndex(current, static x => !x);
            int here = Array.IndexOf(current, true);
            string otherKey = keys[other];
            string hereKey = keys[here];
            Record($"rail folds: {keys.Length} sections, rail list {before.GetProperty("railHeight").GetDouble():0.#} px tall with every section open (was 1,208 for 23 entries)");

            // The current section folds like any other: the click is the visitor's choice, and it is stored.
            await page.Locator(".ms-sidebar-inner details.ms-rail-fold").Nth(here).Locator(":scope > summary").ClickAsync();
            JsonElement foldedHere = await page.EvaluateAsync<JsonElement>(RailState);
            foldedHere.GetProperty("open")[here].GetBoolean().Should().BeFalse("the section of the page on screen folds when the visitor folds it");
            Stored(foldedHere).GetProperty("details:" + hereKey).GetInt32().Should().Be(0);

            // Another section folds on a click on its summary, its entries are gone from the window, the rail is shorter, and the fold is stored.
            await page.Locator(".ms-sidebar-inner details.ms-rail-fold").Nth(other).Locator(":scope > summary").ClickAsync();
            JsonElement folded = await page.EvaluateAsync<JsonElement>(RailState);
            folded.GetProperty("open")[other].GetBoolean().Should().BeFalse();
            folded.GetProperty("entriesVisible")[other].GetInt32().Should().Be(0, "a folded section hides its entries");
            folded.GetProperty("entries")[other].GetInt32().Should().BePositive("the entries are still in the document, so opening it needs no round trip");
            Stored(folded).GetProperty("details:" + otherKey).GetInt32().Should().Be(0);
            folded.GetProperty("railHeight").GetDouble().Should().BeLessThan(before.GetProperty("railHeight").GetDouble());
            Record($"rail folds: two sections folded, rail list {folded.GetProperty("railHeight").GetDouble():0.#} px tall");

            // A reload: the other fold is applied before the first paint, so no frame draws it open (the script samples every frame from the document's start), and the
            // visitor arrives in the section of the page on screen open, though they folded it: arriving is not a choice, so what is stored stays.
            await page.AddInitScriptAsync(
                """
                (() => {
                    window.__railFrames = [];
                    const sample = () => {
                        const fold = document.querySelector('.ms-sidebar-inner details.ms-rail-fold');
                        if (fold) { window.__railFrames.push([...document.querySelectorAll('.ms-sidebar-inner details.ms-rail-fold')].map(f => f.open)); }
                        if (window.__railFrames.length < 600) { requestAnimationFrame(sample); }
                    };
                    requestAnimationFrame(sample);
                })();
                """);
            // studio.js, which loads at the end of the body, is held back for 1.5 s, so the prerendered document is parsed and painted long before it could restore
            // anything: a restore that waits for it draws the fold open for as many frames as the delay holds. What is asked of the page is that it restores from the head.
            await DelayStudioScriptAsync(page);
            await page.ReloadAsync(new PageReloadOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await studio.WaitForCircuitAsync();
            await studio.WaitForInteractiveAsync();
            await page.WaitForFunctionAsync("() => window.__railFrames && window.__railFrames.length > 5", null, Wait);
            await page.UnrouteAsync(StudioScriptUrl);

            JsonElement reloaded = await page.EvaluateAsync<JsonElement>(RailState);
            reloaded.GetProperty("open")[other].GetBoolean().Should().BeFalse("the fold is remembered");
            reloaded.GetProperty("open")[here].GetBoolean().Should().BeTrue("the visitor arrives in the section of the page on screen open, whatever was stored");
            Stored(reloaded).GetProperty("details:" + hereKey).GetInt32().Should().Be(0, "that opening is not their choice, so nothing was stored");
            int framesDrawnOpen = await page.EvaluateAsync<int>($"() => window.__railFrames.filter(f => f[{other}] === true).length");
            Record($"rail folds: after a reload, {framesDrawnOpen} sampled frame(s) drew the remembered fold open");
            framesDrawnOpen.Should().Be(0, "the remembered state is applied before paint: nothing shifts when it is restored");

            // Keyboard: the summary takes focus, Enter opens it (stored open), Space folds it again (stored closed).
            ILocator summary = page.Locator(".ms-sidebar-inner details.ms-rail-fold").Nth(other).Locator(":scope > summary");
            await summary.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            JsonElement enter = await page.EvaluateAsync<JsonElement>(RailState);
            enter.GetProperty("open")[other].GetBoolean().Should().BeTrue("Enter opens a fold");
            Stored(enter).GetProperty("details:" + otherKey).GetInt32().Should().Be(1);
            await page.Keyboard.PressAsync("Space");
            JsonElement space = await page.EvaluateAsync<JsonElement>(RailState);
            space.GetProperty("open")[other].GetBoolean().Should().BeFalse("Space folds it");
            Stored(space).GetProperty("details:" + otherKey).GetInt32().Should().Be(0);

            // Going into the folded section by one of its entries (which is in the document, folded) opens it without storing; the section the visitor leaves, which they
            // had folded, goes back to its stored fold.
            ILocator entry = page.Locator(".ms-sidebar-inner details.ms-rail-fold").Nth(other).Locator("a.ms-nav-link").First;
            await entry.DispatchEventAsync("click");
            await page.WaitForFunctionAsync(
                $"() => document.querySelectorAll('.ms-sidebar-inner details.ms-rail-fold[data-ms-current]').length === 1 && document.querySelectorAll('.ms-sidebar-inner details.ms-rail-fold')[{other}].hasAttribute('data-ms-current')",
                null,
                Wait);
            JsonElement went = await page.EvaluateAsync<JsonElement>(RailState);
            went.GetProperty("open")[other].GetBoolean().Should().BeTrue("the section the visitor went into is open");
            Stored(went).GetProperty("details:" + otherKey).GetInt32().Should().Be(0, "that opening is not remembered as their choice");
            went.GetProperty("open")[here].GetBoolean().Should().BeFalse("the section the visitor left gets back the fold they stored");

            // Arriving by the address with the fold stored closed: open on arrival.
            await page.ReloadAsync(new PageReloadOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await studio.WaitForCircuitAsync();
            await studio.WaitForInteractiveAsync();
            JsonElement arrived = await page.EvaluateAsync<JsonElement>(RailState);
            arrived.GetProperty("open")[other].GetBoolean().Should().BeTrue("the visitor arrives in the section of the page on screen open");
            arrived.GetProperty("open")[here].GetBoolean().Should().BeFalse("and the section they folded, and are not in, stays folded");
            Stored(arrived).GetProperty("details:" + otherKey).GetInt32().Should().Be(0);

            studio.AssertClean("the rail's folds");
        });
    }

    /// <summary>
    /// A panel the visitor opened (a page's About, stored as 1) is drawn open from the first frame after a reload, with the script that loads at the end of the body held
    /// back for 1.5 s: no sampled frame, from the document's start, draws it hidden, so the page does not appear without it and then move down.
    /// </summary>
    [BrowserFact]
    public async Task A_panel_remembered_open_is_never_drawn_hidden_on_a_reload()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-about-early", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            string address = fixture.Root.StudioUrl("postgres/plan?sql=" + Uri.EscapeDataString("select id from studio_sample.mt_doc_customer where id is not null"));

            await studio.GoAsync(address);
            await page.Locator("#ms-plan-sql").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.EvaluateAsync("() => window.localStorage.removeItem('ms_open')");
            await page.ReloadAsync();
            await studio.WaitForInteractiveAsync();

            // The visitor opens it: stored as 1, under the key the toggle carries.
            string key = (await page.Locator(".ms-about-toggle").GetAttributeAsync("data-ms-toggle"))!;
            key.Should().NotBeNullOrWhiteSpace();
            await page.Locator(".ms-about-toggle").ClickAsync();
            await page.Locator(".ms-about").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });
            (await page.EvaluateAsync<int>($"() => JSON.parse(window.localStorage.getItem('ms_open'))[{JsonSerializer.Serialize(key)}]")).Should().Be(1);

            await page.AddInitScriptAsync(
                """
                (() => {
                    window.__aboutFrames = [];
                    const sample = () => {
                        const about = document.querySelector('.ms-about');
                        if (about) { window.__aboutFrames.push(about.hasAttribute('hidden')); }
                        if (window.__aboutFrames.length < 600) { requestAnimationFrame(sample); }
                    };
                    requestAnimationFrame(sample);
                })();
                """);
            await DelayStudioScriptAsync(page);
            await page.ReloadAsync(new PageReloadOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await studio.WaitForCircuitAsync();
            await studio.WaitForInteractiveAsync();
            await page.WaitForFunctionAsync("() => window.__aboutFrames && window.__aboutFrames.length > 5", null, Wait);
            await page.UnrouteAsync(StudioScriptUrl);

            (await page.Locator(".ms-about-toggle").GetAttributeAsync("aria-expanded")).Should().Be("true", "the About is remembered open");
            int framesDrawnHidden = await page.EvaluateAsync<int>("() => window.__aboutFrames.filter(hidden => hidden).length");
            int frames = await page.EvaluateAsync<int>("() => window.__aboutFrames.length");
            Record($"about: after a reload, {framesDrawnHidden} of {frames} sampled frame(s) drew the remembered About hidden");
            framesDrawnHidden.Should().Be(0, "the remembered panel is restored before paint: nothing is drawn without it and moved down when it arrives");

            studio.AssertClean("a remembered About");
        });
    }

    /// <summary>
    /// The head script waits for a panel its toggle was restored before: a panel that arrives later, inside a container that is not itself the panel, is restored by the pass that
    /// finds it, and nothing is left waiting afterwards, so a later panel with the same id is not restored by a value from before.
    /// </summary>
    [BrowserFact]
    public async Task A_panel_that_arrives_after_its_toggle_is_restored_and_no_stale_value_restores_a_later_one()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-remember-late-panel", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await studio.GoAsync(fixture.Root.StudioUrl("marten/documents"));
            await page.Locator(".ms-sidebar-inner details.ms-rail-fold").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await studio.WaitForInteractiveAsync();

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                async () => {
                    const frames = () => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
                    const before = window.localStorage.getItem('ms_open');
                    window.localStorage.setItem('ms_open', JSON.stringify({ 'probe:late': 1 }));

                    // The toggle is inserted with no panel in the document: its state is restored and the panel is waited for.
                    const host = document.createElement('div');
                    host.innerHTML = '<button type="button" data-ms-toggle="probe:late" aria-controls="probe-late-panel" aria-expanded="false">probe</button>';
                    document.body.appendChild(host);
                    await frames();
                    const toggleOpen = host.querySelector('button').getAttribute('aria-expanded');

                    // The panel arrives later, nested in a container that is not itself the panel.
                    const later = document.createElement('div');
                    later.innerHTML = '<section><div id="probe-late-panel" hidden>probe</div></section>';
                    document.body.appendChild(later);
                    await frames();
                    const restored = !document.getElementById('probe-late-panel').hasAttribute('hidden');

                    // The visitor's own choice closes it (the toggle finds the panel); a fresh panel with the same id then arrives, and nothing is left to restore it.
                    const hidden = window.martenStudio.remember.hide('probe:late');
                    later.remove();
                    const fresh = document.createElement('div');
                    fresh.innerHTML = '<section><div id="probe-late-panel" hidden>probe</div></section>';
                    document.body.appendChild(fresh);
                    await frames();
                    const freshStaysHidden = document.getElementById('probe-late-panel').hasAttribute('hidden');

                    host.remove();
                    fresh.remove();
                    if (before === null) { window.localStorage.removeItem('ms_open'); } else { window.localStorage.setItem('ms_open', before); }
                    return { toggleOpen, restored, hidden, freshStaysHidden };
                }
                """);

            m.GetProperty("toggleOpen").GetString().Should().Be("true", "the toggle's stored state is restored when it is inserted");
            m.GetProperty("restored").GetBoolean().Should().BeTrue("a panel that arrives after its toggle, nested in a container, is restored by the pass that finds it");
            m.GetProperty("hidden").GetBoolean().Should().BeTrue();
            m.GetProperty("freshStaysHidden").GetBoolean().Should().BeTrue("nothing waits for the id any more, so a later panel with it is not restored by a value from before");
            studio.AssertClean("a panel that arrives after its toggle");
        });
    }

    /// <summary>
    /// UX3-CHROME 1 below 1024 px: the rail is 56 px wide and a section is its chevron, with a tooltip that names it; the fold works there too, from the keyboard,
    /// and the document does not scroll sideways.
    /// </summary>
    [BrowserFact]
    public async Task The_narrow_rail_keeps_its_folds_as_a_chevron_with_a_name_and_the_keyboard_works()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-rail-narrow", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(900, 800);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/documents"));
            await page.Locator(".ms-sidebar-inner details.ms-rail-fold").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-sidebar').getBoundingClientRect().width <= 60", null, Wait);

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const folds = [...document.querySelectorAll('.ms-sidebar-inner details.ms-rail-fold')];
                    const summaries = folds.map(f => f.querySelector(':scope > summary'));
                    return {
                        width: document.querySelector('.ms-sidebar').getBoundingClientRect().width,
                        summaries: summaries.map(s => ({ visible: s.checkVisibility(), width: s.getBoundingClientRect().width, height: s.getBoundingClientRect().height, name: s.querySelector('.ms-rail-fold-name')?.textContent.trim(), title: s.getAttribute('title'), headingVisible: s.querySelector('.ms-sidebar-section').checkVisibility() })),
                        sideways: document.querySelector('.ms-content').scrollWidth - document.querySelector('.ms-content').clientWidth,
                    };
                }
                """);
            Record($"rail narrow: rail {m.GetProperty("width").GetDouble():0.#} px wide, {m.GetProperty("summaries").GetArrayLength()} fold summaries of {m.GetProperty("summaries")[0].GetProperty("height").GetDouble():0.#} px");
            m.GetProperty("width").GetDouble().Should().BeLessThanOrEqualTo(60);
            foreach (JsonElement summary in m.GetProperty("summaries").EnumerateArray())
            {
                summary.GetProperty("visible").GetBoolean().Should().BeTrue("a section is its chevron on the 56 px rail");
                summary.GetProperty("width").GetDouble().Should().BeLessThanOrEqualTo(60);
                summary.GetProperty("height").GetDouble().Should().BeGreaterThanOrEqualTo(20, "a target a finger can hit");
                summary.GetProperty("name").GetString().Should().Be(summary.GetProperty("title").GetString(), "the summary's name on the 56 px rail is the section's title, from its clipped copy");
                summary.GetProperty("title").GetString().Should().NotBeNullOrWhiteSpace("the tooltip names the section");
                summary.GetProperty("headingVisible").GetBoolean().Should().BeFalse("the heading's text goes with the rail's own rule");
            }

            // What the browser's accessibility tree says of the first summary: the section's title, though the heading's text is hidden at this width.
            string snapshot = await page.Locator(".ms-sidebar-inner details.ms-rail-fold > summary").First.AriaSnapshotAsync();
            string firstTitle = await page.Locator(".ms-sidebar-inner details.ms-rail-fold > summary").First.GetAttributeAsync("title") ?? string.Empty;
            snapshot.Should().Contain(firstTitle, "the summary is named by its section on the 56 px rail");

            // A section that does not hold the page folds from the keyboard, and the rail's entries of it go.
            ILocator other = page.Locator(".ms-sidebar-inner details.ms-rail-fold:not([data-ms-current])").First;
            await other.Locator(":scope > summary").FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            (await other.EvaluateAsync<bool>("f => f.open")).Should().BeFalse("Enter folds it on the narrow rail too");
            (await other.Locator("a.ms-nav-link").First.IsVisibleAsync()).Should().BeFalse();
            await page.Keyboard.PressAsync("Space");
            (await other.EvaluateAsync<bool>("f => f.open")).Should().BeTrue();

            m.GetProperty("sideways").GetInt32().Should().Be(0);
            await studio.AssertNoSidewaysScrollAsync("the narrow rail's page");
            studio.AssertClean("the narrow rail's folds");
        });
    }

    /// <summary>
    /// UX3-CHROME 1 below 1024 px: a folded section that wears two badges (the sample's real ones, and a second, a dot, drawn into the strip when it has only one, so the
    /// widest strip is measured) stays inside the 56 px rail: nothing is cut by the rail's edge, the summary does not overflow and the document does not scroll sideways.
    /// </summary>
    [BrowserFact]
    public async Task A_folded_section_wearing_two_badges_fits_the_56_px_rail()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-rail-two-badges", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(900, 800);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/documents"));
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-sidebar').getBoundingClientRect().width <= 60", null, Wait);

            // Operations wears the Health count; a section that wears none is given the sample's own two kinds of badge in its strip, so the test does not depend on the data.
            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                async () => {
                    const folds = [...document.querySelectorAll('.ms-sidebar-inner details.ms-rail-fold:not([data-ms-current])')];
                    const fold = folds.find(f => f.querySelectorAll(':scope > summary .ms-rail-fold-badges .ms-nav-badge').length > 0) ?? folds[0];
                    const strip = fold.querySelector(':scope > summary .ms-rail-fold-badges');
                    const real = strip.querySelectorAll('.ms-nav-badge').length;
                    while (strip.querySelectorAll('.ms-nav-badge').length < 2) {
                        const badge = document.createElement('span');
                        badge.className = strip.querySelectorAll('.ms-nav-badge').length === 0 ? 'ms-nav-badge ms-count ms-count-danger' : 'ms-nav-badge ms-count ms-count-warning ms-count-dot';
                        badge.textContent = strip.querySelectorAll('.ms-nav-badge').length === 0 ? '12' : '';
                        strip.appendChild(badge);
                    }
                    fold.open = false;
                    await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
                    const rail = document.querySelector('.ms-sidebar-inner').getBoundingClientRect();
                    const summary = fold.querySelector(':scope > summary');
                    const box = summary.getBoundingClientRect();
                    const badges = [...strip.querySelectorAll('.ms-nav-badge')].map(b => b.getBoundingClientRect());
                    const chevron = summary.querySelector('.ms-rail-fold-chevron').getBoundingClientRect();
                    const content = document.querySelector('.ms-content');
                    return {
                        real, count: badges.length,
                        railLeft: rail.left, railRight: rail.right, summaryLeft: box.left, summaryRight: box.right,
                        badgesLeft: Math.min(...badges.map(b => b.left)), badgesRight: Math.max(...badges.map(b => b.right)),
                        chevronLeft: chevron.left, chevronRight: chevron.right,
                        summaryOverflow: summary.scrollWidth - summary.clientWidth,
                        railOverflow: document.querySelector('.ms-sidebar-inner').scrollWidth - document.querySelector('.ms-sidebar-inner').clientWidth,
                        sideways: content.scrollWidth - content.clientWidth,
                        badgesVisible: [...strip.querySelectorAll('.ms-nav-badge')].every(b => b.checkVisibility()),
                    };
                }
                """);

            Record($"rail narrow, folded section with two badges ({m.GetProperty("real").GetInt32()} real): rail {m.GetProperty("railLeft").GetDouble():0.#}-{m.GetProperty("railRight").GetDouble():0.#}, badges {m.GetProperty("badgesLeft").GetDouble():0.#}-{m.GetProperty("badgesRight").GetDouble():0.#}, chevron {m.GetProperty("chevronLeft").GetDouble():0.#}-{m.GetProperty("chevronRight").GetDouble():0.#}");
            m.GetProperty("count").GetInt32().Should().Be(2);
            m.GetProperty("badgesVisible").GetBoolean().Should().BeTrue("a folded section's badges are drawn");
            m.GetProperty("badgesLeft").GetDouble().Should().BeGreaterThanOrEqualTo(m.GetProperty("railLeft").GetDouble(), "nothing is cut at the rail's left edge");
            m.GetProperty("chevronRight").GetDouble().Should().BeLessThanOrEqualTo(m.GetProperty("railRight").GetDouble(), "nothing is cut at the rail's right edge");
            m.GetProperty("badgesRight").GetDouble().Should().BeLessThanOrEqualTo(m.GetProperty("chevronLeft").GetDouble() + 1, "the badges stand before the chevron, not over it");
            m.GetProperty("summaryOverflow").GetInt32().Should().BeLessThanOrEqualTo(0, "the summary does not overflow");
            m.GetProperty("railOverflow").GetInt32().Should().BeLessThanOrEqualTo(0, "the rail does not scroll sideways");
            m.GetProperty("sideways").GetInt32().Should().Be(0);
            await studio.AssertNoSidewaysScrollAsync("the narrow rail with a folded section wearing two badges");
        });
    }

    // ---- UX3-POLISH-2 (D55): what the verification pass found ---------------------------------------------------------------------

    /// <summary>
    /// UX3-POLISH-2 1/5: a collection's documents come before the rail's side panels at phone widths. At 390 px the documents table starts above the rail and within the
    /// first screen, and the document does not scroll sideways; at 1440 px nothing moved: the rail is on the left of the list. Exact pixels are recorded, not asserted.
    /// </summary>
    [BrowserFact]
    public async Task A_collections_documents_come_before_the_side_panels_at_390_px_and_beside_them_at_1440()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-documents-order", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            const string Measure = """
                () => {
                    const main = document.querySelector('.ms-doc-main [data-ms-main]');
                    const rail = document.querySelector('.ms-doc-rail');
                    const m = main.getBoundingClientRect();
                    const r = rail.getBoundingClientRect();
                    return { mainTop: m.top + scrollY, mainLeft: m.left, railTop: r.top + scrollY, railLeft: r.left, railBottom: r.bottom + scrollY, documentHeight: document.documentElement.scrollHeight };
                }
                """;

            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/documents/customer?size=10"));
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-doc-table tbody tr') !== null", null, Wait);
            JsonElement wide = await page.EvaluateAsync<JsonElement>(Measure);
            Record($"documents order, 1440x900: documents top {wide.GetProperty("mainTop").GetDouble():0.#} px, rail top {wide.GetProperty("railTop").GetDouble():0.#} px, rail left {wide.GetProperty("railLeft").GetDouble():0.#} px, list left {wide.GetProperty("mainLeft").GetDouble():0.#} px");
            wide.GetProperty("railLeft").GetDouble().Should().BeLessThan(wide.GetProperty("mainLeft").GetDouble(), "at 1440 px the rail stands to the left of the list: nothing moved");

            await page.SetViewportSizeAsync(390, 844);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            JsonElement narrow = await page.EvaluateAsync<JsonElement>(Measure);
            double top = narrow.GetProperty("mainTop").GetDouble();
            Record($"documents order, 390x844: documents top {top:0.#} px, rail top {narrow.GetProperty("railTop").GetDouble():0.#} px, rail bottom {narrow.GetProperty("railBottom").GetDouble():0.#} px, document {narrow.GetProperty("documentHeight").GetDouble():0.#} px tall");
            top.Should().BeLessThan(narrow.GetProperty("railTop").GetDouble(), "at 390 px the documents come first and the side panels after them");
            top.Should().BeLessThan(480, "the phone's first screen shows documents: the list starts well inside the first screen");
            await studio.AssertNoSidewaysScrollAsync("the documents list at 390 px");

            studio.AssertClean("the documents order scenario");
        });
    }

    /// <summary>UX3-POLISH-2 5/5: the Documents index, with no collection picked, draws one main content (its empty state), and the list pages draw one once loaded.</summary>
    [BrowserFact]
    public async Task The_documents_index_the_streams_and_the_event_types_each_draw_one_main_content_once_loaded()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-main-in-every-state", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);

            foreach ((string name, string address, string ready) in new[]
            {
                ("documents index", "marten/documents", ".ms-doc-main .ms-empty-title"),
                ("streams", "marten/events/streams", "[data-ms-main]"),
                ("event types", "marten/events/types", "[data-ms-main]"),
            })
            {
                await studio.GoAsync(fixture.Root.StudioUrl(address));
                await page.Locator(ready).First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
                int visible = await page.EvaluateAsync<int>("() => [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility()).length");
                Record($"main content in every state, {name}: {visible} visible main content(s)");
                visible.Should().Be(1, name + " draws exactly one visible main content once it has loaded");
            }

            studio.AssertClean("the main-content scenario");
        });
    }
}
