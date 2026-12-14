using System.Text.Json;

using Microsoft.Playwright;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// The density preference (#206), in a real browser against the sample host: chosen in the gear menu, in both themes, at a desktop and at a phone width.
/// A stylesheet test shows the block is in the file; only a browser shows that the tokens reach the rows and the controls, that the floors hold
/// (a row that holds a 24 px copy button, no control under 24 px, no sideways scroll) and that the server's own HTML already carries the choice.
/// Each scenario records its numbers in <c>browser-measurements/density.txt</c>.
/// </summary>
[Collection(BrowserSuite.Name)]
public class DensityScenarioTests(BrowserSuiteFixture fixture)
{
    private static readonly string MeasurementsPath = Path.Combine(AppContext.BaseDirectory, "browser-measurements", "density.txt");

    private static readonly string[] Themes = ["light", "dark"];

    /// <summary>The streams list: a data table whose rows hold a stream id and its copy button.</summary>
    private const string Streams = "marten/events/streams";

    /// <summary>
    /// The stores page: a plain <c>.ms-table</c> whose cells hold nothing taller than 24 px, so its row is the row token and nothing else holds it open.
    /// (The streams list's own rows are 30 px in compact: its event chip is 25 px of padding the packet leaves for #207's sweep.)
    /// </summary>
    private const string Stores = "marten/stores";

    /// <summary>The page's main content starts within this many pixels of the top at 1440 x 900 (D55: a list).</summary>
    private const double AnatomyThreshold = 300;

