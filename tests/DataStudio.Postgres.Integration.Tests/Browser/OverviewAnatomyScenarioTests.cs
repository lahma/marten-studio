using System.Text.Json;

using Microsoft.Playwright;

namespace DataStudio.Postgres.Integration.Tests.Browser;

/// <summary>UX3-OVERVIEWS (D55) in a real browser against the Postgres sample: the overview is a monitor, its main content within 300 px of the top, and its facts stay on their line.</summary>
[Collection(BrowserSuite.Name)]
public class OverviewAnatomyScenarioTests(BrowserSuiteFixture fixture)
{
    private Task RunAsync(string name, Func<StudioPage, Task> body) =>
        BrowserScenario.RunAsync(fixture.Browser, name, fixture.Host, "admin", body);

    // -----------------------------------------------------------------------------------------------------------------------
    // UX3-OVERVIEWS (D55): the Postgres overview as a monitor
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
    public async Task The_Postgres_overview_leads_with_its_main_content_within_300_px_at_1440_and_does_not_scroll_sideways()
    {
        await RunAsync("overview-anatomy", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Host.StudioUrl("postgres"));
            await page.Locator("[data-ms-main]").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => document.querySelectorAll('.ms-pg-overview-table tbody tr').length > 0 && document.querySelectorAll('.ms-fact-value').length >= 5", null, new PageWaitForFunctionOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            double top = m.GetProperty("mainTop").GetDouble();
            TestContext.Current.TestOutputHelper?.WriteLine($"Postgres overview at 1440x900: main content top {top:0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px, visible mains {m.GetProperty("mains").GetInt32()}");

            top.Should().BeInRange(0, 300, "the main content starts within 300 px of the top");
            m.GetProperty("mains").GetInt32().Should().Be(1, "one main content");

            // The row of what needs attention is one row: every tile has the same top (nothing else measures it).
            double[] tileTops = [.. m.GetProperty("tileTops").EnumerateArray().Select(static x => x.GetDouble())];
            TestContext.Current.TestOutputHelper?.WriteLine($"Postgres overview tile tops: {string.Join(", ", tileTops.Select(static x => x.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)))}");
            tileTops.Should().OnlyContain(x => Math.Abs(x - tileTops[0]) < 0.5, "every tile of the row of what needs attention has the same top");
            (await page.Locator(".ms-stat-card, .ms-stat-link").CountAsync()).Should().Be(0);
            (await page.Locator(".ms-stat-tile").CountAsync()).Should().Be(2, "the row of what needs attention holds the connections and the health");

            await page.SetViewportSizeAsync(390, 900);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, new PageWaitForFunctionOptions { Timeout = 30_000 });
            JsonElement narrow = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            TestContext.Current.TestOutputHelper?.WriteLine($"Postgres overview at 390x900: document sideways scroll {narrow.GetProperty("documentOverflow").GetDouble():0.#} px");
            narrow.GetProperty("documentOverflow").GetDouble().Should().BeLessThanOrEqualTo(0, "the document does not scroll sideways at 390 px");

            studio.AssertClean("the Postgres overview");
        });
    }

    [BrowserFact]
    public async Task The_Postgres_overviews_longest_fact_stays_on_its_line_at_375_px_and_a_wrapped_row_starts_with_no_dot()
    {
        await RunAsync("overview-facts-narrow", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(375, 800);
            await studio.GoAsync(fixture.Host.StudioUrl("postgres"));
            await page.Locator("[data-ms-main]").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => document.querySelectorAll('.ms-pg-overview-table tbody tr').length > 0 && document.querySelectorAll('.ms-fact-value').length >= 5", null, new PageWaitForFunctionOptions { Timeout = 30_000 });

            JsonElement m = await page.EvaluateAsync<JsonElement>(MeasureOverview);
            JsonElement[] facts = [.. m.GetProperty("facts").EnumerateArray()];
            facts.Should().NotBeEmpty();

            JsonElement longest = facts.OrderByDescending(static x => x.GetProperty("text").GetString()!.Length).First();
            TestContext.Current.TestOutputHelper?.WriteLine($"Postgres overview at 375 px: {facts.Length} facts, the longest \"{longest.GetProperty("text").GetString()}\" overflows its line by {longest.GetProperty("overflow").GetDouble():0.#} px");

            foreach (JsonElement fact in facts)
            {
                fact.GetProperty("overflow").GetDouble().Should().BeLessThanOrEqualTo(0.5, $"the fact \"{fact.GetProperty("text").GetString()}\" ends inside its line");

                if (fact.GetProperty("startsRow").GetBoolean())
                {
                    fact.GetProperty("dotLeftOfLine").GetDouble().Should().BeLessThanOrEqualTo(0.5, $"the dot before \"{fact.GetProperty("text").GetString()}\", which starts a row, is outside the line's box where it is clipped");
                }
            }

            m.GetProperty("documentOverflow").GetDouble().Should().BeLessThanOrEqualTo(0);
            studio.AssertClean("the Postgres overview at 375 px");
        });
    }
}
