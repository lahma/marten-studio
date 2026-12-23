using System.Text.Json;

using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The front page, the Fisher rail and the store kit's overview pages (Overview, Stores, Tenants, Configuration) in Chromium, as <c>admin</c> over the sample's own throwaway folder. Every
/// scenario ends with the page clean (no console message, no failed request) and saying no Postgres, Marten, <c>jsonb</c>, <c>GIN</c> or <c>uuid</c>.
/// </summary>
[Collection(FisherBrowserSuite.Name)]
public sealed class FisherOverviewBrowserTests(BrowserSuiteFixture fixture) : FisherBrowserTests(fixture)
{
    private static readonly string[] Rail =
    [
        "Overview", "Stores", "Tenants", "Documents", "Query", "Tables", "Connection", "Relationships", "Storage", "Schema", "Streams", "Feed", "Event types", "Event flow",
        "Dead letters", "Health", "Projections", "Configuration", "Activity",
    ];

    [BrowserFact]
    public async Task The_front_page_sends_a_visitor_to_the_Fisher_home_and_the_rail_lists_every_page()
    {
        await AdminAsync("fisher-front-page", async studio =>
        {
            await studio.GoAsync(studio.Host.Url(SampleSite.StudioPath));
            await studio.Page.WaitForURLAsync(x => x.Contains("/studio/fisher", StringComparison.Ordinal), new PageWaitForURLOptions { Timeout = Timeout });
            await ShowsAsync(Content(studio), "Overview");

            (await RailAsync(studio)).Should().Contain(Rail, "the Fisher rail is the store kit's pages, the SQLite module's database pages and the shell's Activity");
        });
    }

    [BrowserFact]
    public async Task Overview_names_the_store_once_and_draws_no_server_or_port()
    {
        await AdminAsync("fisher-overview", async studio =>
        {
            await OpenAsync(studio, string.Empty);

            ILocator store = studio.Page.Locator("section.ms-overview-store[data-store='default']");
            await VisibleAsync(store);
            await ShowsAsync(store.Locator("h2.ms-section-title"), "Default");
            (await store.Locator("h2.ms-section-title").InnerTextAsync()).Trim().Should().NotContainEquivalentOf("default default", "the store's name is said once");

            await ShowsAsync(Content(studio), "streams");
            await ShowsAsync(Content(studio), "events");
            await ShowsAsync(Content(studio), "Projection health");
            await ShowsAsync(Content(studio), "Latest events");

            string text = await Content(studio).InnerTextAsync();
            text.Should().NotMatchRegex(@"(?i)\b(server|port)\b", "a SQLite file has no server and no port");
            text.Should().Contain("orders.db");
        });
    }

    [BrowserFact]
    public async Task Stores_lists_both_stores_and_the_tenant_files_of_the_second()
    {
        await AdminAsync("fisher-stores", async studio =>
        {
            await OpenAsync(studio, "stores");
            await ShowsAsync(Content(studio), "Tenants in one database, in shared tables");
            await ShowsAsync(Content(studio), "A database per tenant, configured");
            await ShowsAsync(Content(studio), "orders.db");
            await ShowsAsync(Content(studio), "north.db");
            await ShowsAsync(Content(studio), "south.db");
            await ShowsAsync(Content(studio), "west.db");
        });
    }

    [BrowserFact]
    public async Task Tenants_lists_the_tenants_of_the_primary_store_in_shared_tables()
    {
        await AdminAsync("fisher-tenants", async studio =>
        {
            await OpenAsync(studio, "tenants");
            ILocator rows = studio.Page.Locator("table.ms-table tbody tr.ms-table-row");
            await Assertions.Expect(rows.Filter(new LocatorFilterOptions { HasText = "acme" })).ToHaveCountAsync(1, new LocatorAssertionsToHaveCountOptions { Timeout = Timeout });
            await ShowsAsync(rows.Filter(new LocatorFilterOptions { HasText = "acme" }), "Shared tables");
            await ShowsAsync(rows.Filter(new LocatorFilterOptions { HasText = "globex" }), "Shared tables");
        });
    }

