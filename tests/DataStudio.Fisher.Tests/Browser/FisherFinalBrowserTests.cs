using System.Text.Json;

using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// UX3-FINAL (D55, D56), in a real browser on the Fisher sample, with IBM Plex loaded: no visible element draws in a browser default font, the Dead letters list starts within the 300 px budget
/// of the quiet page, and Relationships has exactly one visible, non-empty main content at 390 px as at 1440 px.
/// </summary>
[Collection(FisherBrowserSuite.Name)]
public sealed class FisherFinalBrowserTests(BrowserSuiteFixture fixture) : FisherBrowserTests(fixture)
{
    private static readonly string[] FisherPaths = ["", "documents", "events/feed", "events/dead-letters", "projections", "schema", "config"];

    private static readonly string[] SqlitePaths = ["database", "database/connection", "storage", "relationships", "query"];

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

    /// <summary>Waits for both families the studio ships to be in use, so what the test measures is the face and not the fallback.</summary>
    private static async Task PlexIsLoadedAsync(StudioPage studio) =>
        await studio.Page.WaitForFunctionAsync(
            "() => document.fonts.status === 'loaded' && document.fonts.check('16px \"IBM Plex Sans\"') && document.fonts.check('16px \"IBM Plex Mono\"')",
            null,
            new PageWaitForFunctionOptions { Timeout = Timeout });

