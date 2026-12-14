using Microsoft.Playwright;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// 1.2-POLISH, in a browser at 1280 px against the sample host: Maintenance's Triggers table has no column clipped, a LINQ
/// refusal's caret echo has the width the SQL console's has, and LINQ mode keeps its recent queries in the browser, apart from
/// the other two modes'.
/// </summary>
[Collection(BrowserSuite.Name)]
public class PolishBrowserTests(BrowserSuiteFixture fixture)
{
    /// <summary>What the excerpt keeps, in pixels: 18rem at the browser's default 16 px, less a pixel or two of rounding.</summary>
    private const int ExcerptFloor = 286;

    /// <summary>
    /// The Triggers table at 1280 px: the name column no longer takes the room of the columns after it, so on the sample (PostgreSQL
    /// 17: eight columns) the region has nothing to scroll and every column, the last included, is inside it. A region that
    /// scrolled would still be correct (D25); this is the table not needing it.
    /// </summary>
    [BrowserFact]
    public Task The_Triggers_table_fits_its_region_at_1280_px() => TriggersFitAsync("polish-triggers-1280", widerMetrics: false);

    /// <summary>The same with every text run about 5 % wider, a stand-in for CI's fonts (1.2-FINAL-FIX).</summary>
    [BrowserFact]
    public Task The_Triggers_table_fits_its_region_at_1280_px_with_wider_fonts() => TriggersFitAsync("polish-triggers-1280-wide", widerMetrics: true);

