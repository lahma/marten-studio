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

    /// <summary>Every visible element the browser draws in capitals, outside a column header.</summary>
    private const string Uppercased =
        """
        () => [...document.querySelectorAll('.ms-content *')]
            .filter(e => e.checkVisibility() && e.childNodes.length > 0 && [...e.childNodes].some(n => n.nodeType === 3 && n.textContent.trim().length > 0))
            .filter(e => getComputedStyle(e).textTransform === 'uppercase')
            .filter(e => !e.closest('thead th, .ms-table-header th'))
            .map(e => e.tagName.toLowerCase() + '.' + [...e.classList].join('.') + ': ' + e.textContent.trim().slice(0, 30))
        """;

    /// <summary>
    /// Every bordered table or key-value block with a bordered ancestor below the content column. A <c>details</c>, a dialog and a popover are
    /// exempt: a fold or an overlay is a box of its own on purpose, drawn only when the visitor asked for it.
    /// </summary>
    private const string BoxesInBoxes =
        """
        () => {
            const bordered = (e) => { const c = getComputedStyle(e); return ['Top','Right','Bottom','Left'].filter(s => parseFloat(c['border'+s+'Width']) > 0 && c['border'+s+'Style'] !== 'none' && c['border'+s+'Color'] !== 'rgba(0, 0, 0, 0)').length >= 3; };
            const out = [];
            for (const t of document.querySelectorAll('.ms-content .ms-table, .ms-content .ms-kv, .ms-content .ms-config-grid')) {
                if (!bordered(t) || !t.checkVisibility()) continue;
                for (let e = t.parentElement; e && !e.classList.contains('ms-content'); e = e.parentElement) {
                    if (bordered(e) && !e.matches('dialog, [popover], details')) { out.push(t.className.split(' ')[0] + ' in ' + e.tagName.toLowerCase() + '.' + [...e.classList].join('.')); }
                }
            }
            return out;
        }
        """;

    [BrowserFact]
    public async Task The_streams_list_shows_seventeen_or_more_whole_rows_at_1440_by_900_and_each_is_about_thirty_two_pixels()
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
            whole.Should().BeGreaterThanOrEqualTo(17, "the plan: 14 whole rows became about 18 (19 in the measured run; 17 leaves room for a taller font)");
            studio.AssertClean("the streams page");
        });
    }

    [BrowserFact]
    public async Task Nothing_is_uppercase_but_a_column_header_and_no_table_sits_in_another_box()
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
                Record($"{address}: uppercase outside a column header {capitals.Length} {string.Join(" | ", capitals.Take(3))}; tables in another box {nested.Length} {string.Join(" | ", nested.Take(3))}");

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

    /// <summary>For the first row of a selector: the row's height and the room above and below the first text in it.</summary>
    private const string RowCentring =
        """
        (selector) => {
            const row = document.querySelector(selector);
            const walker = document.createTreeWalker(row, NodeFilter.SHOW_TEXT, { acceptNode: n => n.textContent.trim().length > 0 && n.parentElement.checkVisibility() ? NodeFilter.FILTER_ACCEPT : NodeFilter.FILTER_REJECT });
            const text = walker.nextNode();
            const range = document.createRange();
            range.selectNodeContents(text);
            const box = row.getBoundingClientRect();
            const line = range.getBoundingClientRect();
            return { height: box.height, above: line.top - box.top, below: box.bottom - line.bottom };
        }
        """;

    [BrowserFact]
    public async Task A_row_with_top_aligned_cells_is_about_thirty_two_pixels_and_its_line_is_centred_in_it()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "look-centred-rows", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);

            foreach ((string address, string selector, string ready) in new[]
            {
                ("marten/documents/customer?size=10", ".ms-doc-table tbody tr:not(.ms-doc-preview-row)", ".ms-doc-table tbody tr"),
                ("marten/stores", ".ms-kv-row", ".ms-kv-row"),
            })
            {
                await studio.GoAsync(fixture.Root.StudioUrl(address));
                await page.WaitForFunctionAsync($"() => document.querySelector('{ready}') !== null", null, Wait);

                JsonElement m = await page.EvaluateAsync<JsonElement>(RowCentring, selector);
                double height = m.GetProperty("height").GetDouble();
                double above = m.GetProperty("above").GetDouble();
                double below = m.GetProperty("below").GetDouble();
                Record($"{address} {selector}: row {height:0.#} px, line {above:0.#} px under the top and {below:0.#} px over the bottom");

                height.Should().BeLessThanOrEqualTo(36, $"{address}: a row is 32 px, plus what a font adds");
                Math.Abs(above - below).Should().BeLessThanOrEqualTo(3, $"{address}: the line is centred in its row, not 3 px under the one above and 8 px over the next");
            }

            studio.AssertClean("the rows");
        });
    }

    [BrowserFact]
    public async Task A_focused_document_row_draws_an_inset_ring_that_the_scroll_region_does_not_clip()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "look-row-ring", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/documents/customer?size=10"));
            await page.WaitForFunctionAsync("() => document.querySelector('tr.ms-doc-row') !== null", null, Wait);

            // The row is not focusable until the keyboard packet makes it so: the ring is a rule, so give the row a tab stop for the measurement and ask for the keyboard's focus.
            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const row = document.querySelector('tr.ms-doc-row');
                    row.tabIndex = -1;
                    row.focus({ focusVisible: true });
                    const style = getComputedStyle(row);
                    const probe = document.createElement('span');
                    probe.style.color = 'var(--ms-color-primary-hover)';
                    row.closest('.ms-studio').appendChild(probe);
                    const expected = getComputedStyle(probe).color;
                    probe.remove();
                    const rect = row.getBoundingClientRect();
                    const region = row.closest('.ms-table-wrap').getBoundingClientRect();
                    return { focused: document.activeElement === row, width: style.outlineWidth, style: style.outlineStyle, offset: style.outlineOffset, colour: style.outlineColor, insideRegion: rect.left >= region.left && rect.right <= region.right, expected };
                }
                """);

            Record("document row focus ring: " + m);
            m.GetProperty("focused").GetBoolean().Should().BeTrue();
            m.GetProperty("style").GetString().Should().Be("solid");
            m.GetProperty("width").GetString().Should().Be("2px");
            m.GetProperty("offset").GetString().Should().Be("-2px", "inset, so the scroll region's edge does not clip it");
            m.GetProperty("colour").GetString().Should().Be(m.GetProperty("expected").GetString(), "the ring is the palette's hover shade of the accent, whatever the palette's value");
            m.GetProperty("insideRegion").GetBoolean().Should().BeTrue();
            studio.AssertClean("the documents list");
        });
    }

    /// <summary>
    /// A card's subtitle on the Configuration page holds an identifier (a store key, a document type and its table): at a phone's width the
    /// longest of them wraps inside its card instead of being cut at the card's edge, and the page does not scroll sideways.
    /// </summary>
    [BrowserFact]
    public async Task A_long_identifier_in_a_configuration_cards_subtitle_wraps_inside_the_card_at_390_px()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "look-config-subtitle", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(390, 844);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/config"));
            await page.Locator(".ms-config-card-subtitle").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            // Open every card, so the document types' subtitles (a type and its table) are drawn too.
            await page.EvaluateAsync("() => document.querySelectorAll('.ms-config-card details:not([open])').forEach(d => d.open = true)");

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const subtitles = [...document.querySelectorAll('.ms-config-card-subtitle')].filter(e => e.checkVisibility());
                    const cut = subtitles
                        .filter(e => e.getBoundingClientRect().right > e.closest('.ms-config-card').getBoundingClientRect().right + 0.5)
                        .map(e => e.textContent.trim());
                    const longest = subtitles.reduce((a, e) => Math.max(a, e.textContent.trim().length), 0);
                    return { count: subtitles.length, longest, cut };
                }
                """);

            Record("configuration card subtitles at 390 px: " + m);
            m.GetProperty("count").GetInt32().Should().BePositive();
            m.GetProperty("longest").GetInt32().Should().BeGreaterThan(30, "the sample has an identifier longer than a phone's card is wide");
            m.GetProperty("cut").EnumerateArray().Should().BeEmpty("a subtitle wraps inside its card and is never cut at its edge");
            await studio.AssertNoSidewaysScrollAsync("the configuration page at 390 px");
            studio.AssertClean("the configuration page");
        });
    }
}