    /// <summary>
    /// Every visible element that draws text, and every form control and code element, has the studio's Plex Sans or Plex Mono as its first family: the pages below hold the elements that drew in
    /// Arial and in <c>monospace</c> (the rail's actions, segmented options, copy and expander buttons, a bare <c>code</c> in a disclosure, a remedy, a collapsible).
    /// </summary>
    [BrowserFact]
    public async Task No_visible_element_of_the_studio_draws_in_a_browser_default_font()
    {
        await AdminAsync("fisher-fonts", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(1440, 900);
            List<string> offenders = [];

            foreach (string path in FisherPaths)
            {
                await OpenAsync(studio, path);
                await SettledAsync(studio);
                await PlexIsLoadedAsync(studio);
                offenders.AddRange(await OffendersAsync(studio, "fisher/" + path));
            }

            foreach (string path in SqlitePaths)
            {
                await OpenSqliteAsync(studio, path);
                await SettledAsync(studio);
                await PlexIsLoadedAsync(studio);
                offenders.AddRange(await OffendersAsync(studio, "sqlite/" + path));
            }

            offenders.Should().BeEmpty("no element of the studio draws in a browser default font (D56): {0}", string.Join("; ", offenders));
        });
    }

    private static async Task<List<string>> OffendersAsync(StudioPage studio, string page)
    {
        string[] found = await studio.Page.EvaluateAsync<string[]>(
            """
            () => {
                const allowed = new Set(['IBM Plex Sans', 'IBM Plex Mono']);
                const always = new Set(['BUTTON', 'INPUT', 'SELECT', 'TEXTAREA', 'CODE', 'KBD', 'SAMP', 'PRE']);
                const skip = new Set(['SCRIPT', 'STYLE', 'OPTION', 'HEAD', 'TITLE', 'NOSCRIPT']);
                const out = new Map();
                for (const e of document.body.querySelectorAll('*')) {
                    if (skip.has(e.tagName) || !e.checkVisibility()) continue;
                    const ownText = [...e.childNodes].some(n => n.nodeType === 3 && n.textContent.trim().length > 0);
                    if (!ownText && !always.has(e.tagName)) continue;
                    const first = getComputedStyle(e).fontFamily.split(',')[0].trim().replace(/^["']|["']$/g, '');
                    if (!allowed.has(first)) {
                        const key = e.tagName.toLowerCase() + (typeof e.className === 'string' && e.className ? '.' + e.className.trim().split(/\s+/).join('.') : '') + ' [' + first + ']';
                        out.set(key, (out.get(key) || 0) + 1);
                    }
                }
                return [...out].map(([k, n]) => k + ' x' + n);
            }
            """);

        return [.. found.Select(x => page + ": " + x)];
    }

    /// <summary>
    /// The Dead letters list starts within 300 px of the top of the window at 1440x900 on the quiet page: the standing parking line (and its gap) is taken out first, as every page's measurement
    /// does. A capability this module does not offer is one plain line (D55 rule 4) and the filters stand in one row.
    /// </summary>
    [BrowserFact]
    public async Task The_dead_letters_list_starts_within_the_quiet_page_budget_with_plex_loaded()
    {
        await AdminAsync("fisher-dead-letters-anatomy", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(1440, 900);
            await OpenAsync(studio, "events/dead-letters");
            await PlexIsLoadedAsync(studio);
            await VisibleAsync(studio.Page.Locator("table.ms-table tbody tr.ms-table-row").First);
            await ShowsAsync(Content(studio), "Managing dead letters is not available here.");

            JsonElement m = await studio.Page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const mains = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility());
                    const notice = document.querySelector('.ms-dl-parked-notice');
                    const standing = notice === null ? 0 : notice.nextElementSibling.getBoundingClientRect().top - notice.getBoundingClientRect().top;
                    const capability = document.querySelector('.ms-capability-disabled');
                    return {
                        mainTop: mains[0].getBoundingClientRect().top,
                        visibleMains: mains.length,
                        standing,
                        capabilityHeight: capability.getBoundingClientRect().height,
                        capabilityIsLine: capability.tagName === 'P' && capability.closest('.ms-alert') === null,
                    };
                }
                """);
            double top = m.GetProperty("mainTop").GetDouble();
            double standing = m.GetProperty("standing").GetDouble();
            double quiet = top - standing;
            string directory = Path.Combine(AppContext.BaseDirectory, "browser-measurements");
            Directory.CreateDirectory(directory);
            await File.AppendAllTextAsync(
                Path.Combine(directory, "page-anatomy.txt"),
                $"fisher dead letters (fisher/events/dead-letters, 1440x900): main content top {top:0.#} px, quiet-page top {quiet:0.#} px (standing parking line and its gap {standing:0.#} px), capability line {m.GetProperty("capabilityHeight").GetDouble():0.#} px{Environment.NewLine}");

            m.GetProperty("visibleMains").GetInt32().Should().Be(1, "one visible main content");
            m.GetProperty("capabilityIsLine").GetBoolean().Should().BeTrue("a capability the module does not offer is one plain line, not a box");
            quiet.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(300, "the list starts on the first screen of the quiet page");

            // Each filter's label is one line tall at 1440 (the three filters are in one row there) and at 1024 (where they are stacked), and the page does not scroll sideways.
            foreach ((int width, bool inline) in new[] { (1440, true), (1024, false) })
            {
                await studio.Page.SetViewportSizeAsync(width, 900);
                await studio.Page.WaitForFunctionAsync($"() => document.documentElement.clientWidth <= {width}", null, new PageWaitForFunctionOptions { Timeout = Timeout });
                JsonElement filters = await studio.Page.EvaluateAsync<JsonElement>(FilterLabelsScript);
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
        });
    }

    /// <summary>
    /// Relationships has exactly one visible main content that holds what the visitor sees, at 1440 px (the diagram and the table) and at 390 px, where the diagram is not drawn and the table is:
    /// the marker is never an empty box.
    /// </summary>
    [BrowserFact]
    public async Task Relationships_has_one_visible_main_content_that_holds_what_is_drawn_at_1440_and_at_390()
    {
        await AdminAsync("fisher-relationships-main", async studio =>
        {
            const string Measure =
                """
                () => {
                    const mains = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility());
                    const box = mains[0].getBoundingClientRect();
                    const visibleTable = [...mains[0].querySelectorAll('table')].some(t => t.checkVisibility());
                    return { visibleMains: mains.length, height: box.height, visibleTable, sideways: document.documentElement.scrollWidth > document.documentElement.clientWidth };
                }
                """;

            await studio.Page.SetViewportSizeAsync(1440, 900);
            await OpenSqliteAsync(studio, "relationships");
            await VisibleAsync(studio.Page.Locator("svg.ms-graph-svg"));
            JsonElement wide = await studio.Page.EvaluateAsync<JsonElement>(Measure);
            wide.GetProperty("visibleMains").GetInt32().Should().Be(1, "one visible main content at 1440 px");
            wide.GetProperty("height").GetDouble().Should().BeGreaterThan(100);

            await studio.Page.SetViewportSizeAsync(390, 800);
            await studio.Page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, new PageWaitForFunctionOptions { Timeout = Timeout });
            await VisibleAsync(studio.Page.Locator(".ms-graph-table-panel table.ms-table").First);
            JsonElement narrow = await studio.Page.EvaluateAsync<JsonElement>(Measure);
            narrow.GetProperty("visibleMains").GetInt32().Should().Be(1, "one visible main content at 390 px");
            narrow.GetProperty("height").GetDouble().Should().BeGreaterThan(100, "the marker holds the table the visitor sees, and is not an empty box");
            narrow.GetProperty("visibleTable").GetBoolean().Should().BeTrue();
            narrow.GetProperty("sideways").GetBoolean().Should().BeFalse("the document does not scroll sideways at 390 px");
        });
    }
}
