using System.Text.Json;

using Microsoft.Playwright;

namespace DataStudio.Postgres.Integration.Tests.Browser;

/// <summary>
/// UX3-CHROME 3 (D55), in a real browser against the Postgres sample host: the database kit's home (<c>StudioHome</c>, served at the Postgres module's segment) marks
/// the module's home body as its main content, so one main content is visible and it starts within 300 px of the top at 1440x900; the document does not scroll sideways
/// at 390 px. The header and the parts of the overview itself are converted with the overviews (the monitor shape), not here.
/// </summary>
[Collection(BrowserSuite.Name)]
public class PageAnatomyHomeScenarioTests(BrowserSuiteFixture fixture)
{
    private static readonly PageWaitForFunctionOptions Wait = new() { Timeout = 30_000 };

    [BrowserFact]
    public Task The_postgres_home_marks_its_main_content_and_starts_within_300_px_and_does_not_scroll_sideways_at_390_px() =>
        BrowserScenario.RunAsync(fixture.Browser, "page-anatomy-home", fixture.Host, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await studio.GoAsync(fixture.Host.StudioUrl("postgres"));
            await page.WaitForFunctionAsync("() => document.querySelector('[data-ms-main] .ms-overview, [data-ms-main] .ms-page') !== null", null, Wait);

            JsonElement m = await page.EvaluateAsync<JsonElement>(
                """
                () => {
                    const mains = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility());
                    return {
                        mains: mains.length,
                        top: mains[0].getBoundingClientRect().top,
                        documentHeight: document.documentElement.scrollHeight,
                        title: document.querySelector('.ms-page-header h1')?.textContent.trim() ?? '',
                    };
                }
                """);

            PageAnatomyHomeRecord.Write($"postgres home: main content top {m.GetProperty("top").GetDouble():0.#} px at 1440x900, document {m.GetProperty("documentHeight").GetDouble():0.#} px tall, {m.GetProperty("mains").GetInt32()} visible main content(s), title '{m.GetProperty("title").GetString()}'");
            m.GetProperty("mains").GetInt32().Should().Be(1, "a page has exactly one main content");
            m.GetProperty("top").GetDouble().Should().BeGreaterThanOrEqualTo(0).And.BeLessThanOrEqualTo(300, "the module's home starts on the first screen");

            await page.SetViewportSizeAsync(390, 800);
            await page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, Wait);
            await studio.AssertNoSidewaysScrollAsync("the Postgres home at 390 px");

            studio.AssertClean("the Postgres home");
        });
}

/// <summary>Where this class writes the numbers it measured: beside the build, so a run on CI can be read from its output.</summary>
internal static class PageAnatomyHomeRecord
{
    private static readonly string Path = System.IO.Path.Combine(AppContext.BaseDirectory, "browser-measurements", "page-anatomy-home.txt");

    public static void Write(string line)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        File.AppendAllText(Path, line + Environment.NewLine);
    }
}
