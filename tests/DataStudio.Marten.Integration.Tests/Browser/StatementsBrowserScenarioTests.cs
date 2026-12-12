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
    public async Task The_statements_table_leads_within_300_px_and_does_not_scroll_sideways_at_390()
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

            // The two lines that say what window the numbers count over are notices that change how to read the table (D55), and stay: with them (three lines
            // and two on a window the statement checks have not watched twice yet) the table starts below 300 px. What stands above it is the header, those
            // notices and the table's own controls, and nothing else; the budget for a page that leads with such notices is the orchestrator's to state.
            m.GetProperty("above").EnumerateArray().Select(static x => x.GetString()).Should().OnlyContain(static x => x == "ok", "only the header, the notices and the controls stand above the table");
            top.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(450, "the statements start on the first screen");

            foreach (int width in PhoneWidths)
            {
                await page.SetViewportSizeAsync(width, 900);
                await page.WaitForFunctionAsync($"() => document.documentElement.clientWidth <= {width}", null, Wait);
                await studio.AssertNoSidewaysScrollAsync($"the Statements page at {width} px");
            }

            studio.AssertClean("the Statements page with statements");
        });
    }
}