    private static void Record(string line)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MeasurementsPath)!);
        File.AppendAllText(MeasurementsPath, line + Environment.NewLine);
    }

    private const string Measure =
        """
        () => {
            const rows = [...document.querySelectorAll('[data-ms-main] tbody tr')].filter(r => r.checkVisibility());
            const copy = rows.map(r => r.querySelector('.ms-copy-button')).find(b => b !== null && b !== undefined);
            const copyBox = copy ? copy.getBoundingClientRect() : null;
            const buttons = [...document.querySelectorAll('.ms-content .ms-button, .ms-content .ms-btn, .ms-header .ms-button')].filter(b => b.checkVisibility() && !b.classList.contains('ms-copy-button'));
            const height = list => list.map(b => Math.round(b.getBoundingClientRect().height * 10) / 10);
            const main = document.querySelector('[data-ms-main]').getBoundingClientRect();
            return {
                density: document.querySelector('.ms-studio').getAttribute('data-density'),
                rowHeight: rows.length === 0 ? 0 : rows[0].getBoundingClientRect().height,
                rowCount: rows.length,
                copyWidth: copyBox ? copyBox.width : 0,
                copyHeight: copyBox ? copyBox.height : 0,
                buttons: height(buttons),
                plainButtons: height(buttons.filter(b => !b.classList.contains('ms-btn-sm') && !b.classList.contains('ms-btn-icon'))),
                pagination: height([...document.querySelectorAll('.ms-pagination .ms-button, .ms-pagination .ms-btn')].filter(b => b.checkVisibility())),
                gear: document.querySelector('.ms-preferences-button').getBoundingClientRect().height,
                mainTop: main.top,
            };
        }
        """;

    /// <summary>
    /// A row of a plain <c>.ms-table</c> whose one cell holds the 24 px copy button every identifier table has: the row is still the row token. A table
    /// of its own, put in the content column and taken out again, so what the page's cells hold (or wrap, at 390 px) is not what is measured.
    /// </summary>
    private const string RowHoldingACopyButton =
        """
        () => {
            const table = document.createElement('table');
            table.className = 'ms-table';
            const row = table.createTBody().insertRow();
            const button = document.createElement('button');
            button.className = 'ms-copy-button';
            button.type = 'button';
            row.insertCell().appendChild(button);
            document.querySelector('.ms-content').appendChild(table);
            const result = { row: row.getBoundingClientRect().height, button: button.getBoundingClientRect().height };
            table.remove();
            return result;
        }
        """;

    /// <summary>The one wait a measurement needs after a choice: the buttons' <c>transition: all</c> has finished, so nobody measures a button on its way.</summary>
    private static Task<IJSHandle> SettledAsync(IPage page) =>
        page.WaitForFunctionAsync("() => document.getAnimations().length === 0", null, new PageWaitForFunctionOptions { Timeout = 15_000 });

    private static async Task<JsonElement> MeasureAsync(IPage page)
    {
        await SettledAsync(page);
        return await page.EvaluateAsync<JsonElement>(Measure);
    }

    private static double[] Numbers(JsonElement element, string name) => [.. element.GetProperty(name).EnumerateArray().Select(static x => x.GetDouble())];

    private static async Task OpenAsync(StudioPage studio, string address)
    {
        await studio.GoAsync(studio.Host.StudioUrl(address));
        await studio.Page.WaitForFunctionAsync("() => [...document.querySelectorAll('[data-ms-main] tbody tr')].some(r => r.checkVisibility())", null, new PageWaitForFunctionOptions { Timeout = 30_000 });
    }

    [BrowserFact]
    public async Task Compact_is_chosen_in_the_gear_menu_and_every_floor_holds_in_both_themes_at_both_widths()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "density-floors", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;

            foreach ((int width, int height) in new[] { (1440, 900), (390, 800) })
            {
                await page.SetViewportSizeAsync(width, height);

                foreach (string theme in Themes)
                {
                    await OpenAsync(studio, Stores);
                    await studio.SetThemeAsync(theme);
                    await studio.SetDensityAsync("comfortable");

                    JsonElement comfortable = await MeasureAsync(page);
                    comfortable.GetProperty("density").GetString().Should().Be("comfortable");
                    double comfortableRow = comfortable.GetProperty("rowHeight").GetDouble();
                    double[] comfortablePlain = Numbers(comfortable, "plainButtons");
                    Record($"{width}x{height} {theme} comfortable {Stores}: row {comfortableRow:0.#} px, plain .ms-button [{string.Join(", ", comfortablePlain)}], gear {comfortable.GetProperty("gear").GetDouble():0.#}, main top {comfortable.GetProperty("mainTop").GetDouble():0.#}");
                    comfortableRow.Should().BeApproximately(32, 1, $"{width} {theme}: a comfortable row is 32 px, as it always was");
                    comfortable.GetProperty("gear").GetDouble().Should().BeApproximately(32, 0.6, "the gear button is the comfortable control height");

                    await studio.SetDensityAsync("compact");

                    JsonElement compact = await MeasureAsync(page);
                    compact.GetProperty("density").GetString().Should().Be("compact");
                    double compactRow = compact.GetProperty("rowHeight").GetDouble();
                    double[] buttons = Numbers(compact, "buttons");
                    double[] plain = Numbers(compact, "plainButtons");
                    double gear = compact.GetProperty("gear").GetDouble();
                    double mainTop = compact.GetProperty("mainTop").GetDouble();
                    Record($"{width}x{height} {theme} compact {Stores}: row {compactRow:0.#} px, buttons [{string.Join(", ", buttons)}], plain .ms-button [{string.Join(", ", plain)}], gear {gear:0.#}, main top {mainTop:0.#}");

                    compactRow.Should().BeApproximately(28, 0.6, $"{width} {theme}: a compact table row is 28 px");
                    compactRow.Should().BeLessThan(comfortableRow, "and it is lower than the comfortable one on the same page");
                    gear.Should().BeApproximately(28, 0.6, "an icon button is the control height");
                    buttons.Concat([gear]).Should().OnlyContain(static x => x >= 24, $"{width} {theme}: no button is lower than 24 px");

                    JsonElement holding = await page.EvaluateAsync<JsonElement>(RowHoldingACopyButton);
                    Record($"{width}x{height} {theme} compact: a row holding a copy button is {holding.GetProperty("row").GetDouble():0.#} px, the button {holding.GetProperty("button").GetDouble():0.#} px");
                    holding.GetProperty("button").GetDouble().Should().BeGreaterThanOrEqualTo(24, "the copy button keeps its 24 px");
                    holding.GetProperty("row").GetDouble().Should().BeApproximately(28, 0.6, $"{width} {theme}: a compact row still holds a 24 px copy button");

                    await studio.AssertNoSidewaysScrollAsync($"{Stores} at {width} px, compact, {theme}");
                    if (width == 1440)
                    {
                        mainTop.Should().BeLessThanOrEqualTo(AnatomyThreshold, "the page's main content still starts within the anatomy threshold");
                    }

                    // The list with copy buttons in its rows, in the same theme and density.
                    await OpenAsync(studio, Streams);
                    JsonElement streams = await MeasureAsync(page);
                    streams.GetProperty("density").GetString().Should().Be("compact", "the choice outlives a navigation");
                    Record($"{width}x{height} {theme} compact {Streams}: row {streams.GetProperty("rowHeight").GetDouble():0.#} px, copy {streams.GetProperty("copyWidth").GetDouble():0.#}x{streams.GetProperty("copyHeight").GetDouble():0.#}, pagination [{string.Join(", ", Numbers(streams, "pagination"))}], main top {streams.GetProperty("mainTop").GetDouble():0.#}");
                    streams.GetProperty("copyWidth").GetDouble().Should().BeGreaterThanOrEqualTo(24, $"{width} {theme}: the copy button in a row keeps its 24 px");
                    streams.GetProperty("copyHeight").GetDouble().Should().BeGreaterThanOrEqualTo(24);
                    streams.GetProperty("rowHeight").GetDouble().Should().BeLessThan(32, "a compact row of the streams list is lower than a comfortable one");
                    await studio.AssertNoSidewaysScrollAsync($"{Streams} at {width} px, compact, {theme}");
                    if (width == 1440)
                    {
                        streams.GetProperty("mainTop").GetDouble().Should().BeLessThanOrEqualTo(AnatomyThreshold);
                    }

                    studio.AssertClean($"compact in the {theme} theme at {width} px");
                    await studio.SetDensityAsync("comfortable");
                }
            }
        });
    }

    [BrowserFact]
    public async Task An_ms_button_is_the_control_height_in_both_densities()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "density-ms-button", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await OpenAsync(studio, Stores);

            foreach ((string density, double expected) in new[] { ("comfortable", 32d), ("compact", 28d) })
            {
                await studio.SetDensityAsync(density);

                await SettledAsync(page);

                // The size a button takes from the token alone: an empty one, so no padding or line of text holds it open. (A real .ms-button is taller: its
                // own padding and line, 32 px in compact and 36 px in comfortable, are what hold it, and the packet leaves them to #207.)
                double height = await page.EvaluateAsync<double>(
                    "() => { const b = document.createElement('button'); b.className = 'ms-button'; b.style.padding = '0'; b.style.lineHeight = '0'; b.style.border = '0'; document.querySelector('.ms-content').appendChild(b); const h = b.getBoundingClientRect().height; b.remove(); return h; }");
                Record($"{density}: a .ms-button held open by its min-height only is {height:0.#} px");
                height.Should().BeApproximately(expected, 0.6, $"the {density} control height");
            }
        });
    }

    [BrowserFact]
    public async Task After_a_reload_the_servers_html_already_carries_compact_and_the_row_still_measures_28()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "density-reload", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await OpenAsync(studio, Stores);
            await studio.SetDensityAsync("compact");
            await page.WaitForFunctionAsync("() => document.cookie.includes('ms_density=compact')", null, new PageWaitForFunctionOptions { Timeout = 15_000 });

            // The response body, not the DOM after the script has run: the context's cookie jar goes with the request, so this is what the server
            // prerenders for a visitor who chose compact.
            IAPIResponse response = await page.Context.APIRequest.GetAsync(fixture.Root.StudioUrl(Stores));
            string body = await response.TextAsync();
            Record("the reloaded page's server HTML carries data-density=\"compact\": " + body.Contains("data-density=\"compact\"", StringComparison.Ordinal));
            body.Should().Contain("data-density=\"compact\"", "the cookie seeds the prerendered page, so there is no flash of the roomier density");
            body.Should().NotContain("data-density=\"comfortable\"");

            await page.ReloadAsync(new PageReloadOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await studio.WaitForInteractiveAsync();
            await page.WaitForFunctionAsync("() => [...document.querySelectorAll('[data-ms-main] tbody tr')].some(r => r.checkVisibility())", null, new PageWaitForFunctionOptions { Timeout = 30_000 });

            JsonElement after = await MeasureAsync(page);
            after.GetProperty("density").GetString().Should().Be("compact");
            after.GetProperty("rowHeight").GetDouble().Should().BeApproximately(28, 0.6);
            (await page.EvaluateAsync<string?>("() => window.localStorage.getItem('ms_density')")).Should().Be("compact", "the choice is also stored in the browser, as the theme is");

            await studio.SetDensityAsync("comfortable");
            (await page.EvaluateAsync<string?>("() => window.localStorage.getItem('ms_density')")).Should().Be("comfortable");
            studio.AssertClean("a reload at compact");
        });
    }
}
