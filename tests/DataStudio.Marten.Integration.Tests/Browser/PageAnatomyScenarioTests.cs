using System.Text.Json;

using Microsoft.Playwright;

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

    private static readonly int[] Widths = [1440, 1100, 1030];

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

            MeasureResult m = await MeasureAsync(studio.Page, Measure, new { editor = "#ms-query-where", region = ".ms-workbench-result .ms-table-scroll", rows = "table.ms-query-marten-rows tbody tr" });
            Record($"where: gap between editor and grid {m.Gap:0.#} px, rows wholly in the window {m.RowsInside} of {m.RowCount}, editor bottom {m.EditorBottom:0.#}, grid top {m.RegionTop:0.#}");

            m.Gap.Should().BeLessThanOrEqualTo(48);
            m.RowsInside.Should().BeGreaterThanOrEqualTo(12);
            m.VisibleMains.Should().Be(1);

            studio.AssertClean("running a where clause on customer");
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
                        const pair = element => { const style = getComputedStyle(element); return ratio(parse(style.color), parse(style.backgroundColor)); };
                        return [
                            pair(document.querySelector('table.ms-query-grid thead th')),
                            pair(document.querySelector('.ms-query-readonly-chip')),
                            pair(document.querySelector('.ms-workbench-tools .ms-query-tab-active')),
                        ];
                    }
                    """);
                Record($"{theme}: contrast sticky header {ratios[0]:0.##}, read-only chip {ratios[1]:0.##}, active tab {ratios[2]:0.##}");
                ratios[0].Should().BeGreaterThanOrEqualTo(4.5, $"the sticky header row reads in the {theme} theme");
                ratios[1].Should().BeGreaterThanOrEqualTo(4.5, $"the read-only chip reads in the {theme} theme");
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
}
