using System.Text.Json;

using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The SQLite module's own pages, walked as an operator with every capability on (the sample's configuration) in Chromium, over the files the sample made: the front page and the rail,
/// Overview, Connection and Storage. Each scenario ends by asserting the page made no console error, no uncaught exception and no response of 400 or more.
/// </summary>
[Collection(SqliteBrowserSuite.Name)]
public sealed class ModulePagesBrowserTests(BrowserSuiteFixture fixture) : SqliteBrowserTests(fixture)
{
    private static readonly int[] NarrowWidths = [390, 375];

    private static readonly string[] RailEntries = ["Overview", "Tables", "Connection", "Relationships", "Storage", "Health", "Activity"];

    [BrowserFact]
    public async Task The_front_page_and_the_rail_lead_to_the_SQLite_modules_pages()
    {
        await AdminAsync("front-and-rail", async studio =>
        {
            await studio.GoAsync(Host.Url(SampleSite.StudioPath), scoped: false);

            ILocator page = studio.Page.Locator(".ms-studio");
            await ShowsAsync(page, "SQLite");

            // The rail's entries, each a link the module owns, and the shell's own Activity.
            foreach (string entry in RailEntries)
            {
                await VisibleAsync(studio.Page.Locator("a.ms-nav-link:has(.ms-nav-link-text:text-is('" + entry + "'))"));
            }

            // The sample registers a default source, a memory database and a folder of tenants, and the capabilities chip counts all three on.
            await ShowsAsync(page, "tenants");
            await ShowsAsync(page, "cache");
            await ShowsAsync(page, "3 / 3");

            studio.AssertClean("opening the front page and reading the rail");
        });
    }

    [BrowserFact]
    public async Task Overview_says_which_file_it_is_and_how_it_is_stored()
    {
        await AdminAsync("overview", async studio =>
        {
            await OpenAsync(studio, string.Empty);

            ILocator content = Content(studio);
            await ShowsAsync(content, "Overview");
            await ShowsAsync(content, "demo.db");
            await ShowsAsync(content, "Journal mode");
            await ShowsAsync(content, "wal");
            await ShowsAsync(content, "Page size");
            await ShowsAsync(content, "tables");

            // The two tables SQLite keeps for itself are counted apart and said so (sqlite_sequence and sqlite_stat1).
            await ShowsAsync(content, "leaves out 2 tables SQLite keeps for itself");

            studio.AssertClean("reading Overview");
        });
    }

    [BrowserFact]
    public async Task Health_lists_the_checks_it_ran_over_the_file()
    {
        await AdminAsync("health", async studio =>
        {
            await OpenAsync(studio, "health");

            ILocator content = Content(studio);
            await ShowsAsync(content, "What was checked");
            await ShowsAsync(content, "Foreign key without an index");
            await ShowsAsync(content, "SQLite library with a known vulnerability");

            studio.AssertClean("reading Health");
        });
    }

    [BrowserFact]
    public async Task Connection_shows_the_settings_one_by_one_and_never_the_connection_string()
    {
        await AdminAsync("connection", async studio =>
        {
            await OpenAsync(studio, "database/connection");

            ILocator content = Content(studio);
            await ShowsAsync(content, "How this application connects to this database");
            await ShowsAsync(content, "Foreign Keys");
            await ShowsAsync(content, "Mode=ReadOnly for a file");
            await ShowsAsync(content, "Pooling=False");
            await ShowsAsync(content, "sqlite_version()");

            string text = await content.InnerTextAsync();
            text.Should().NotContain("Foreign Keys=True", "the settings are shown one by one, and the connection string never is (D33)");
            text.Should().NotContain("Data Source=", "the connection string is never shown");

            studio.AssertClean("reading Connection");
        });
    }

    [BrowserFact]
    public async Task Storage_shows_the_files_and_the_pages_and_measures_the_tables_where_the_library_can()
    {
        await AdminAsync("storage", async studio =>
        {
            await OpenAsync(studio, "storage");

            ILocator content = Content(studio);
            await ShowsAsync(content, "database file");
            await ShowsAsync(content, "write-ahead log");
            await ShowsAsync(content, "page size");

            // Measuring reads every page of the file, so it is an action the visitor asks for; a SQLite without the dbstat table (the bundle this suite's host runs on is one) says so instead.
            ILocator measure = studio.Page.Locator("[data-action=measure]");
            ILocator withheld = studio.Page.Locator("[data-note=no-dbstat]");

            await studio.Page.WaitForFunctionAsync(
                "() => document.querySelector('[data-action=measure]') !== null || document.querySelector('[data-note=no-dbstat]') !== null",
                null,
                new PageWaitForFunctionOptions { Timeout = Timeout });

            if (await measure.CountAsync() > 0)
            {
                await measure.ClickAsync();
                await VisibleAsync(content.Locator("table tbody tr"));
                await ShowsAsync(content, "customers");
            }
            else
            {
                await ShowsAsync(withheld, "SQLITE_ENABLE_DBSTAT_VTAB");
            }

            studio.AssertClean("reading Storage and measuring the table sizes");
        });
    }

