using Microsoft.Playwright;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// 1.2-UX-FIX, in a browser against the sample host: the sweep's layout defects (Projections at 1280 px, the Overview's tiles at 1440 and
/// 1280, Triggers names, Refresh beside the Mark chip), a typed confirmation reached from the keyboard, and Back after a link to a tenant.
/// </summary>
[Collection(BrowserSuite.Name)]
public class UxFixBrowserTests(BrowserSuiteFixture fixture)
{
    private static readonly PageWaitForFunctionOptions Wait = new() { Timeout = 30_000 };

    private Task RunAsync(string name, Func<StudioPage, Task> body) =>
        BrowserScenario.RunAsync(fixture.Browser, name, fixture.Root, "admin", body);

    /// <summary>
    /// Projections at 1280 px: Last progress and Actions (Rebuild, Start, Stop) are inside the table's scroll region, which has nothing
    /// to scroll to. The region would still be correct (D25); this is the table not needing it.
    /// </summary>
    [BrowserFact]
    public Task The_Projections_table_shows_Last_progress_and_Actions_inside_its_region_at_1280_px() =>
        ProjectionsFitAsync("uxfix-projections-1280", widerMetrics: false);

    /// <summary>
    /// The same, with every text run drawn about 5 % wider (a stand-in for ubuntu-latest's fonts, on which the fit had no margin): the
    /// table must hold with slack, so Actions wraps its buttons rather than running out of the region.
    /// </summary>
    [BrowserFact]
    public Task The_Projections_table_fits_its_region_at_1280_px_with_wider_fonts() =>
        ProjectionsFitAsync("uxfix-projections-1280-wide", widerMetrics: true);

    private Task ProjectionsFitAsync(string name, bool widerMetrics) =>
        RunAsync(name, async studio =>
        {
            await studio.Page.SetViewportSizeAsync(1280, 800);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/projections"));
            await studio.Page.Locator(".ms-projections-table tbody tr.ms-shard-row").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            if (widerMetrics)
            {
                await TableFit.WidenAsync(studio.Page);
            }

            TableFit.Report report = await TableFit.MeasureAsync(studio.Page, ".ms-projections-table");

            report.Outside().Should().BeEmpty("every column of the Projections table, Last progress and Actions included, is inside its region at 1280 px: " + report.Describe());

            string[] buttonsOutside = await studio.Page.EvaluateAsync<string[]>(
                """
                () => {
                    const region = document.querySelector('.ms-projections-table').closest('.ms-table-scroll').getBoundingClientRect();
                    return [...document.querySelectorAll('.ms-projections-table .ms-table-cell-actions button:not([role="menuitem"])')]
                        .filter(b => { const r = b.getBoundingClientRect(); return r.right > region.right + 1 || r.left < region.left - 1; })
                        .map(b => b.textContent.trim());
                }
                """);

            buttonsOutside.Should().BeEmpty("More actions (the row's menu, whose items are in a popover that is closed), Start and Stop are in view");
            report.Fits.Should().BeTrue("the region has nothing to scroll to: " + report.Describe());

            // Slack, not just a fit (1.2-FINAL-FIX-4): the table fitted with zero to spare on Windows and ran 12 px over on ubuntu's fonts.
            // With the stand-in's wider text the same table still has to fit; without it, it has room for a 5 % font difference twice over.
            report.Slack.Should().BeGreaterThanOrEqualTo(widerMetrics ? 0 : 60, "the table's least width leaves room for a different font: " + report.Describe());

            studio.AssertClean("the Projections page at 1280 px");
        });