    [BrowserFact]
    public async Task Configuration_counts_the_five_projections_and_says_the_async_mode_is_Solo()
    {
        await AdminAsync("fisher-config", async studio =>
        {
            await OpenAsync(studio, "config");
            await ShowsAsync(Content(studio), "10 event types, 5 projections");

            await ShowsAsync(Content(studio), "Async mode");
            await ShowsAsync(Content(studio), "Solo");
            (await Content(studio).InnerTextAsync()).Should().NotContain("Disabled", "the daemon runs in Solo mode");

            await ShowsAsync(Content(studio), "StoreOptions.AutoCreateSchemaObjects");
        });
    }

    // -----------------------------------------------------------------------------------------------------------------------
    // UX3-OVERVIEWS (D55): the Fisher overview as a monitor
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
    public async Task The_Fisher_overview_leads_with_its_main_content_within_300_px_at_1440_and_does_not_scroll_sideways()
    {
        await AdminAsync("overview-anatomy", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await OpenAsync(studio, string.Empty);
            await page.Locator("[data-ms-main]").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => [...document.querySelectorAll('.ms-fact-label')].some(x => /^databases?$/.test(x.textContent.trim()))", null, new PageWaitForFunctionOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            double top = m.GetProperty("mainTop").GetDouble();
            TestContext.Current.TestOutputHelper?.WriteLine($"Fisher overview at 1440x900: main content top {top:0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px, visible mains {m.GetProperty("mains").GetInt32()}");

            top.Should().BeInRange(0, 300, "the main content starts within 300 px of the top");
            m.GetProperty("mains").GetInt32().Should().Be(1, "one main content");

            // The row of what needs attention is one row: every tile has the same top (nothing else measures it).
            double[] tileTops = [.. m.GetProperty("tileTops").EnumerateArray().Select(static x => x.GetDouble())];
            TestContext.Current.TestOutputHelper?.WriteLine($"Fisher overview tile tops: {string.Join(", ", tileTops.Select(static x => x.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)))}");
            tileTops.Should().OnlyContain(x => Math.Abs(x - tileTops[0]) < 0.5, "every tile of the row of what needs attention has the same top");
            (await page.Locator(".ms-stat-card, .ms-stat-link").CountAsync()).Should().Be(0);

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, new PageWaitForFunctionOptions { Timeout = 30_000 });
            JsonElement narrow = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            TestContext.Current.TestOutputHelper?.WriteLine($"Fisher overview at 390x900: document sideways scroll {narrow.GetProperty("documentOverflow").GetDouble():0.#} px");
            narrow.GetProperty("documentOverflow").GetDouble().Should().BeLessThanOrEqualTo(0, "the document does not scroll sideways at 390 px");

            studio.AssertClean("the Fisher overview");
        });
    }

    [BrowserFact]
    public async Task The_Fisher_overviews_longest_fact_stays_on_its_line_at_375_px_and_a_wrapped_row_starts_with_no_dot()
    {
        await AdminAsync("overview-facts-narrow", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(375, 800);
            await OpenAsync(studio, string.Empty);
            await page.Locator("[data-ms-main]").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => [...document.querySelectorAll('.ms-fact-label')].some(x => /^databases?$/.test(x.textContent.trim()))", null, new PageWaitForFunctionOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            JsonElement[] facts = [.. m.GetProperty("facts").EnumerateArray()];
            facts.Should().NotBeEmpty();

            JsonElement longest = facts.OrderByDescending(static x => x.GetProperty("text").GetString()!.Length).First();
            TestContext.Current.TestOutputHelper?.WriteLine($"Fisher overview at 375 px: {facts.Length} facts, the longest \"{longest.GetProperty("text").GetString()}\" overflows its line by {longest.GetProperty("overflow").GetDouble():0.#} px");

            foreach (JsonElement fact in facts)
            {
                fact.GetProperty("overflow").GetDouble().Should().BeLessThanOrEqualTo(0.5, $"the fact \"{fact.GetProperty("text").GetString()}\" ends inside its line");

                if (fact.GetProperty("startsRow").GetBoolean())
                {
                    fact.GetProperty("dotLeftOfLine").GetDouble().Should().BeLessThanOrEqualTo(0.5, $"the dot before \"{fact.GetProperty("text").GetString()}\", which starts a row, is outside the line's box where it is clipped");
                }
            }

            m.GetProperty("documentOverflow").GetDouble().Should().BeLessThanOrEqualTo(0);
            studio.AssertClean("the Fisher overview at 375 px");
        });
    }
}
