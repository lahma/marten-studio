using System.Text.Json;

using DataStudio.Marten.Integration.Tests.Health;

using Microsoft.Playwright;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// UX3-PG-MONITORS-A fixes (D55), in a real browser: the Statements page against a Postgres that has <c>pg_stat_statements</c> loaded, which the suite's
/// shared server has not, so the page the other scenarios see is its status notice. The sample host is pointed at a database of the statement checks' own
/// server (<see cref="StatementsServerFixture" />, never reused), as the large-data pass points one at its own.
/// </summary>
[Collection(BrowserSuite.Name)]
public class StatementsBrowserScenarioTests(BrowserSuiteFixture browsers, StatementsServerFixture server) : IClassFixture<StatementsServerFixture>
{
    private static readonly int[] PhoneWidths = [390, 375];

    private static readonly PageWaitForFunctionOptions Wait = new() { Timeout = 30_000 };

    private static readonly string MeasurementsPath = Path.Combine(AppContext.BaseDirectory, "browser-measurements", "page-anatomy.txt");

    private static void Record(string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MeasurementsPath)!);
        File.AppendAllText(MeasurementsPath, line + Environment.NewLine);
    }

    /// <summary>The statements table leads the page, below only its notices and controls, and the page does not scroll sideways at 390 and 375 px.</summary>
    [BrowserFact]
    public async Task The_statements_table_leads_within_300_px_less_its_optional_notices_and_does_not_scroll_sideways_at_390_and_375()
    {
        string database = await StatementsLive.CreateDatabaseAsync(server.ConnectionString, "browser_statements");

        await using SampleHost host = await SampleHost.StartAsync(database);
        await SampleHost.WaitForSeedAsync(database);
        await BrowserSuiteFixture.WarmUpAsync(browsers.Browser, host);

        await BrowserScenario.RunAsync(browsers.Browser, "page-anatomy-statements-table", host, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(host.StudioUrl("postgres/statements"));

            ILocator rows = page.Locator("[data-ms-main] table.ms-stmts-table tbody tr");

            // The statement sweep is kept for five minutes and the page shows its latest; Refresh reads again once it is older.
            await page.Locator("[data-ms-main], .ms-stmts-status, .ms-capability-disabled").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 60_000 });
            await rows.First.WaitForAsync(new LocatorWaitForOptions { Timeout = 60_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const main = document.querySelector('[data-ms-main]');
                    const table = main.querySelector('table.ms-stmts-table');
                    return {
                        mainTop: main.getBoundingClientRect().top,
                        tableTop: table.getBoundingClientRect().top,
                        documentHeight: document.documentElement.scrollHeight,
                        visibleMains: [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility()).length,
                        title: document.querySelector('.ms-page-head .ms-page-title')?.textContent ?? '',
                        optionalAbove: [...document.querySelectorAll('.ms-page > .ms-stmts-window, .ms-page > .ms-stmts-basis, .ms-page > .ms-stmts-withheld, .ms-page > .ms-mark-alert')]
                            .filter(e => e.checkVisibility())
                            .reduce((sum, e) => sum + e.getBoundingClientRect().height + parseFloat(getComputedStyle(e.parentElement).rowGap || '0'), 0),
                        above: [...document.querySelectorAll('.ms-page > *')]
                            .filter(e => e.checkVisibility() && (e.compareDocumentPosition(main) & Node.DOCUMENT_POSITION_FOLLOWING) !== 0 && !e.contains(main))
                            .map(e => e.matches('.ms-page-head, .ms-stmts-window, .ms-stmts-basis, .ms-stmts-withheld, .ms-stmts-controls, .ms-mark-alert, .ms-stmts-status') ? 'ok' : e.tagName.toLowerCase() + '.' + [...e.classList].join('.')),
                        stack: [...document.querySelectorAll('.ms-page > *')].filter(e => e.checkVisibility()).map(e => {
                            const r = e.getBoundingClientRect();
                            return (e.tagName.toLowerCase() + '.' + [...e.classList].join('.') + ' ' + Math.round(r.top) + '+' + Math.round(r.height));
                        }),
                    };
                }
                """);
            double top = m.GetProperty("mainTop").GetDouble();
            Record($"statements page with a table (1440x900): main content top {top:0.#} px, table top {m.GetProperty("tableTop").GetDouble():0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px");
            Record("  stack: " + string.Join(" | ", m.GetProperty("stack").EnumerateArray().Select(static x => x.GetString())));

            m.GetProperty("title").GetString().Should().Be("Statements");
            m.GetProperty("visibleMains").GetInt32().Should().Be(1);

            // The header and the table's controls are the page's own and stand above the table within the budget. The notices are not counted against
            // it, each with the page's gap (D55 rule 1: the budget is measured on the quiet page): the window line, whose length follows how long the
            // counters have run (three lines on a sample started a minute ago), the statistics basis, a withheld text and a mark that no longer holds.
            double optional = m.GetProperty("optionalAbove").GetDouble();
            Record($"  optional notices above the table: {optional:0.#} px, so the budget is measured on {top - optional:0.#} px");
            m.GetProperty("above").EnumerateArray().Select(static x => x.GetString()).Should().OnlyContain(static x => x == "ok", "only the header, the notices and the controls stand above the table");
            top.Should().BeGreaterThan(0);
            (top - optional).Should().BeLessThanOrEqualTo(300, "the statements start on the first screen, less the notices above them");

            foreach (int width in PhoneWidths)
            {
                await page.SetViewportSizeAsync(width, 900);
                await page.WaitForFunctionAsync($"() => document.documentElement.clientWidth <= {width}", null, Wait);
                await studio.AssertNoSidewaysScrollAsync($"the Statements page at {width} px");
            }

            studio.AssertClean("the Statements page with statements");
        });
    }

    /// <summary>
    /// UX3-POLISH item 7 (fixed): the window line is a notice, drawn whole. Its first sentence, the period the totals cover, stands whole and wraps, never cut and never in a fold; the sentence that
    /// explains a window the checks have not watched yet is the note beside it, in an <c>InfoHint</c>. The page's budget is unchanged (the quiet-page test subtracts the line).
    /// </summary>
    [BrowserFact]
    public async Task The_window_line_is_a_notice_drawn_whole_with_its_explanation_in_a_note()
    {
        string database = await StatementsLive.CreateDatabaseAsync(server.ConnectionString, "browser_statements_window");

        await using SampleHost host = await SampleHost.StartAsync(database);
        await SampleHost.WaitForSeedAsync(database);
        await BrowserSuiteFixture.WarmUpAsync(browsers.Browser, host);

        await BrowserScenario.RunAsync(browsers.Browser, "polish-statements-window", host, "admin", async studio =>
        {
            IPage page = studio.Page;

            foreach (int width in PhoneWidths.Prepend(1440))
            {
                await page.SetViewportSizeAsync(width, 900);
                await studio.GoAsync(host.StudioUrl("postgres/statements"));
                await page.Locator(".ms-page > .ms-stmts-window").WaitForAsync(new LocatorWaitForOptions { Timeout = 60_000 });

                JsonElement m = await page.EvaluateAsync<JsonElement>(
                    """
                    () => {
                        const row = document.querySelector('.ms-page > .ms-stmts-window');
                        const line = row.querySelector('.ms-line-disclosure-notice');
                        const text = line.querySelector('.ms-line-disclosure-text');
                        const style = getComputedStyle(text);
                        const lineHeight = parseFloat(style.lineHeight) || parseFloat(style.fontSize) * 1.5;
                        return {
                            lines: Math.round(text.getBoundingClientRect().height / lineHeight),
                            cut: text.scrollWidth > text.clientWidth + 1 || style.overflow === 'hidden' || style.textOverflow === 'ellipsis' || style.whiteSpace === 'nowrap',
                            whole: text.textContent.trim().length > 0 && text.textContent.trim().endsWith('.'),
                            visible: row.checkVisibility() && text.checkVisibility() && row.closest('details, [hidden], [popover], .ms-about') === null,
                            tag: line.tagName.toLowerCase(),
                            hint: row.querySelector('.ms-hint-popover')?.textContent.trim().slice(0, 40) ?? null,
                            words: text.textContent.trim().split(/\s+/).length,
                            height: row.getBoundingClientRect().height,
                        };
                    }
                    """);
                Record($"statements window line at {width}: {m.GetProperty("lines").GetInt32()} line(s), {m.GetProperty("height").GetDouble():0.#} px, {m.GetProperty("words").GetInt32()} words drawn whole, note \"{m.GetProperty("hint").GetString()}\"");

                m.GetProperty("tag").GetString().Should().Be("p", "a notice with no body is a plain line, not a fold");
                m.GetProperty("visible").GetBoolean().Should().BeTrue("the window changes how to read the numbers: on screen, in no fold and no About");
                m.GetProperty("cut").GetBoolean().Should().BeFalse("a notice is never cut");
                m.GetProperty("whole").GetBoolean().Should().BeTrue("the first sentence stands whole");
                m.GetProperty("hint").GetString().Should().StartWith("A window appears once", "the explanation is the note beside it, word for word");

                await studio.AssertNoSidewaysScrollAsync($"the Statements window line at {width} px");
            }

            // UX3-POLISH item 8: the studio's own cost is one sentence with its explanation in a note (it was about ten lines of standing text).
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(host.StudioUrl("postgres/statements"));
            await page.Locator(".ms-stmts-studio").WaitForAsync(new LocatorWaitForOptions { Timeout = 60_000 });
            JsonElement cost = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const line = document.querySelector('.ms-stmts-studio');
                    const lineHeight = parseFloat(getComputedStyle(line).lineHeight) || parseFloat(getComputedStyle(line).fontSize) * 1.5;
                    const sentence = [...line.childNodes].filter(n => n.nodeType === Node.TEXT_NODE).map(n => n.textContent).join('');
                    return {
                        height: line.getBoundingClientRect().height,
                        lines: Math.round(line.getBoundingClientRect().height / lineHeight),
                        tag: line.tagName.toLowerCase(),
                        sentence,
                        noteWords: line.querySelector('.ms-hint-popover').textContent.trim().split(/\s+/).length,
                    };
                }
                """);
            Record($"statements, the studio's own cost: {cost.GetProperty("lines").GetInt32()} line(s), {cost.GetProperty("height").GetDouble():0.#} px, the note holds {cost.GetProperty("noteWords").GetInt32()} words (was about ten lines of text)");
            cost.GetProperty("tag").GetString().Should().Be("p");
            cost.GetProperty("sentence").GetString().Should().MatchRegex(@"^The studio itself: \d+\.\d\d s of database time over \d+ connections? to this database in the last \d+ minutes\.$");
            cost.GetProperty("lines").GetInt32().Should().BeLessThanOrEqualTo(2);

            studio.AssertClean("the Statements window line");
        });
    }
}
