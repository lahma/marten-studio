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

    private static readonly string[] Densities = ["comfortable", "compact"];

    /// <summary>The streams list: a data table whose rows hold a stream id and its copy button.</summary>
    private const string Streams = "marten/events/streams";

    /// <summary>
    /// The stores page: a plain <c>.ms-table</c> whose cells hold nothing taller than 24 px, so its row is the row token and nothing else holds it open.
    /// (The streams list's own rows are 29 px in compact: the 24 px copy button and the cell's padding and rule. They were 30 until task mczr gave the event chip the chip height, 20 px.)
    /// </summary>
    private const string Stores = "marten/stores";

    /// <summary>The Activity page: a page of no module, so its header has no scope selector and stays one row on a phone.</summary>
    private const string Activity = "activity";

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
            const buttons = [...document.querySelectorAll('.ms-content .ms-btn, .ms-header .ms-btn')].filter(b => b.checkVisibility() && !b.classList.contains('ms-copy-button'));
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
                pagination: height([...document.querySelectorAll('.ms-pagination .ms-btn')].filter(b => b.checkVisibility())),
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

    /// <summary>
    /// A pagination bar with one button, put in the content column and taken out again: the sampled pages show no pagination at the sample data's size, and
    /// what is measured is the rule's, not the page's.
    /// </summary>
    private const string PaginationButton =
        """
        () => {
            const bar = document.createElement('div');
            bar.className = 'ms-pagination';
            const button = document.createElement('button');
            button.className = 'ms-btn';
            button.type = 'button';
            button.textContent = '1';
            bar.appendChild(button);
            document.querySelector('.ms-content').appendChild(bar);
            const height = button.getBoundingClientRect().height;
            bar.remove();
            return height;
        }
        """;

    /// <summary>A small button (<c>ms-btn-sm</c>), put in the content column and taken out again, for the same reason as the pagination bar.</summary>
    private const string SmallButton =
        """
        () => {
            const button = document.createElement('button');
            button.className = 'ms-btn ms-btn-sm';
            button.type = 'button';
            button.textContent = 'Small';
            document.querySelector('.ms-content').appendChild(button);
            const height = button.getBoundingClientRect().height;
            button.remove();
            return height;
        }
        """;

    /// <summary>The header bar, the rail's brand block and what lies outside the header's box: the numbers the line-up scenario judges.</summary>
    private const string HeaderEdges =
        """
        () => {
            // The measurement owns the scroll state it reads in. The rail scrolls its active item into view (Activity's sits low), which carries the brand block up
            // and out; and the document itself can be scrolled a few pixels by the page's own load (FocusOnNavigate focuses the title, and a page long enough to scroll,
            // as Activity is after earlier scenarios filled its log, moves by the height something above it grew by): the header scrolls with the document and the rail's
            // brand block, which is sticky, does not. Both are put at rest in this same script, so the rectangles below are read at scroll 0 whatever came before.
            for (const rail of document.querySelectorAll('.ms-sidebar, .ms-sidebar-inner')) { rail.scrollTop = 0; }
            window.scrollTo(0, 0);
            const header = document.querySelector('.ms-header');
            const box = header.getBoundingClientRect();
            const brand = document.querySelector('.ms-sidebar-brand');
            const brandBox = brand.getBoundingClientRect();
            const brandOnScreen = brand.checkVisibility() && brandBox.width > 0 && brandBox.right > 0 && brandBox.left < window.innerWidth;
            const outside = [...header.querySelectorAll('*')]
                .filter(e => !e.closest('[popover]') && e.checkVisibility() && !(e instanceof SVGElement))
                .map(e => ({ e, r: e.getBoundingClientRect() }))
                .filter(x => x.r.width > 1 && x.r.height > 1)
                .filter(x => x.r.top < box.top - 0.5 || x.r.bottom > box.bottom + 0.5 || x.r.left < box.left - 0.5 || x.r.right > box.right + 0.5)
                .map(x => x.e.tagName.toLowerCase() + '.' + x.e.className + ' ' + Math.round(x.r.height * 10) / 10 + ' px high, ' + Math.round(x.r.top * 10) / 10 + '..' + Math.round(x.r.bottom * 10) / 10 + ' in ' + Math.round(box.top * 10) / 10 + '..' + Math.round(box.bottom * 10) / 10);
            const r = e => { if (!e) { return null; } const x = e.getBoundingClientRect(); return [x.left, x.top, x.right, x.bottom].map(v => Math.round(v * 10) / 10).join(','); };
            const studio = document.querySelector('.ms-studio');
            const sidebar = document.querySelector('.ms-sidebar');
            const state = 'header ' + r(header) + '; brand ' + r(brand) + '; sidebar ' + r(sidebar) + ' class=' + (sidebar && sidebar.className) + ' scrollTop=' + (sidebar && sidebar.scrollTop)
                + '; rail folds ' + [...document.querySelectorAll('.ms-rail-fold')].map(f => f.open ? 'open' : 'shut').join('/')
                + '; scrollY=' + window.scrollY + ' main.scrollTop=' + (document.querySelector('.ms-main') ? document.querySelector('.ms-main').scrollTop : 'n/a')
                + '; data-density=' + studio.getAttribute('data-density') + ' data-theme=' + studio.getAttribute('data-theme')
                + '; fonts=' + document.fonts.status + '; animations=' + document.getAnimations().length
                + '; cookies=' + document.cookie.split('; ').map(c => c.split('=')[0]).join(',')
                + '; localStorage=' + Object.keys(window.localStorage).join(',')
                + '; htmlAttrs=' + [...document.documentElement.attributes].map(a => a.name + '=' + a.value).join(' ')
                + '; innerWidth=' + window.innerWidth + ' find=' + r(document.querySelector('.ms-header-find'));
            return {
                state,
                scrollY: window.scrollY,
                fontsLoaded: document.fonts.status === 'loaded',
                density: studio.getAttribute('data-density'),
                theme: studio.getAttribute('data-theme'),
                railWidth: sidebar ? sidebar.getBoundingClientRect().width : 0,
                headerTop: box.top,
                headerBottom: box.bottom,
                headerHeight: box.height,
                brandOnScreen,
                brandBottom: brandBox.bottom,
                brandHeight: brandBox.height,
                outside,
                scrollsSideways: document.documentElement.scrollWidth > document.documentElement.clientWidth,
            };
        }
        """;

    /// <summary>
    /// The two edges in a document scrolled 11 px, in a state a visitor reaches (a long page that scrolled itself on load): a spacer makes the page long enough
    /// to scroll, and the header, which is not sticky, goes up with the document while the rail's brand block, which is, stays. What density has to guarantee
    /// there is only that the distance between the two edges is what it is in the other density.
    /// </summary>
    private const string ScrolledEdges =
        """
        () => {
            const spacer = document.createElement('div');
            spacer.style.height = '3000px';
            document.querySelector('.ms-content').appendChild(spacer);
            for (const rail of document.querySelectorAll('.ms-sidebar, .ms-sidebar-inner')) { rail.scrollTop = 0; }
            window.scrollTo(0, 11);
            const result = {
                scrollY: window.scrollY,
                header: document.querySelector('.ms-header').getBoundingClientRect().bottom,
                brand: document.querySelector('.ms-sidebar-brand').getBoundingClientRect().bottom,
            };
            spacer.remove();
            window.scrollTo(0, 0);
            return result;
        }
        """;

    /// <summary>The one wait a measurement needs after a choice: the buttons' <c>transition: all</c> has finished, so nobody measures a button on its way.</summary>
    private static Task<IJSHandle> SettledAsync(IPage page) =>
        page.WaitForFunctionAsync("() => document.getAnimations().length === 0", null, new PageWaitForFunctionOptions { Timeout = 15_000 });

    private static async Task<JsonElement> MeasureAsync(IPage page)
    {
        await SettledAsync(page);
        await page.EvaluateAsync("() => window.scrollTo(0, 0)");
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
                    double comfortableSmall = await page.EvaluateAsync<double>(SmallButton);
                    double comfortablePagination = await page.EvaluateAsync<double>(PaginationButton);
                    Record($"{width}x{height} {theme} comfortable {Stores}: row {comfortableRow:0.#} px, plain .ms-btn [{string.Join(", ", comfortablePlain)}], gear {comfortable.GetProperty("gear").GetDouble():0.#}, main top {comfortable.GetProperty("mainTop").GetDouble():0.#}");
                    comfortableRow.Should().BeApproximately(32, 1, $"{width} {theme}: a comfortable row is 32 px, as it always was");
                    comfortable.GetProperty("gear").GetDouble().Should().BeApproximately(32, 0.6, "the gear button is the comfortable control height");

                    await studio.SetDensityAsync("compact");

                    JsonElement compact = await MeasureAsync(page);
                    compact.GetProperty("density").GetString().Should().Be("compact");
                    double compactRow = compact.GetProperty("rowHeight").GetDouble();
                    double[] buttons = Numbers(compact, "buttons");
                    double[] plain = Numbers(compact, "plainButtons");
                    double small = await page.EvaluateAsync<double>(SmallButton);
                    double pagination = await page.EvaluateAsync<double>(PaginationButton);
                    double gear = compact.GetProperty("gear").GetDouble();
                    double mainTop = compact.GetProperty("mainTop").GetDouble();
                    Record($"{width}x{height} {theme} compact {Stores}: row {compactRow:0.#} px, buttons [{string.Join(", ", buttons)}], plain .ms-btn [{string.Join(", ", plain)}], .ms-btn-sm {small:0.#} (comfortable {comfortableSmall:0.#}), pagination {pagination:0.#} (comfortable {comfortablePagination:0.#}), gear {gear:0.#}, main top {mainTop:0.#}");

                    compactRow.Should().BeApproximately(28, 0.6, $"{width} {theme}: a compact table row is 28 px");
                    compactRow.Should().BeLessThan(comfortableRow, "and it is lower than the comfortable one on the same page");
                    gear.Should().BeApproximately(28, 0.6, "an icon button is the control height");
                    buttons.Concat([gear, pagination]).Should().OnlyContain(static x => x >= 24, $"{width} {theme}: no button is lower than 24 px");

                    // The token sizes the icon button and the pagination button, and is the floor of every other: a small button's own padding and type
                    // are lower than it, so it is the token's height; a plain button's height is its padding's, so it is lower in compact and no lower than 24 px.
                    pagination.Should().BeApproximately(28, 0.6, "a pagination button is the control height");
                    comfortablePagination.Should().BeApproximately(32, 0.6);
                    small.Should().BeApproximately(28, 0.6, "a small button is the token's height");
                    comfortableSmall.Should().BeApproximately(32, 0.6);
                    plain.Should().NotBeEmpty().And.OnlyContain(static x => x >= 24, "a plain button is never lower than 24 px");
                    plain.Max().Should().BeLessThan(comfortablePlain.Min(), "a plain button is lower in compact than in comfortable, whose height is unchanged");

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
                    // 29, not 28: the row is the 24 px copy button plus the cell's padding and its 1 px rule. The event chip (20 px now, 25 px before task mczr) no longer holds the row open, and
                    // the copy button, which is a control and not a chip, does. That is accepted (task mczr, S3 follow-up).
                    streams.GetProperty("rowHeight").GetDouble().Should().BeApproximately(29, 0.6, $"{width} {theme}: a compact row of the streams list is its 24 px copy button and the cell's padding and rule (it was 30 while the event chip, 25 px, held it open; the chip is the chip height, 20 px, now)");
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
    public async Task The_header_and_the_rails_brand_block_line_up_and_nothing_overflows_the_header_in_both_densities_themes_and_widths()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "density-header", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;

            foreach ((int width, int height) in new[] { (1440, 900), (390, 800) })
            {
                await page.SetViewportSizeAsync(width, height);

                foreach (string address in new[] { Stores, Activity })
                {
                    if (address == Activity)
                    {
                        // Not GoAsync: it waits for a store in the address, and the shell's own Activity page has no scope to carry.
                        await page.GotoAsync(fixture.Root.StudioUrl(address), new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
                        await studio.WaitForCircuitAsync();
                        await studio.WaitForInteractiveAsync();
                        await studio.FontsReadyAsync();
                    }
                    else
                    {
                        await OpenAsync(studio, address);
                    }

                foreach (string theme in Themes)
                {
                    await studio.SetThemeAsync(theme);

                    double? scrolledGap = null;

                    foreach ((string density, double expectedHeader) in new[] { ("comfortable", 56d), ("compact", 48d) })
                    {
                        await studio.SetDensityAsync(density);
                        await studio.WaitForInteractiveAsync();
                        await studio.FontsReadyAsync();
                        await SettledAsync(page);
                        JsonElement m = await page.EvaluateAsync<JsonElement>(HeaderEdges);

                        // The preconditions, asserted before anything is judged: the choices this scenario made are the ones on the page, the faces are loaded,
                        // the document is at rest at the top, and at a desktop width the rail is the expanded one.
                        string where0 = $"{width}x{height} {address} {theme} {density}";
                        m.GetProperty("density").GetString().Should().Be(density, where0);
                        m.GetProperty("theme").GetString().Should().Be(theme, where0);
                        m.GetProperty("fontsLoaded").GetBoolean().Should().BeTrue(where0 + ": the faces are loaded");
                        m.GetProperty("scrollY").GetDouble().Should().Be(0, where0 + ": the measurement starts at the top of the document");
                        if (width == 1440)
                        {
                            m.GetProperty("railWidth").GetDouble().Should().BeApproximately(240, 0.6, where0 + ": the rail is the expanded one");
                        }

                        double headerHeight = m.GetProperty("headerHeight").GetDouble();
                        double headerBottom = m.GetProperty("headerBottom").GetDouble();
                        bool brandOnScreen = m.GetProperty("brandOnScreen").GetBoolean();
                        double brandBottom = m.GetProperty("brandBottom").GetDouble();
                        string[] outside = [.. m.GetProperty("outside").EnumerateArray().Select(static x => x.GetString() ?? string.Empty)];
                        string where = $"{width}x{height} {address} {theme} {density}";
                        Record($"{where}: header {headerHeight:0.#} px high, bottom edge {headerBottom:0.#}; rail brand block {m.GetProperty("brandHeight").GetDouble():0.#} px high, bottom edge {brandBottom:0.#}, on screen {brandOnScreen}; outside the header: {outside.Length}");

                        outside.Should().BeEmpty($"{where}: every control's box lies inside the header's box");
                        m.GetProperty("scrollsSideways").GetBoolean().Should().BeFalse($"{where}: the document does not scroll sideways");
                        await studio.AssertNoSidewaysScrollAsync($"{Stores} at {where}");

                        // A header of one row: where the scope selector wraps the bar onto a second row (a phone, on a page with a scope), it is taller than its
                        // token in comfortable as well, and its bottom edge is no longer the brand block's to meet.
                        bool oneRow = headerHeight <= expectedHeader + 0.6;
                        if (width == 1440)
                        {
                            brandOnScreen.Should().BeTrue($"{where}: the rail is on screen at a desktop width, so the line-up check below cannot pass by being skipped");
                        }

                        if (brandOnScreen && oneRow)
                        {
                            Math.Abs(headerBottom - brandBottom).Should().BeLessThanOrEqualTo(1.01, $"{where}: the header's bottom edge and the brand block's are within 1 px; state: {m.GetProperty("state").GetString()}");
                        }

                        if (width == 1440 && oneRow)
                        {
                            // A scrolled document: the header goes up with it and the sticky brand block does not, so the edges are apart by the scroll and by what they
                            // are apart by at rest. What density guarantees there is that this distance is the same in both densities.
                            JsonElement scrolled = await page.EvaluateAsync<JsonElement>(ScrolledEdges);
                            double gap = scrolled.GetProperty("brand").GetDouble() - scrolled.GetProperty("header").GetDouble();
                            Record($"{where}: scrolled {scrolled.GetProperty("scrollY").GetDouble():0.#} px, header bottom edge {scrolled.GetProperty("header").GetDouble():0.#}, brand block's {scrolled.GetProperty("brand").GetDouble():0.#}, apart by {gap:0.#}");
                            scrolled.GetProperty("scrollY").GetDouble().Should().Be(11, $"{where}: the spacer lets the document scroll");
                            if (scrolledGap is { } comfortableGap)
                            {
                                gap.Should().BeApproximately(comfortableGap, 1.01, $"{where}: in a scrolled document the two edges are as far apart in compact as in comfortable");
                            }
                            else
                            {
                                scrolledGap = gap;
                            }
                        }

                        if (width == 1440 || address == Activity)
                        {
                            headerHeight.Should().BeApproximately(expectedHeader, 0.6, $"{where}: the header is {expectedHeader} px when its controls fit one row");
                            oneRow.Should().BeTrue();
                        }
                        else
                        {
                            headerHeight.Should().BeGreaterThanOrEqualTo(expectedHeader - 0.6, $"{where}: the header is at least its token's height (a phone's wraps to two rows)");
                        }
                    }

                    await studio.SetDensityAsync("comfortable");
                }
                }
            }

            studio.AssertClean("the header in both densities");
        });
    }

    [BrowserFact]
    public async Task The_control_height_is_the_floor_of_a_button_in_both_densities()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "density-ms-btn", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await OpenAsync(studio, Stores);

            foreach ((string density, double expected) in new[] { ("comfortable", 32d), ("compact", 28d) })
            {
                await studio.SetDensityAsync(density);

                await SettledAsync(page);

                // The size a button takes from the token alone: an empty one, so no padding or line of text holds it open. (A real .ms-btn is taller: its
                // own padding and line, 32 px in compact and 36 px in comfortable, are what hold it, and the packet leaves them to #207.)
                double height = await page.EvaluateAsync<double>(
                    "() => { const b = document.createElement('button'); b.className = 'ms-btn'; b.style.padding = '0'; b.style.lineHeight = '0'; b.style.border = '0'; document.querySelector('.ms-content').appendChild(b); const h = b.getBoundingClientRect().height; b.remove(); return h; }");
                Record($"{density}: a .ms-btn held open by its min-height only is {height:0.#} px");
                height.Should().BeApproximately(expected, 0.6, $"the {density} control height");
            }
        });
    }

    [BrowserFact]
    public async Task A_selects_room_for_its_chevron_is_24_px_in_both_densities()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "density-select", fixture.Root, "admin", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1440, 900);
            await OpenAsync(studio, Stores);

            foreach (string density in Densities)
            {
                await studio.SetDensityAsync(density);
                await SettledAsync(page);

                // Computed, so it reads whether or not the popover is open; the chevron is drawn 8 px from the edge and is 12 px wide.
                string padding = await page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('#ms-theme-select')).paddingRight");
                Record($"{density}: a select's right padding {padding}");
                padding.Should().Be("24px", $"{density}: the text stops before the chevron whatever the spacing steps are");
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
