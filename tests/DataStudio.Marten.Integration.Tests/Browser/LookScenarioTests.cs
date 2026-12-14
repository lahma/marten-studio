using System.Text.Json;

using Microsoft.Playwright;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// UX3-LOOK (D55), in a real browser against the sample host: how the tokens are used. A stylesheet test can show that a rule is in the
/// file; only a browser shows that it won the cascade, that nothing later undid it, and what it did to a page. Each scenario records its
/// numbers in <c>browser-measurements/look.txt</c> and asserts only what holds in any font (CI runs Linux).
/// </summary>
[Collection(BrowserSuite.Name)]
public class LookScenarioTests(BrowserSuiteFixture fixture)
{
    private static readonly PageWaitForFunctionOptions Wait = new() { Timeout = 30_000 };

    private static readonly string MeasurementsPath = Path.Combine(AppContext.BaseDirectory, "browser-measurements", "look.txt");

    /// <summary>Pages of every kind of layout the look changes: lists, reports, monitors, a details page and the overviews.</summary>
    private static readonly string[] Pages =
    [
        "marten",
        "marten/events/streams",
        "marten/stores",
        "marten/config",
        "marten/projections",
        "marten/events/flow",
        "marten/documents/customer?size=10",
        "postgres/health",
        "postgres/server",
        "postgres/maintenance",
        "postgres/database/connection",
        "postgres/database/sessions",
    ];

    private static void Record(string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MeasurementsPath)!);
        File.AppendAllText(MeasurementsPath, line + Environment.NewLine);
    }

    /// <summary>Whole body rows inside the window, and the height of the first.</summary>
    private const string MeasureRows =
        """
        () => {
            const rows = [...document.querySelectorAll('[data-ms-main] tbody tr')].map(r => r.getBoundingClientRect());
            return {
                rowHeight: rows.length === 0 ? 0 : rows[0].height,
                whole: rows.filter(r => r.top >= 0 && r.bottom <= window.innerHeight).length,
                count: rows.length,
                documentHeight: document.documentElement.scrollHeight,
            };
        }
        """;

    /// <summary>Every visible element the browser draws in capitals, outside a column header or a house-style section heading.</summary>
    private const string Uppercased =
        """
        () => [...document.querySelectorAll('.ms-content *')]
            .filter(e => e.checkVisibility() && e.childNodes.length > 0 && [...e.childNodes].some(n => n.nodeType === 3 && n.textContent.trim().length > 0))
            .filter(e => getComputedStyle(e).textTransform === 'uppercase')
            .filter(e => !e.closest('thead th, .ms-table-header th, .ms-section > h2, .ms-ovw-region-head > h2, .ms-conn-compare-summary .ms-section-title'))
            .map(e => e.tagName.toLowerCase() + '.' + [...e.classList].join('.') + ': ' + e.textContent.trim().slice(0, 30))
        """;

    /// <summary>Every bordered table, list or key-value block with a bordered ancestor below the content column.</summary>
    private const string BoxesInBoxes =
        """
        () => {
            const bordered = (e) => { const c = getComputedStyle(e); return ['Top','Right','Bottom','Left'].filter(s => parseFloat(c['border'+s+'Width']) > 0 && c['border'+s+'Style'] !== 'none' && c['border'+s+'Color'] !== 'rgba(0, 0, 0, 0)').length >= 3; };
            const out = [];
            for (const t of document.querySelectorAll('.ms-content .ms-table, .ms-content .ms-list, .ms-content .ms-kv, .ms-content .ms-config-grid')) {
                if (!bordered(t) || !t.checkVisibility()) continue;
                for (let e = t.parentElement; e && !e.classList.contains('ms-content'); e = e.parentElement) {
                    if (bordered(e) && !e.matches('dialog, [popover], details')) { out.push(t.className.split(' ')[0] + ' in ' + e.tagName.toLowerCase() + '.' + [...e.classList].join('.')); }
                }
            }
            return out;
        }
        """;

    [BrowserFact]
    public async Task The_streams_list_shows_eighteen_or_more_whole_rows_at_1440_by_900_and_each_is_about_thirty_two_pixels()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "look-streams-rows", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/events/streams"));
            await page.WaitForFunctionAsync("() => document.querySelectorAll('[data-ms-main] tbody tr').length >= 20", null, Wait);

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureRows);
            double rowHeight = m.GetProperty("rowHeight").GetDouble();
            int whole = m.GetProperty("whole").GetInt32();
            Record($"streams: first row {rowHeight:0.#} px (was 41.3), {whole} whole rows in the window at 1440x900 (was 14), {m.GetProperty("count").GetInt32()} rows, document {m.GetProperty("documentHeight").GetDouble():0.#} px");

            rowHeight.Should().BeLessThanOrEqualTo(34, "a row is 32 px, plus what a font adds");
            whole.Should().BeGreaterThanOrEqualTo(17, "the plan: 14 whole rows became about 18");
            studio.AssertClean("the streams page");
        });
    }

    [BrowserFact]
    public async Task Nothing_is_uppercase_but_a_column_header_and_a_house_style_heading_and_no_table_sits_in_another_box()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "look-pages", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);

            foreach (string address in Pages)
            {
                await studio.GoAsync(fixture.Root.StudioUrl(address));
                await page.WaitForFunctionAsync("() => document.querySelector('[data-ms-main]') !== null", null, Wait);

                // The rail's own tables and the header controls draw their own words; the content column is what a page packet built.
                string[] capitals = await page.EvaluateAsync<string[]>(Uppercased);
                string[] nested = await page.EvaluateAsync<string[]>(BoxesInBoxes);
                Record($"{address}: uppercase outside a column header or house heading {capitals.Length} {string.Join(" | ", capitals.Take(3))}; tables in another box {nested.Length} {string.Join(" | ", nested.Take(3))}");

                capitals.Should().BeEmpty($"{address}: uppercase is for column headers");
                nested.Should().BeEmpty($"{address}: one level of box");
            }

            studio.AssertClean("the pages the look touches");
        });
    }

    [BrowserFact]
    public async Task A_stripe_is_drawn_on_what_needs_attention_and_not_on_what_is_fine()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "look-stripes", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/health"));
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-finding-row') !== null", null, Wait);

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const width = (e) => parseFloat(getComputedStyle(e).borderLeftWidth);
                    const rows = [...document.querySelectorAll('.ms-finding-row')];
                    const pick = (cls) => rows.filter(r => r.classList.contains(cls)).map(width);
                    return { info: pick('ms-finding-info'), warning: pick('ms-finding-warning'), critical: pick('ms-finding-critical'), ok: pick('ms-finding-ok') };
                }
                """);

            Record("health: left stripe widths info " + m.GetProperty("info") + ", warning " + m.GetProperty("warning") + ", critical " + m.GetProperty("critical") + ", ok " + m.GetProperty("ok"));

            foreach (JsonElement width in m.GetProperty("info").EnumerateArray().Concat(m.GetProperty("ok").EnumerateArray()))
            {
                width.GetDouble().Should().Be(1, "an info or an ok finding says so with its dot and word, not with a stripe");
            }

            m.GetProperty("info").GetArrayLength().Should().BeGreaterThan(0, "the sample has an info finding");
            foreach (JsonElement width in m.GetProperty("warning").EnumerateArray().Concat(m.GetProperty("critical").EnumerateArray()))
            {
                width.GetDouble().Should().BeGreaterThanOrEqualTo(3, "a warning or a critical finding is the one that asks for attention");
            }

            studio.AssertClean("the health page");
        });
    }
}