    private async Task TriggersFitAsync(string name, bool widerMetrics)
    {
        await BrowserScenario.RunAsync(fixture.Browser, name, fixture.Root, "admin", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(1280, 800);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/maintenance"));
            await studio.Page.Locator(".ms-maint-table").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            if (widerMetrics)
            {
                await TableFit.WidenAsync(studio.Page);
            }

            TableFit.Report report = await TableFit.MeasureAsync(studio.Page, ".ms-maint-table");

            report.Outside().Should().BeEmpty("every column of the Triggers table is inside its scroll region at 1280 px: " + report.Describe());
            report.Fits.Should().BeTrue("the region has nothing to scroll to: " + report.Describe());

            (await studio.Page.EvaluateAsync<double>(
                "() => document.querySelector('.ms-maint-name').getBoundingClientRect().width"))
                .Should().BeLessThanOrEqualTo(15 * 16 + 20, "the name column stops at 15rem (a max-width, which wider fonts do not move), whatever the identifier");

            studio.AssertClean("the Maintenance page at 1280 px");
        });
    }

    /// <summary>
    /// A LINQ refusal's excerpt - the Order-by's and the predicate's - keeps the width the SQL console's has, at 1280 px with the
    /// saved-queries drawer beside the editor, instead of shrinking to what the message leaves.
    /// </summary>
    [BrowserFact]
    public async Task A_LINQ_refusal_s_caret_echo_is_as_wide_as_the_SQL_consoles_at_1280_px()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "polish-caret-1280", fixture.Root, "admin", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(1280, 800);

            await studio.GoAsync(fixture.Root.StudioUrl(
                "postgres/query?mode=linq&target=events&predicate=" + Uri.EscapeDataString("Version > 0") + "&orderby=" + Uri.EscapeDataString("Version, NoSuchMember desc")));
            await studio.Page.Locator("#ms-query-linq-where").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            // The refusals name a member in the middle of the text, not at its first column: an excerpt at column 0 is not drawn (UX3-POLISH), as it would only repeat the editor's line.
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            // The ordering's alert, found as a screen reader finds it: through the box's own aria-describedby.
            await studio.Page.WaitForFunctionAsync(
                "() => (document.querySelector('#ms-query-linq-orderby')?.getAttribute('aria-describedby') ?? '') !== ''",
                null,
                new PageWaitForFunctionOptions { Timeout = 30_000 });
            string describedBy = (await studio.Page.Locator("#ms-query-linq-orderby").GetAttributeAsync("aria-describedby"))!;
            ILocator order = studio.Page.Locator("#" + describedBy + " .ms-query-caret");
            await order.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            (await order.BoundingBoxAsync())!.Width.Should().BeGreaterThanOrEqualTo(ExcerptFloor, "the Order-by's excerpt is not squeezed by its message");

            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=linq&target=events&predicate=" + Uri.EscapeDataString("Version > 0 and NoSuchMember > 0")));
            await studio.Page.Locator("#ms-query-linq-where").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            ILocator predicate = studio.Page.Locator(".ms-workbench-result .ms-query-error .ms-query-caret");
            await predicate.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            (await predicate.BoundingBoxAsync())!.Width.Should().BeGreaterThanOrEqualTo(ExcerptFloor, "the predicate's excerpt is not squeezed by its message");

            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql&sql=" + Uri.EscapeDataString("select * from nosuchtable_xyz where a = 1")));
            await studio.Page.Locator(".ms-query-run").First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await studio.Page.Locator(".ms-query-run").First.ClickAsync();
            ILocator console = studio.Page.Locator(".ms-query-error .ms-query-caret");
            await console.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            (await console.BoundingBoxAsync())!.Width.Should().BeGreaterThanOrEqualTo(ExcerptFloor, "the console's own excerpt is the width the LINQ ones now have");

            studio.AssertClean("refusals at 1280 px");
        });
    }

    /// <summary>
    /// LINQ mode's drawer: a run that worked is at the head of its recent list, the list survives a reload (it lives in the browser's
    /// <c>localStorage</c>), picking it puts the predicate and the ordering back, and the SQL console's drawer does not show it.
    /// </summary>
    [BrowserFact]
    public async Task A_LINQ_run_is_kept_in_its_own_recent_list_and_comes_back_when_picked()
    {
        await BrowserScenario.RunAsync(fixture.Browser, "polish-linq-recent", fixture.Root, "admin", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(1280, 800);
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=linq&target=events"));
            await studio.Page.Locator("#ms-query-linq-where").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            await studio.Page.Locator("#ms-query-linq-where").FillAsync("Version > 0");
            await studio.Page.Locator("#ms-query-linq-orderby").FillAsync("Sequence");
            await studio.WaitForRunFieldChordAsync("#ms-query-linq-orderby");
            await studio.Page.Locator("#ms-query-linq-orderby").PressAsync("Control+Enter");

            // The saved-and-recent panel is closed until the header's Saved button opens it (D55); the browser remembers it open from here on.
            await studio.Page.Locator(".ms-query-saved-toggle").ClickAsync();

            ILocator recent = studio.Page.Locator(".ms-query-drawer-recent .ms-query-drawer-pick");
            await recent.First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            (await recent.First.TextContentAsync())!.Trim().Should().Be("Version > 0");

            // A reload: the list is read back from the browser, and picking the entry fills both boxes.
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=linq&target=events"));
            await studio.Page.Locator("#ms-query-linq-where").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await recent.First.WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await recent.First.ClickAsync();

            await studio.Page.WaitForFunctionAsync(
                "() => document.querySelector('#ms-query-linq-where').value === 'Version > 0' && document.querySelector('#ms-query-linq-orderby').value === 'Sequence'",
                null,
                new PageWaitForFunctionOptions { Timeout = 30_000 });

            // The entry is in the browser's own storage under the LINQ key, with its ordering, and under no SQL or Marten key: an
            // empty drawer on the SQL page proves nothing if the drawer had not loaded yet, so the storage is asked directly.
            string[] linqKeys = await studio.Page.EvaluateAsync<string[]>(
                "() => Object.keys(window.localStorage).filter(k => k.startsWith('ms_query_recent_') && k.endsWith('_linq') && JSON.parse(window.localStorage.getItem(k)).some(e => e.mode === 'Linq' && e.text === 'Version > 0' && e.orderBy === 'Sequence'))");
            linqKeys.Should().ContainSingle("the run is under the LINQ key, with its ordering");

            string[] otherKeys = await studio.Page.EvaluateAsync<string[]>(
                "() => Object.keys(window.localStorage).filter(k => k.startsWith('ms_query_') && !k.endsWith('_linq') && JSON.parse(window.localStorage.getItem(k)).some(e => e.text === 'Version > 0'))");
            otherKeys.Should().BeEmpty("a LINQ entry is under no other mode's key");

            // And the SQL console's drawer, once it has read its own list, does not show it.
            await studio.GoAsync(fixture.Root.StudioUrl("postgres/query?mode=sql"));
            await studio.Page.Locator(".ms-query-drawer").WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });
            await studio.Page.WaitForFunctionAsync(
                "() => document.querySelector('.ms-query-drawer-recent') === null || document.querySelector('.ms-query-drawer-recent .ms-query-drawer-pick') === null",
                null,
                new PageWaitForFunctionOptions { Timeout = 30_000 });
            (await studio.Page.Locator(".ms-query-drawer-recent .ms-query-drawer-pick").CountAsync()).Should().Be(0);

            studio.AssertClean("a LINQ run kept in its recent list");
        });
    }
}