    // -----------------------------------------------------------------------------------------------------------------------
    // UX3-OVERVIEWS (D55): the SQLite overview as a monitor
    // -----------------------------------------------------------------------------------------------------------------------

    /// <summary>The numbers the overview scenarios measure: the main content's top, the document's height and sideways scroll, and each fact against its line.</summary>
    private const string MeasureOverview =
        """
        () => {
            const main = document.querySelector('[data-ms-main]');
            const lines = [...document.querySelectorAll('.ms-fact-line')];
            const facts = lines.flatMap(line => {
                const box = line.getBoundingClientRect();
                const items = [...line.querySelectorAll('.ms-fact')].map(f => ({ f, r: f.getBoundingClientRect() }));
                const rowStart = Math.min(...items.map(x => x.r.left));
                return items.map(({ f, r }) => ({
                    text: f.textContent.trim().replace(/\s+/g, ' '),
                    overflow: r.right - box.right,
                    startsRow: Math.abs(r.left - rowStart) < 1,
                    dotLeftOfLine: (r.left + parseFloat(getComputedStyle(f, '::before').left)) - box.left,
                }));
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

    [BrowserFact]
    public async Task The_SQLite_overview_leads_with_its_main_content_within_300_px_at_1440_and_does_not_scroll_sideways()
    {
        await AdminAsync("overview-anatomy", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await OpenAsync(studio, string.Empty);
            await page.Locator("[data-ms-main]").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.Locator(".ms-fact-line .ms-fact").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            double top = m.GetProperty("mainTop").GetDouble();
            TestContext.Current.TestOutputHelper?.WriteLine($"SQLite overview at 1440x900: main content top {top:0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px, visible mains {m.GetProperty("mains").GetInt32()}");

            top.Should().BeInRange(0, 300, "the main content starts within 300 px of the top");
            m.GetProperty("mains").GetInt32().Should().Be(1, "one main content");

            // The row of what needs attention is one row: every tile has the same top (nothing else measures it).
            double[] tileTops = [.. m.GetProperty("tileTops").EnumerateArray().Select(static x => x.GetDouble())];
            TestContext.Current.TestOutputHelper?.WriteLine($"SQLite overview tile tops: {string.Join(", ", tileTops.Select(static x => x.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)))}");
            tileTops.Should().OnlyContain(x => Math.Abs(x - tileTops[0]) < 0.5, "every tile of the row of what needs attention has the same top");
            (await page.Locator(".ms-stat-card, .ms-stat-link").CountAsync()).Should().Be(0);

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, new PageWaitForFunctionOptions { Timeout = 30_000 });
            JsonElement narrow = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            TestContext.Current.TestOutputHelper?.WriteLine($"SQLite overview at 390x900: document sideways scroll {narrow.GetProperty("documentOverflow").GetDouble():0.#} px");
            narrow.GetProperty("documentOverflow").GetDouble().Should().BeLessThanOrEqualTo(0, "the document does not scroll sideways at 390 px");

            studio.AssertClean("the SQLite overview");
        });
    }

    [BrowserFact]
    public async Task The_SQLite_overviews_longest_fact_stays_on_its_line_at_375_px_and_a_wrapped_row_starts_with_no_dot()
    {
        await AdminAsync("overview-facts-narrow", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(375, 800);
            await OpenAsync(studio, string.Empty);
            await page.Locator("[data-ms-main]").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.Locator(".ms-fact-line .ms-fact").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            JsonElement[] facts = [.. m.GetProperty("facts").EnumerateArray()];
            facts.Should().NotBeEmpty();

            JsonElement longest = facts.OrderByDescending(static x => x.GetProperty("text").GetString()!.Length).First();
            TestContext.Current.TestOutputHelper?.WriteLine($"SQLite overview at 375 px: {facts.Length} facts, the longest \"{longest.GetProperty("text").GetString()}\" overflows its line by {longest.GetProperty("overflow").GetDouble():0.#} px");

            foreach (JsonElement fact in facts)
            {
                fact.GetProperty("overflow").GetDouble().Should().BeLessThanOrEqualTo(0.5, $"the fact \"{fact.GetProperty("text").GetString()}\" ends inside its line");

                if (fact.GetProperty("startsRow").GetBoolean())
                {
                    fact.GetProperty("dotLeftOfLine").GetDouble().Should().BeLessThanOrEqualTo(0.5, $"the dot before \"{fact.GetProperty("text").GetString()}\", which starts a row, is outside the line's box where it is clipped");
                }
            }

            m.GetProperty("documentOverflow").GetDouble().Should().BeLessThanOrEqualTo(0);
            studio.AssertClean("the SQLite overview at 375 px");
        });
    }

    /// <summary>
    /// UX3-CONNECTION (D55): Connection leads with the connection string's settings. At 1440x900 the settings, the page's one main content, start within 300 px of the top of the
    /// window, and the document does not scroll sideways at 390 px. The numbers are written to the test output.
    /// </summary>
    [BrowserFact]
    public async Task Connection_leads_with_its_settings_within_300_px_and_does_not_scroll_sideways_at_390()
    {
        await AdminAsync("connection-anatomy", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await OpenAsync(studio, "database/connection");
            await VisibleAsync(page.Locator("[data-ms-main] table"));

            System.Text.Json.JsonElement m = await page.EvaluateAsync<System.Text.Json.JsonElement>(
                "() => { const mains = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility()); return { top: mains.length === 0 ? -1 : mains[0].getBoundingClientRect().top, height: document.documentElement.scrollHeight, mains: mains.length }; }");
            double top = m.GetProperty("top").GetDouble();
            string measurements = Path.Combine(AppContext.BaseDirectory, "browser-measurements", "page-anatomy.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(measurements)!);
            File.AppendAllText(measurements, $"sqlite connection page (1440x900): main content top {top:0.#} px, document height {m.GetProperty("height").GetDouble():0.#} px, visible mains {m.GetProperty("mains").GetInt32()}" + Environment.NewLine);

            m.GetProperty("mains").GetInt32().Should().Be(1, "exactly one visible main content");
            top.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(300, "the settings start on the first screen");

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, new PageWaitForFunctionOptions { Timeout = Timeout });
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth")).Should().BeTrue("the document does not scroll sideways at 390 px");

            System.Text.Json.JsonElement facts = await page.EvaluateAsync<System.Text.Json.JsonElement>(
                """
                () => {
                    const all = [...document.querySelectorAll('.ms-fact')];
                    return {
                        count: all.length,
                        clipped: all.filter(f => f.scrollWidth > f.clientWidth + 1).length,
                        past: all.filter(f => f.querySelector('.ms-fact-value').getBoundingClientRect().right > f.closest('.ms-fact-line').getBoundingClientRect().right + 1).length,
                    };
                }
                """);
            facts.GetProperty("count").GetInt32().Should().BeGreaterThan(0);
            facts.GetProperty("clipped").GetInt32().Should().Be(0, "no fact of the identity line is clipped at 390 px");
            facts.GetProperty("past").GetInt32().Should().Be(0, "no value ends past its line at 390 px");

            studio.AssertClean("the Connection page as a report");
        });
    }

    /// <summary>
    /// UX3-PG-MONITORS-B: the Storage page is a monitor. At 1440x900 its one main content, the Tables section with its Measure button, starts within 300 px of the top; the files and
    /// the pages are two lines of facts, the explanations are the About (closed until asked for), and the document does not scroll sideways at 390 px or at 375 px. The numbers are
    /// written to the test output rather than asserted tightly: the fonts differ between machines.
    /// </summary>
    [BrowserFact]
    public async Task Storage_leads_with_its_tables_within_300_px_and_does_not_scroll_sideways_at_390()
    {
        await AdminAsync("storage-anatomy", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(1440, 900);
            await OpenAsync(studio, "storage");
            await VisibleAsync(studio.Page.Locator("[data-ms-main]"));

            double top = await studio.Page.EvaluateAsync<double>("() => document.querySelector('[data-ms-main]').getBoundingClientRect().top");
            double height = await studio.Page.EvaluateAsync<double>("() => document.documentElement.scrollHeight");
            string folder = Path.Combine(AppContext.BaseDirectory, "browser-measurements");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "sqlite-storage.txt"), $"SQLite storage: main content top {top:0.#} px, document height {height:0.#} px{Environment.NewLine}");
            top.Should().BeLessThanOrEqualTo(300, "the tables start within 300 px of the top");
            (await studio.Page.Locator("[data-ms-main]").CountAsync()).Should().Be(1, "one main content");
            (await studio.Page.Locator(".ms-fact-line").CountAsync()).Should().Be(2, "the files and the pages are two lines of facts");

            ILocator about = studio.Page.Locator(".ms-about");
            (await about.IsHiddenAsync()).Should().BeTrue("the explanations are closed until asked for");
            await studio.Page.Locator(".ms-about-toggle").ClickAsync();
            await ShowsAsync(about, "Free pages are reused by later writes");

            foreach (int width in NarrowWidths)
            {
                await studio.Page.SetViewportSizeAsync(width, 800);
                await studio.Page.WaitForFunctionAsync("(w) => document.documentElement.clientWidth <= w", width, new PageWaitForFunctionOptions { Timeout = Timeout });
                (await studio.Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1")).Should().BeTrue($"the page does not scroll sideways at {width} px");
                double overflow = await studio.Page.EvaluateAsync<double>(
                    "() => Math.max(0, ...[...document.querySelectorAll('.ms-fact')].map(f => f.getBoundingClientRect().right - document.documentElement.clientWidth))");
                overflow.Should().BeLessThanOrEqualTo(0.5, $"no fact passes the window's right edge at {width} px");
            }

            studio.AssertClean("reading Storage as a monitor");
        });
    }
}
