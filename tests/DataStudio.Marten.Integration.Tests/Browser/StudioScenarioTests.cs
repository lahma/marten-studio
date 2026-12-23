using System.Text.RegularExpressions;

using Microsoft.Playwright;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// The six things only a browser can prove: the circuit connects, the page becomes interactive, a click
/// reaches the server, a refusal is visible, a sub-path mount serves its own script and stylesheet, and
/// the relationships diagram and its table tell the same story.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this suite exists.</b> Everything else in the repository proves the studio in bUnit or against
/// a live Postgres through its own services. Neither runs a browser, so neither can fail when
/// <c>blazor.web.js</c> 404s under a mount path, when the circuit never negotiates, or when a
/// server-rendered page looks perfect and does nothing when it is clicked — which are the failures a
/// Blazor Server RCL mounted inside somebody else's application actually has.
/// </para>
/// <para>
/// <b>Every scenario asserts its own console and network.</b> See <see cref="StudioPage" />: a page that
/// has lost its circuit still renders, so "it looked right" is not an assertion. Zero
/// <c>console.error</c>, zero <c>console.warn</c>, zero uncaught page errors, and nothing answering 400
/// or more — with the one documented exception allowed by its exact URL rather than by its class.
/// </para>
/// <para>
/// <b>Screenshots on failure only.</b> A passing run writes nothing; a failing one leaves
/// <c>browser-screenshots/{scenario}.png</c> in the test output directory and puts the sample host's own
/// log into the test output, because a Playwright timeout on its own says almost nothing.
/// </para>
/// </remarks>
[Collection(BrowserSuite.Name)]
public class StudioScenarioTests(BrowserSuiteFixture fixture)
{
    /// <summary>A seeded customer's e-mail, which exactly one document carries.</summary>
    private const string KnownCustomerEmail = "customer07@example.com";

    /// <summary>The demo store's three projections, by name.</summary>
    private static readonly string[] SampleProjections = ["OrderSummary", "DailySales", "ShipmentTracker"];

    private static readonly Regex ShipmentTrackerRow = new("projections.*#projection-ShipmentTracker", RegexOptions.None, TimeSpan.FromSeconds(5));

    private static readonly Regex ProjectionInUrl = new("projection=ShipmentTracker", RegexOptions.None, TimeSpan.FromSeconds(5));

    private static readonly Regex Digits = new(@"\d", RegexOptions.None, TimeSpan.FromSeconds(5));