    /// <summary>
    /// A typed confirmation from the keyboard (1.2-UX-FIX-FU): Confirm is aria-disabled, not disabled, until the phrase matches, so Tab
    /// lands on it whatever the round trip - typed and Tab pressed with no wait for it to enable - and a press on it before the phrase
    /// matches does nothing (bUnit proves that half). Nothing is confirmed.
    /// </summary>
    [BrowserFact]
    public Task Tab_after_typing_the_phrase_of_a_confirmation_lands_on_Confirm_with_no_wait() =>
        RunAsync("uxfix-confirm-tab", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1280, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/projections"));

            // Rebuild is an item of the row's "More actions" menu (UX3-PROJECTIONS): the first row whose item has no reason to give.
            ILocator row = page.Locator(".ms-projection-row", new PageLocatorOptions { Has = page.Locator(".ms-menu-item:not(:has(.ms-menu-item-detail))") }).First;
            await row.Locator(".ms-menu-button > button").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await row.Locator(".ms-menu-button > button").ClickAsync();
            await row.Locator(".ms-menu-item").ClickAsync();

            await page.WaitForFunctionAsync("() => document.activeElement && document.activeElement.id === 'ms-confirm-input'", null, Wait);

            // The phrase is the dialog's own: the row the locator finds at the click need not be the one it found before it.
            string name = await page.Locator(".ms-confirm-label code").InnerTextAsync();

            const string FocusedText = "() => document.activeElement.textContent.trim()";

            // Before the match: Confirm is reachable by Tab, says it is disabled, and pressing it does nothing.
            await page.Keyboard.PressAsync("Tab");
            (await page.EvaluateAsync<string>(FocusedText)).Should().StartWith("Rebuild", "Tab from an empty box lands on Confirm");
            (await page.Locator(".ms-confirm-actions .ms-button-danger").GetAttributeAsync("aria-disabled")).Should().Be("true");

            // (That a press on Confirm before the phrase matches confirms nothing is proved in bUnit, where the owner can be counted.)
            await page.Keyboard.PressAsync("Shift+Tab");
            await page.WaitForFunctionAsync("() => document.activeElement && document.activeElement.id === 'ms-confirm-input'", null, Wait);

            // Typed, and Tab at once: no wait for Confirm to enable.
            await page.Keyboard.TypeAsync(name);
            await page.Keyboard.PressAsync("Tab");

            (await page.EvaluateAsync<string>(FocusedText)).Should().StartWith("Rebuild", "Tab after the last character lands on Confirm, never past it on Cancel");

            await page.Keyboard.PressAsync("Escape");
            await page.WaitForFunctionAsync("() => document.querySelector('dialog.ms-confirm-overlay') === null", null, Wait);

            studio.AssertClean("typing a confirmation's phrase and pressing Tab");
        });

    /// <summary>
    /// A phrase typed while the server's answers are late (g22x): every answer to a keystroke arrives after later keystrokes, and none of
    /// them may put an older value back in the box. On a GitHub runner that happened without any help (2026-11-19, twice): the phrase in
    /// the box no longer matched and the dialog stayed open. Here the circuit's messages are held back 150 ms and a key is typed every 40.
    /// </summary>
    [BrowserFact]
    public Task A_phrase_typed_over_a_slow_connection_is_the_phrase_in_the_box() =>
        RunAsync("uxfix-confirm-slow", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1280, 900);

            await SlowCircuitAsync(page);

            await studio.GoAsync(fixture.Root.StudioUrl("marten/projections"));

            // Rebuild is an item of the row's "More actions" menu (UX3-PROJECTIONS): the first row whose item has no reason to give.
            ILocator row = page.Locator(".ms-projection-row", new PageLocatorOptions { Has = page.Locator(".ms-menu-item:not(:has(.ms-menu-item-detail))") }).First;
            await row.Locator(".ms-menu-button > button").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await row.Locator(".ms-menu-button > button").ClickAsync();
            await row.Locator(".ms-menu-item").ClickAsync();

            await page.WaitForFunctionAsync("() => document.activeElement && document.activeElement.id === 'ms-confirm-input'", null, Wait);
            string name = await page.Locator(".ms-confirm-label code").InnerTextAsync();

            await page.Keyboard.TypeAsync(name, new KeyboardTypeOptions { Delay = 40 });

            // Every answer has arrived when Confirm stops saying it is disabled; the box then holds what was typed, and it held nothing else on
            // the way that the visitor's next key would have been added to.
            await page.WaitForFunctionAsync("() => document.querySelector('.ms-confirm-actions .ms-button-danger').getAttribute('aria-disabled') !== 'true'", null, Wait);
            (await page.Locator("#ms-confirm-input").InputValueAsync()).Should().Be(name);
            (await page.EvaluateAsync<int>("() => window.__msHeldBack || 0")).Should().BeGreaterThan(name.Length, "the circuit's answers were held back: a transport this wrapper does not reach would prove nothing");

            await page.Keyboard.PressAsync("Escape");
            await page.WaitForFunctionAsync("() => document.querySelector('dialog.ms-confirm-overlay') === null", null, Wait);

            studio.AssertClean("typing a confirmation's phrase over a slow connection");
        });

    /// <summary>Holds back what the server sends the page by 150 ms, in order, and counts it in <c>window.__msHeldBack</c>.</summary>
    private static async Task SlowCircuitAsync(IPage page)
    {
        // SignalR's transport sets onmessage on its socket: what the server sends is handed over 150 ms later, in order.
        await page.AddInitScriptAsync(
            """
            (() => {
                const descriptor = Object.getOwnPropertyDescriptor(WebSocket.prototype, 'onmessage');
                Object.defineProperty(WebSocket.prototype, 'onmessage', {
                    configurable: true,
                    get() { return descriptor.get.call(this); },
                    set(handler) {
                        descriptor.set.call(this, typeof handler !== 'function' || !window.__msSlowCircuit
                            ? handler
                            : function (message) { const socket = this; window.__msHeldBack = (window.__msHeldBack || 0) + 1; setTimeout(() => handler.call(socket, message), window.__msSlowCircuit); });
                    }
                });
                window.__msSlowCircuit = 150;
            })();
            """);
    }

    /// <summary>
    /// Keys typed right after Ctrl+Enter in the SQL editor stay (xvfv). The chord sends the editor's text through interop, which tells the
    /// renderer nothing about what the box holds; the render that followed sent the box the text of the moment of the chord, and on a slow
    /// connection that arrived after the next keys and erased them. The chord now raises <c>change</c> first and the box is bound on it.
    /// </summary>
    [BrowserFact]
    public Task Keys_typed_after_Ctrl_Enter_in_the_SQL_editor_over_a_slow_connection_stay() =>
        RunAsync("uxfix-chord-slow", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1280, 900);
            await SlowCircuitAsync(page);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql"));

            ILocator editor = page.Locator(".ms-query-editor-input").First;
            await editor.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await editor.ClickAsync();
            await page.Keyboard.TypeAsync("select 1", new KeyboardTypeOptions { Delay = 20 });
            await studio.WaitForEditorChordAsync(".ms-query-editor-input");
            await page.Keyboard.PressAsync("Control+Enter");
            await page.Keyboard.TypeAsync(" as one", new KeyboardTypeOptions { Delay = 40 });

            // Every render the chord caused has reached the box when the server has had nothing more to say for a second.
            int held = await page.EvaluateAsync<int>(
                """
                () => new Promise(resolve => {
                    let last = -1;
                    const timer = setInterval(() => {
                        const now = window.__msHeldBack || 0;
                        if (now === last) { clearInterval(timer); resolve(now); }
                        last = now;
                    }, 1000);
                })
                """);
            held.Should().BeGreaterThan(0, "the circuit's answers were held back");

            (await editor.InputValueAsync()).Should().Be("select 1 as one", "what was typed after the chord is still in the box");

            studio.AssertClean("typing after Ctrl+Enter over a slow connection");
        });

    /// <summary>
    /// Run runs what the editor shows (jzpn). After Ctrl+Enter the server holds the statement of the chord; a visitor who then puts the
    /// text back to what the box held when they entered it gets no <c>change</c> from the browser on leaving it, so a button that ran the
    /// server's copy ran a statement that was no longer on screen. The buttons read the box.
    /// </summary>
    [BrowserFact]
    public Task Run_runs_the_statement_on_screen_after_a_chord_and_a_change_back() =>
        RunAsync("uxfix-run-live", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1280, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql"));

            ILocator editor = page.Locator(".ms-query-editor-input").First;
            await editor.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            // Committed by leaving the box: what the browser remembers the box as holding.
            await editor.FillAsync("select 11 as first_statement");
            await editor.BlurAsync();

            // Typed over and run by the chord.
            await editor.ClickAsync();
            await page.Keyboard.PressAsync("Control+A");
            await page.Keyboard.TypeAsync("select 22 as second_statement");
            await studio.WaitForEditorChordAsync(".ms-query-editor-input");
            await page.Keyboard.PressAsync("Control+Enter");
            await page.WaitForFunctionAsync("() => [...document.querySelectorAll('.ms-query-grid-name')].some(x => x.textContent.trim() === 'second_statement')", null, Wait);

            // Put back, without leaving the box in between: on leaving it the browser sees the text it saw on entering, and says nothing.
            await page.Keyboard.PressAsync("Control+A");
            await page.Keyboard.TypeAsync("select 11 as first_statement");
            await page.Locator(".ms-query-run").First.ClickAsync();

            await page.WaitForFunctionAsync(
                "() => [...document.querySelectorAll('.ms-query-grid-name')].some(x => x.textContent.trim() === 'first_statement')",
                null,
                new PageWaitForFunctionOptions { Timeout = 15_000 });
            (await editor.InputValueAsync()).Should().Be("select 11 as first_statement");

            studio.AssertClean("running the statement on screen after a chord");
        });

    /// <summary>
    /// The Overview's tiles at 1440 and 1280 px: nothing a tile draws is wider than its card (the Health tile's "N suggestions" ran out of
    /// it at 1440).
    /// </summary>
    [BrowserFact]
    public Task No_tile_of_the_Overview_has_content_wider_than_its_card_at_1440_px() => OverviewTilesFitAsync(1440);

    [BrowserFact]
    public Task No_tile_of_the_Overview_has_content_wider_than_its_card_at_1280_px() => OverviewTilesFitAsync(1280);

    private Task OverviewTilesFitAsync(int width) =>
        RunAsync("uxfix-overview-tiles-" + width, async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(width, 900);
            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await page.Locator(".ms-stat-tile", new PageLocatorOptions { HasTextString = "Health" }).WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            // The Health tile says "checking" until the advisor has answered; it is the one that overflowed, so it is measured answered.
            await page.WaitForFunctionAsync(
                "() => { const t = [...document.querySelectorAll('.ms-stat-tile')].find(x => x.textContent.includes('Health')); const v = t?.querySelector('.ms-stat-tile-value'); return v !== undefined && v !== null && v.textContent.trim() !== 'checking'; }",
                null,
                Wait);

            string[] wide = await page.EvaluateAsync<string[]>(
                """
                () => [...document.querySelectorAll('.ms-stat-tile')].flatMap(card => {
                    const box = card.getBoundingClientRect();
                    const problems = [];
                    if (card.scrollWidth > card.clientWidth + 1) problems.push(card.textContent.trim() + ': scrollWidth ' + card.scrollWidth + ' > ' + card.clientWidth);
                    for (const e of card.querySelectorAll('*')) {
                        const r = e.getBoundingClientRect();
                        if (r.width > 0 && (r.right > box.right + 0.5 || r.left < box.left - 0.5)) problems.push(card.textContent.trim() + ': ' + e.className + ' ' + Math.round(r.right) + ' > ' + Math.round(box.right));
                    }
                    return problems;
                })
                """);

            wide.Should().BeEmpty("no tile's content is wider than its card at " + width + " px");
            studio.AssertClean("the Overview at " + width + " px");
        });

    /// <summary>
    /// Maintenance › Triggers: a name wraps only after an underscore or a dot, never inside a word ("sweep_c / hild"), and the table
    /// still fits its region (POLISH's assertion, with the names now free to wrap at their <c>&lt;wbr&gt;</c>s).
    /// </summary>
    [BrowserFact]
    public Task A_table_name_on_the_Maintenance_page_breaks_only_after_an_underscore_or_a_dot() =>
        RunAsync("uxfix-maintenance-names", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(1280, 800);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/maintenance"));
            await page.Locator(".ms-maint-name").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            string[] broken = await page.EvaluateAsync<string[]>(
                """
                () => [...document.querySelectorAll('.ms-maint-name .ms-mono')].flatMap(el => {
                    const walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
                    const found = [];
                    let previous = null;
                    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
                        for (let i = 0; i < node.data.length; i++) {
                            const range = document.createRange();
                            range.setStart(node, i);
                            range.setEnd(node, i + 1);
                            const rect = range.getBoundingClientRect();
                            if (previous && rect.height > 0 && rect.top > previous.rect.top + 2 && previous.ch !== '_' && previous.ch !== '.') {
                                found.push(el.textContent + ' breaks after "' + previous.ch + '"');
                            }
                            if (rect.height > 0) previous = { rect, ch: node.data[i] };
                        }
                    }
                    return found;
                })
                """);

            broken.Should().BeEmpty("a name breaks only where a <wbr> offers it");

            (await page.EvaluateAsync<bool>("() => { const r = document.querySelector('.ms-maint-table').closest('.ms-table-scroll'); return r.scrollWidth <= r.clientWidth + 1; }"))
                .Should().BeTrue("the columns stay visible at 1280 px");
            studio.AssertClean("the Maintenance page at 1280 px");
        });

    /// <summary>
    /// Refresh beside Mark's chip at 390 px: the chip and Clear wrap to two lines, and Refresh keeps its own height instead of
    /// stretching to the row's.
    /// </summary>
    [BrowserFact]
    public Task Refresh_beside_the_Mark_chip_keeps_its_own_height_at_390_px() =>
        RunAsync("uxfix-refresh-mark-390", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(390, 800);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/maintenance"));

            ILocator mark = page.Locator(".ms-mark button", new PageLocatorOptions { HasTextString = "Mark" }).First;
            await mark.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => { const b = document.querySelector('.ms-mark button'); return b !== null && !b.disabled; }", null, Wait);
            await mark.ClickAsync();
            await page.Locator(".ms-mark-chip").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            double[] heights = await page.EvaluateAsync<double[]>(
                """
                () => {
                    const refresh = [...document.querySelectorAll('.ms-maint-actions > button')].find(b => b.textContent.trim() === 'Refresh');
                    const mark = document.querySelector('.ms-mark');
                    return [refresh.getBoundingClientRect().height, mark.getBoundingClientRect().height];
                }
                """);

            heights[0].Should().BeLessThanOrEqualTo(40, "Refresh is one button's height, not the " + Math.Round(heights[1]) + " px of the Mark chip beside it");
            studio.AssertClean("marking the Maintenance page at 390 px");
        });

    /// <summary>
    /// A clicked link to a tenant moves the picker to it; Back then returns to an address that names no tenant. The address follows the
    /// scope on screen again, instead of being left naming none while the picker still shows the tenant (the sweep's D13).
    /// </summary>
    [BrowserFact]
    public Task Back_after_a_link_to_a_tenant_rewrites_the_address_to_name_the_tenant_the_picker_shows() =>
        RunAsync("uxfix-back-tenant", async studio =>
        {
            IPage page = studio.Page;
            await studio.GoAsync(fixture.Root.StudioUrl("marten/tenants"));

            ILocator link = page.Locator("main a[href*='tenant=acme']").First;
            await link.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await link.ClickAsync();

            await studio.WaitForLocationAsync("location.search.includes('tenant=acme') && !location.pathname.endsWith('/tenants')");
            await page.WaitForFunctionAsync("() => document.querySelector('#ms-tenant-select')?.value === 'acme'", null, Wait);

            await page.EvaluateAsync("() => history.back()");
            await studio.WaitForLocationAsync("location.pathname.endsWith('/tenants')");

            // The entry Back returned to named no tenant. The scope on screen is still acme, so the address is written to say so.
            await studio.WaitForLocationAsync("location.pathname.endsWith('/tenants') && location.search.includes('tenant=acme')");
            (await page.EvaluateAsync<string>("() => document.querySelector('#ms-tenant-select').value")).Should().Be("acme", "the picker did not move");

            // And Forward, then Back again, agree the same way: address and picker never disagree at rest.
            await page.EvaluateAsync("() => history.forward()");
            await studio.WaitForLocationAsync("!location.pathname.endsWith('/tenants')");
            await page.EvaluateAsync("() => history.back()");
            await studio.WaitForLocationAsync("location.pathname.endsWith('/tenants') && location.search.includes('tenant=acme')");
            (await page.EvaluateAsync<string>("() => document.querySelector('#ms-tenant-select').value")).Should().Be("acme");

            studio.AssertNoPageFetch("following a link to a tenant and moving Back and Forward");
        });
}