    // ------------------------------------------------------------------------------------------------
    // 1. The circuit connects and the landing page is live
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Signing in as <c>admin</c> and opening <c>/marten</c> gives seven tiles with numbers in them, over a
    /// circuit that is actually attached — proved by moving a control and watching the server re-render.
    /// </summary>
    [BrowserFact]
    public async Task The_overview_connects_its_circuit_and_draws_numbers()
    {
        await RunAsync("overview", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("marten"));

            ILocator tiles = studio.Page.Locator(".ms-stat-tile");

            // The Health tile, not the first: the tiles arrive as their regions do, so counting straight after
            // the first one exists is counting a page that is still filling in. Health is the last of the row (0.4).
            await tiles.Filter(new LocatorFilterOptions { HasTextString = "Health" }).WaitForAsync();

            (await tiles.CountAsync()).Should().Be(3, "the sample's row of what needs attention holds dead letters, the projection lag and health (its daemon runs, so it is a fact and not a tile)");

            // The Overview's regions load independently of the first render - skeletons rather than
            // spinners, deliberately - so a tile can honestly read "unknown" for a moment before its own
            // read lands, and a slower machine catches it there. Waiting for the digits is what separates
            // "this tile never fills", which is the failure worth having, from "this runner painted before
            // the query came back", which is not. The assertion below still runs either way, so a tile
            // that never fills fails with the text it was showing rather than with a timeout.
            try
            {
                await studio.Page.WaitForFunctionAsync(
                    "() => { const v = document.querySelector('.ms-fact-line .ms-fact-value');"
                    + " return v !== null && /\\d/.test(v.textContent ?? ''); }",
                    null,
                    new PageWaitForFunctionOptions { Timeout = 15_000 });
            }
            catch (TimeoutException)
            {
                // Fall through: the assertion says what it read, which is the useful message.
            }

            string values = await studio.Page.Locator(".ms-fact-line .ms-fact-value").First.InnerTextAsync();
            Digits.IsMatch(values).Should().BeTrue(
                "the first tile must carry a number rather than a spinner or 'unknown'; it read: " + values);

            // The interactivity proof. The prerender draws the tiles too; only a live circuit turns a
            // change of the theme picker into a new attribute on the shell.
            await studio.SetThemeAsync("dark");
            await studio.SetThemeAsync("light");

            studio.WebSockets.Should().Contain(
                x => x.Contains("/studio/_blazor", StringComparison.Ordinal),
                "the studio takes its own /_blazor under its mount path");

            studio.AssertClean("opening the Overview as admin and moving the theme picker");
        });
    }

    /// <summary>
    /// What the browser draws itself (a scrollbar, a date field's button and picker) follows the studio's theme, an explicit one over the system's (#306): for the document, whose scrollbar is the
    /// window's, and inside the studio. Text outside the studio stays dark in both, because the one thing drawn there is Blazor's reconnect dialog, which is white and declares no text colour.
    /// </summary>
    [BrowserFact]
    public async Task What_the_browser_draws_itself_follows_the_theme()
    {
        await RunAsync("color-scheme", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("marten"));

            foreach ((ColorScheme system, string theme, string expected) in new[]
                     {
                         (ColorScheme.Dark, "system", "dark"),
                         (ColorScheme.Light, "system", "light"),
                         (ColorScheme.Light, "dark", "dark"),
                         (ColorScheme.Dark, "light", "light"),
                     })
            {
                await studio.Page.EmulateMediaAsync(new PageEmulateMediaOptions { ColorScheme = system });
                await studio.SetThemeAsync(theme);

                // The system colour Canvas is white in a light scheme and dark in a dark one, so a probe says which scheme its place is drawn in.
                string[] drawn = await studio.Page.EvaluateAsync<string[]>(
                    """
                    () => {
                        const scheme = parent => {
                            const probe = document.createElement('div');
                            probe.style.backgroundColor = 'Canvas';
                            parent.appendChild(probe);
                            const canvas = getComputedStyle(probe).backgroundColor;
                            probe.remove();
                            return canvas === 'rgb(255, 255, 255)' ? 'light' : 'dark';
                        };
                        return [scheme(document.body), scheme(document.querySelector('.ms-studio')), getComputedStyle(document.body).color];
                    }
                    """);

                drawn.Should().Equal([expected, expected, "rgb(0, 0, 0)"], "the theme is {0} on a {1} system", theme, system);
            }

            studio.AssertClean("moving the theme picker under both system colour schemes");
        });
    }

    // ------------------------------------------------------------------------------------------------
    // 2. A click reaches the server
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Picking a collection in the rail renders rows, and expanding a JSON node inside a row's preview
    /// is a server-side <c>@onclick</c> round trip — the one thing prerendering cannot fake.
    /// </summary>
    [BrowserFact]
    public async Task The_documents_list_renders_rows_and_expands_a_json_node_over_the_circuit()
    {
        await RunAsync("documents", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("marten/documents"));

            await studio.Page.Locator(".ms-rail-list a[href*='documents/customer']").First.ClickAsync();

            ILocator rows = studio.Page.Locator(".ms-doc-table tbody tr.ms-doc-row");
            await rows.First.WaitForAsync();
            (await rows.CountAsync()).Should().BeGreaterThan(0, "the seeder writes 25 customers");

            // The expander is a button whose @onclick runs on the server and whose answer is a new row in
            // the table. Nothing in the prerendered HTML contains it.
            await studio.Page.Locator(".ms-doc-expander").First.ClickAsync();

            ILocator preview = studio.Page.Locator(".ms-doc-preview-row");
            await preview.First.WaitForAsync();

            ILocator jsonRows = studio.Page.Locator(".ms-doc-preview-row .ms-json-row");
            await jsonRows.First.WaitForAsync();

            int before = await jsonRows.CountAsync();
            before.Should().BeGreaterThan(1, "the preview auto-expands the root, so its properties are rows");

            ILocator collapsed = studio.Page
                .Locator(".ms-doc-preview-row .ms-json-row[aria-expanded='false']")
                .First;

            await collapsed.WaitForAsync();
            await collapsed.Locator(".ms-json-toggle").ClickAsync();

            await studio.Page
                .Locator(".ms-doc-preview-row .ms-json-row[aria-expanded='true']")
                .Nth(1)
                .WaitForAsync();

            int after = await jsonRows.CountAsync();
            after.Should().BeGreaterThan(
                before,
                "expanding a JSON node adds its children, and the server is what decides which rows exist");

            studio.AssertClean("browsing the customer collection and expanding a JSON node");
        });
    }

    /// <summary>The position, among the list's rows, of the element that has the focus, or -1.</summary>
    private const string FocusedDocumentRowIndex = "() => [...document.querySelectorAll('.ms-doc-table tbody tr.ms-doc-row')].indexOf(document.activeElement)";

    /// <summary>
    /// The geometry of the list's last row and of every box that can scroll it or cover it, as one line of numbers: the row's rect, the window, the scroll position, the nearest scrolling ancestor and
    /// the fixed or sticky boxes over the viewport. A failure prints it, so the next one says why. "In view" tolerates one pixel: the page scrolls in whole pixels while the layout is fractional (a table
    /// head of 34.5 px puts the last row's bottom at 900.0625 in a 900 px window at the furthest scroll), and a fraction of a pixel is not out of view.
    /// </summary>
    private const string LastDocumentRowGeometry = """
        () => {
          const r = [...document.querySelectorAll('.ms-doc-table tbody tr.ms-doc-row')].at(-1);
          const box = r.getBoundingClientRect();
          const cover = [];
          for (const e of document.querySelectorAll('body *')) {
            const p = getComputedStyle(e).position;
            if (p !== 'fixed' && p !== 'sticky') { continue; }
            const b = e.getBoundingClientRect();
            if (b.width > 0 && b.height > 0 && b.bottom > 0 && b.top < innerHeight) { cover.push(e.tagName.toLowerCase() + '.' + [...e.classList].join('.') + ' ' + p + ' top=' + b.top.toFixed(1) + ' bottom=' + b.bottom.toFixed(1)); }
          }
          let scroller = r.parentElement;
          while (scroller && !(scroller.scrollHeight > scroller.clientHeight + 1 && /(auto|scroll)/.test(getComputedStyle(scroller).overflowY))) { scroller = scroller.parentElement; }
          const sr = scroller ? scroller.getBoundingClientRect() : null;
          return JSON.stringify({
            row: { top: box.top, bottom: box.bottom, height: box.height },
            innerHeight, scrollY, scrollingElementTop: document.scrollingElement.scrollTop,
            scroller: scroller ? { tag: scroller.tagName.toLowerCase(), cls: scroller.className, top: sr.top, bottom: sr.bottom, scrollTop: scroller.scrollTop, scrollHeight: scroller.scrollHeight, clientHeight: scroller.clientHeight } : null,
            behavior: getComputedStyle(scroller ?? document.documentElement).scrollBehavior,
            cover,
            fonts: document.fonts.status,
            inView: box.top >= -1 && box.bottom <= innerHeight + 1
          });
        }
        """;

    private static async Task<(bool InView, string Geometry)> LastDocumentRowAsync(IPage page)
    {
        string json = await page.EvaluateAsync<string>(LastDocumentRowGeometry);
        return (json.Contains("\"inView\":true", StringComparison.Ordinal), json);
    }

    /// <summary>
    /// #205: with a document row itself focused, the arrow keys, Home and End move between rows and the page does not scroll under them
    /// (nor under Space); a preview row is stepped over; a control inside a row keeps its own keys, Space on its expander opens the
    /// preview once, and the arrow keys on its id link move no row focus.
    /// </summary>
    [BrowserFact]
    public async Task The_arrow_keys_Home_and_End_move_the_focus_between_document_rows_and_a_control_keeps_its_own_keys()
    {
        await RunAsync("documents-arrow-keys", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("marten/documents/customer"));

            ILocator rows = studio.Page.Locator(".ms-doc-table tbody tr.ms-doc-row");
            await rows.First.WaitForAsync();

            int count = await rows.CountAsync();
            count.Should().BeGreaterThan(3, "the seeder writes 25 customers");

            IPage page = studio.Page;
            ILocator previews = page.Locator(".ms-doc-preview-row");

            await rows.Nth(0).FocusAsync();
            double scrollY = await page.EvaluateAsync<double>("() => window.scrollY");

            await page.Keyboard.PressAsync("ArrowDown");
            (await page.EvaluateAsync<int>(FocusedDocumentRowIndex)).Should().Be(1, "ArrowDown moves to the next row");
            (await page.EvaluateAsync<double>("() => window.scrollY")).Should().Be(scrollY, "the browser's own scroll is stopped while a row has the focus");

            await page.Keyboard.PressAsync("ArrowUp");
            (await page.EvaluateAsync<int>(FocusedDocumentRowIndex)).Should().Be(0);

            await page.Keyboard.PressAsync("ArrowUp");
            (await page.EvaluateAsync<int>(FocusedDocumentRowIndex)).Should().Be(0, "there is no wrap");
            (await page.EvaluateAsync<double>("() => window.scrollY")).Should().Be(scrollY);

            // The list is taller than the window: the last row is below the fold until End brings it in, by the least that shows it.
            var before = await LastDocumentRowAsync(page);
            before.InView.Should().BeFalse("the list is taller than the window, so the last row starts out of view (the premise of this test): " + before.Geometry);
            await page.Keyboard.PressAsync("End");
            (await page.EvaluateAsync<int>(FocusedDocumentRowIndex)).Should().Be(count - 1, "End goes to the last row");
            var after = await LastDocumentRowAsync(page);
            after.InView.Should().BeTrue("the focused row is scrolled into view: " + after.Geometry);

            await page.Keyboard.PressAsync("ArrowDown");
            (await page.EvaluateAsync<int>(FocusedDocumentRowIndex)).Should().Be(count - 1, "there is no wrap at the end either");

            await page.Keyboard.PressAsync("Home");
            (await page.EvaluateAsync<int>(FocusedDocumentRowIndex)).Should().Be(0, "Home goes to the first row");

            // With a modifier down the key is the browser's own: the focused row does not change.
            await page.Keyboard.PressAsync("Shift+ArrowDown");
            (await page.EvaluateAsync<int>(FocusedDocumentRowIndex)).Should().Be(0, "Shift+ArrowDown is not a row move");
            await page.Keyboard.PressAsync("Control+ArrowDown");
            (await page.EvaluateAsync<int>(FocusedDocumentRowIndex)).Should().Be(0, "Ctrl+ArrowDown is not a row move");

            // Space on the row opens its preview and does not scroll the page.
            scrollY = await page.EvaluateAsync<double>("() => window.scrollY");
            await page.Keyboard.PressAsync("Space");
            await Assertions.Expect(previews).ToHaveCountAsync(1);
            (await page.EvaluateAsync<double>("() => window.scrollY")).Should().Be(scrollY, "Space on a focused row does not scroll the page");
            (await page.EvaluateAsync<int>(FocusedDocumentRowIndex)).Should().Be(0);

            // The open row's preview is not a row: ArrowDown steps over it.
            await page.Keyboard.PressAsync("ArrowDown");
            (await page.EvaluateAsync<int>(FocusedDocumentRowIndex)).Should().Be(1, "the preview is skipped");
            (await page.EvaluateAsync<bool>("() => document.activeElement.previousElementSibling.classList.contains('ms-doc-preview-row')"))
                .Should().BeTrue("the second row is the one after the preview");

            // Space on a row's own expander opens that preview once: the key must not also reach the row's handler (a second toggle would close it again).
            await rows.Nth(2).Locator(".ms-doc-expander").FocusAsync();
            await page.Keyboard.PressAsync("Space");
            await Assertions.Expect(previews).ToHaveCountAsync(2);

            // A link inside a row keeps its own keys: ArrowDown on it moves no row focus.
            await rows.Nth(1).Locator("a.ms-doc-id").FocusAsync();
            await page.Keyboard.PressAsync("ArrowDown");
            (await page.EvaluateAsync<bool>("() => document.activeElement.matches('tr.ms-doc-row a.ms-doc-id')")).Should().BeTrue();
            (await page.EvaluateAsync<int>(FocusedDocumentRowIndex)).Should().Be(-1);
            await Assertions.Expect(previews).ToHaveCountAsync(2);

            studio.AssertClean("moving between document rows with the arrow keys");
        });
    }

    // ------------------------------------------------------------------------------------------------
    // 3. The query screen, Mode A
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Typing a Marten where clause and running it comes back as a grid, and the clause is the one that
    /// ran: the filter matches exactly one seeded customer, so a clause that never reached the server
    /// would come back with twenty-five rows rather than one.
    /// </summary>
    [BrowserFact]
    public async Task The_query_screen_runs_a_marten_where_clause_and_renders_the_result()
    {
        await RunAsync("query", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?type=customer"));

            await studio.Page.Locator(".ms-query-editor-input").WaitForAsync();
            await studio.Page.FillAsync("#ms-query-where", $"where data ->> 'Email' = '{KnownCustomerEmail}'");

            // The editor commits on change, which is a blur - so the value has to leave the textarea
            // before the run, not as a side effect of the click that runs it.
            await studio.Page.Locator("#ms-query-where").BlurAsync();

            await studio.Page.Locator(".ms-query-run").ClickAsync();

            ILocator rows = studio.Page.Locator(".ms-query-marten-rows tbody tr.ms-table-row");
            await rows.First.WaitForAsync();

            (await rows.CountAsync()).Should().Be(
                1,
                "the clause matches exactly one seeded customer; more rows would mean it never reached the server");

            studio.AssertClean("running a Marten where clause from the Query screen");
        });
    }

    // ------------------------------------------------------------------------------------------------
    // 4. What a viewer sees
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// A <c>viewer</c> — who holds <c>studio:read</c> and not <c>studio:write</c> — gets the write
    /// controls rendered, disabled, and a sentence saying why; nothing they can press deletes anything.
    /// </summary>
    /// <remarks>
    /// Disabled rather than hidden is the deliberate choice (D4 and the note on
    /// <c>DocumentWriteActions</c>): "this studio can edit documents and your account may not" is a
    /// different fact from "this studio cannot edit documents", and somebody who cannot tell them apart
    /// goes and asks the wrong person. What the packet asks for — "no Delete is offered" — is asserted as
    /// the thing that matters: there is no <em>enabled</em> delete control anywhere on the page.
    /// </remarks>
    [BrowserFact]
    public async Task A_viewer_sees_the_write_controls_refused_with_a_reason()
    {
        await RunAsync("viewer", fixture.Root, "viewer", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("marten/documents/customer"));

            ILocator ids = studio.Page.Locator(".ms-doc-table tbody tr.ms-doc-row a.ms-doc-id");
            await ids.First.WaitForAsync();
            await ids.First.ClickAsync();

            await studio.Page.Locator(".ms-doc-write-actions").WaitForAsync();

            ILocator edit = studio.Page.Locator(".ms-doc-edit-btn");
            await edit.WaitForAsync();
            (await edit.IsDisabledAsync()).Should().BeTrue(
                "a visitor the write policy refuses gets the control disabled, not live");

            ILocator refusal = studio.Page.Locator(".ms-write-refusal");
            await refusal.WaitForAsync();
            (await refusal.InnerTextAsync()).Should().NotBeNullOrWhiteSpace(
                "the refusal is said out loud, not only in a tooltip a touch screen never shows");

            // Delete is an item of More actions (UX3-DETAIL-STORE): drawn, refused (aria-disabled), and its second line says why a viewer cannot use it.
            ILocator delete = studio.Page.Locator("#ms-doc-more-item-0, .ms-doc-undelete-btn");
            (await delete.CountAsync()).Should().BeGreaterThan(0, "the control is rendered so the refusal can be read");
            foreach (ILocator control in await delete.AllAsync())
            {
                bool refused = await control.IsDisabledAsync() || await control.GetAttributeAsync("aria-disabled") == "true";
                refused.Should().BeTrue("no delete a viewer can press may exist");
            }

            ((await studio.Page.Locator("#ms-doc-more-item-0 .ms-menu-item-detail").TextContentAsync()) ?? string.Empty)
                .Should().Contain("may not delete", "the item says why on its second line");

            // Every control of the write actions - the menu's items wherever they are drawn, not only its direct children - is refused; the menu's own
            // button is the one that must stay live, to open the menu and read why.
            (await studio.Page.Locator(".ms-doc-write-actions button:not([disabled]):not([aria-disabled='true']):not(#ms-doc-more-button)").CountAsync())
                .Should().Be(0, "every write control on this page is refused for this visitor");

            studio.AssertClean("opening a document as a viewer");
        });
    }

    // ------------------------------------------------------------------------------------------------
    // 5. The sub-path mount
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// The same first scenario against a studio mounted at <c>/ops/marten</c>, plus the four things a
    /// sub-path mount gets wrong: the framework script, the stylesheet, the browser helpers and the
    /// circuit's own negotiate all have to answer under the mount path.
    /// </summary>
    /// <remarks>
    /// This is the failure the suite exists for (D11 and D22). A studio that is served from a mount path
    /// and asks for <c>/_framework/blazor.web.js</c> at the application root renders perfectly, never
    /// becomes interactive, and says nothing in any log the host keeps.
    /// </remarks>
    [BrowserFact]
    public async Task A_sub_path_mount_serves_its_own_script_stylesheet_and_circuit()
    {
        SampleHost host = fixture.SubPathHost;

        await RunAsync("sub-path", host, "admin", async studio =>
        {
            await studio.GoAsync(host.StudioUrl("marten"));

            ILocator tiles = studio.Page.Locator(".ms-stat-tile");

            // The Health tile, for the reason the Overview scenario gives: the tiles arrive as their regions do.
            await tiles.Filter(new LocatorFilterOptions { HasTextString = "Health" }).WaitForAsync();
            (await tiles.CountAsync()).Should().Be(3);

            await studio.SetThemeAsync("dark");

            studio.WebSockets.Should().Contain(
                x => x.Contains(BrowserSuiteFixture.SubPath + "/_blazor", StringComparison.Ordinal),
                "the circuit's socket is mirrored under the mount path, not left at the application root");

            foreach (string path in new[]
                     {
                         BrowserSuiteFixture.SubPath + "/_framework/blazor.web.js",
                         BrowserSuiteFixture.SubPath + "/_content/DataStudio/css/studio.css",
                         BrowserSuiteFixture.SubPath + "/_content/DataStudio/js/studio.js",
                         BrowserSuiteFixture.SubPath + "/_content/DataStudio/js/studio-head.js",
                     })
            {
                IAPIResponse response = await studio.Page.APIRequest.GetAsync(host.Url(path));
                response.Status.Should().Be(200, path + " has to answer under the mount path");
            }

            IAPIResponse negotiate = await studio.Page.APIRequest.PostAsync(
                host.Url(BrowserSuiteFixture.SubPath + "/_blazor/negotiate?negotiateVersion=1"));
            negotiate.Status.Should().Be(200, "SignalR negotiates under the mount path");

            // The one documented exception, allowed by its exact URL rather than by its class: with the
            // studio at /ops/marten there is nothing at /marten, and a 404 is the correct answer.
            string unmounted = host.Url("/studio");
            studio.ExpectStatus(unmounted, 404);

            IResponse? missing = await studio.Page.GotoAsync(unmounted);
            missing.Should().NotBeNull();
            missing!.Status.Should().Be(404, "the default path is not mounted on this host");

            studio.AssertClean("driving the studio mounted at " + BrowserSuiteFixture.SubPath);
        });
    }

    // ------------------------------------------------------------------------------------------------
    // 6. The relationships screen
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// The diagram draws the store's foreign keys and - for a visitor the database browser admits - the
    /// sample's Quartz.NET and legacy tables beside them, and in every view the table beside it lists
    /// exactly the same edges, which is what makes the screen usable by somebody who cannot see the picture.
    /// </summary>
    [BrowserFact]
    public async Task The_relationships_diagram_and_its_table_list_the_same_edges()
    {
        await RunAsync("relationships", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/relationships"));

            await studio.Page.Locator("svg.ms-graph-svg").WaitForAsync();

            // Scoped to the diagram itself: the legend beside it draws sample arrows that carry the same
            // classes, and counting those would compare more edges than there are rows.
            ILocator nodes = studio.Page.Locator("svg.ms-graph-svg .ms-graph-node");
            ILocator tables = studio.Page.Locator("svg.ms-graph-svg .ms-graph-node-table");
            ILocator edges = studio.Page.Locator("svg.ms-graph-svg .ms-graph-edge");
            ILocator rows = studio.Page.Locator(".ms-graph-table tbody tr.ms-graph-row");

            (await nodes.CountAsync()).Should().BeGreaterThan(
                1, "the demo declares foreign keys between order, invoice and customer");

            // Both is the default, and admin passes the write policy BrowseDatabase is asked under, with
            // quartz and legacy in the sample's BrowsableSchemas.
            (await studio.Page.Locator(".ms-graph-views button[aria-pressed='true']").InnerTextAsync())
                .Should().StartWith("Both");
            (await tables.CountAsync()).Should().BeGreaterThan(0, "the sample's Quartz.NET tables take part in keys");

            List<string> titles = [];
            foreach (ILocator title in await tables.Locator(".ms-graph-node-alias").AllAsync())
            {
                // TextContentAsync, not InnerTextAsync: SVG text is not an HTMLElement's rendered text.
                titles.Add((await title.TextContentAsync() ?? string.Empty).Trim());
            }

            titles.Should().Contain("qrtz_triggers");

            await AssertTheTableListsTheDiagramAsync(edges, rows, "the Both view");

            // The Tables view, through the switch - a click that reaches the server and redraws.
            await studio.Page.Locator(".ms-graph-views button", new PageLocatorOptions { HasTextString = "Tables" }).ClickAsync();
            await studio.Page.Locator(".ms-graph-views button[aria-pressed='true']", new PageLocatorOptions { HasTextString = "Tables" })
                .WaitForAsync();

            (await tables.CountAsync()).Should().BeGreaterThan(0);
            await AssertTheTableListsTheDiagramAsync(edges, rows, "the Tables view");

            studio.AssertClean("reading the relationships screen in two views");
        });
    }

    // ------------------------------------------------------------------------------------------------
    // 7. The event flow (1.2, M6)
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Events › Event flow draws which projections read which event types from the configuration alone, and the by-projection table
    /// beside the picture carries every arrow it draws; choosing a projection in the select narrows the picture to it and puts the
    /// choice in the URL.
    /// </summary>
    [BrowserFact]
    public async Task The_event_flow_diagram_and_its_table_tell_the_same_story()
    {
        await RunAsync("event-flow", fixture.Root, "admin", async studio =>
        {
            await studio.GoAsync(fixture.Root.StudioUrl("marten/events/flow"));

            await studio.Page.Locator("svg.ms-graph-svg").WaitForAsync();

            // The sample registers three projections of three shapes, and each has a row.
            foreach (string name in SampleProjections)
            {
                (await studio.Page.Locator($"tr[data-source='{name}']").CountAsync()).Should().Be(1, name + " is a row of the by-projection table");
            }

            string tracker = await studio.Page.Locator("tr[data-source='ShipmentTracker'] .ms-flow-reads").InnerTextAsync();
            tracker.Should().Contain("order_shipped", "an event projection reads the event types of its Project methods' IEvent<T> parameters");

            string daily = await studio.Page.Locator("tr[data-source='DailySales'] .ms-flow-reads").InnerTextAsync();
            daily.Should().Contain("order_placed");

            // Every drawn arrow is on a row of the table.
            List<string> listed = [];
            foreach (ILocator row in await studio.Page.Locator("table.ms-flow-table [data-edge]").AllAsync())
            {
                listed.Add(await row.GetAttributeAsync("data-edge") ?? string.Empty);
            }

            ILocator edges = studio.Page.Locator("svg.ms-graph-svg .ms-graph-edge");
            (await edges.CountAsync()).Should().BeGreaterThan(0, "the sample's projections read event types");

            foreach (ILocator edge in await edges.AllAsync())
            {
                string id = await edge.GetAttributeAsync("data-edge") ?? string.Empty;
                id.Should().NotBeEmpty();
                listed.Should().Contain(id, "the table is the accessible form of the picture");
            }

            // Choosing a projection narrows the picture to it, and the choice is in the URL.
            await studio.Page.Locator("#ms-flow-projection").SelectOptionAsync("ShipmentTracker");

            // A polling assertion, not WaitForURL: the circuit's navigation is a pushState that may land before the wait begins.
            await Assertions.Expect(studio.Page).ToHaveURLAsync(ProjectionInUrl);
            await Assertions.Expect(studio.Page.Locator("svg.ms-graph-svg .ms-flow-node-source")).ToHaveCountAsync(1);

            studio.AssertClean("reading the event flow and filtering it");
        });
    }

    /// <summary>
    /// The Event flow links each projection to its row on the Projections page, and the page scrolls to it once its rows are drawn -
    /// from the flow's link and from the same address pasted into a fresh tab, where the browser alone finds nothing because the rows
    /// do not exist when the document arrives. A short window makes the row sit below the fold, so being in view is a scroll.
    /// </summary>
    [BrowserFact]
    public async Task The_event_flows_projection_link_scrolls_the_projections_page_to_the_row()
    {
        await RunAsync("event-flow-anchor", fixture.Root, "admin", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(StudioPage.ViewportWidth, 300);
            await studio.GoAsync(fixture.Root.StudioUrl("marten/events/flow"));
            await studio.Page.Locator("tr[data-source='ShipmentTracker'] a.ms-flow-source-link").WaitForAsync();

            await studio.Page.Locator("tr[data-source='ShipmentTracker'] a.ms-flow-source-link").ClickAsync();
            await Assertions.Expect(studio.Page).ToHaveURLAsync(ShipmentTrackerRow);
            await Assertions.Expect(studio.Page.Locator("tr#projection-ShipmentTracker")).ToBeInViewportAsync();

            (await studio.Page.EvaluateAsync<double>("window.scrollY")).Should().BeGreaterThan(0, "the row is below the fold, so seeing it is a scroll");

            // The same address, pasted into a fresh load.
            await studio.GoAsync(fixture.Root.StudioUrl("marten/projections") + "#projection-ShipmentTracker");
            await Assertions.Expect(studio.Page.Locator("tr#projection-ShipmentTracker")).ToBeInViewportAsync();
            (await studio.Page.EvaluateAsync<double>("window.scrollY")).Should().BeGreaterThan(0, "a fresh load scrolls too, once the rows are drawn");

            studio.AssertClean("following the event flow's link to a projection row");
        });
    }

    // ------------------------------------------------------------------------------------------------
    // The runner
    // ------------------------------------------------------------------------------------------------

    /// <summary>Runs one scenario through the suite's shared runner - see <see cref="BrowserScenario" />.</summary>
    /// <param name="name">The scenario's name, which is the screenshot's file name.</param>
    /// <param name="host">The sample host to drive.</param>
    /// <param name="user">Which demo user to sign in as.</param>
    /// <param name="body">The scenario.</param>
    private Task RunAsync(string name, SampleHost host, string user, Func<StudioPage, Task> body) =>
        BrowserScenario.RunAsync(fixture.Browser, name, host, user, body);

    private static Task AssertTheTableListsTheDiagramAsync(ILocator edges, ILocator rows, string where) =>
        BrowserScenario.AssertTheTableListsTheDiagramAsync(edges, rows, where);
}
