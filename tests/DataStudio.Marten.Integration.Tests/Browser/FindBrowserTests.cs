using System.Text.Json;
using System.Web;

using Microsoft.Playwright;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// 1.2-SCOPE-3 in a real browser: the header's Find box. <c>/</c> and Ctrl+K go to it (and do not while a character is being typed or a
/// dialog is open), Enter on one match opens it, several matches are a list the arrow keys walk and Escape leaves, and the box holds
/// its place in the header at 1440 px and 390 px - where it is a magnifier and a popover - without the page scrolling sideways.
/// </summary>
[Collection(BrowserSuite.Name)]
public class FindBrowserTests(BrowserSuiteFixture fixture)
{
    private static readonly PageWaitForFunctionOptions Wait = new() { Timeout = 30_000 };

    private Task RunAsync(string name, Func<StudioPage, Task> body) =>
        BrowserScenario.RunAsync(fixture.Browser, name, fixture.Root, "admin", body);

    /// <summary>The id of the first row of a collection, read off its list as a visitor would.</summary>
    private async Task<string> FirstIdOfAsync(StudioPage studio, string collection)
    {
        await studio.GoAsync(fixture.Root.StudioUrl("marten/documents/" + collection));

        ILocator ids = studio.Page.Locator(".ms-doc-table tbody tr.ms-doc-row a.ms-doc-id");
        await ids.First.WaitForAsync();

        return (await ids.First.GetAttributeAsync("title"))!;
    }

    /// <summary>The Activity page, which is no module's and so carries no scope in its address: <c>GoAsync</c> waits for one.</summary>
    private async Task GoToPageOfNoModuleAsync(StudioPage studio)
    {
        await studio.Page.GotoAsync(fixture.Root.StudioUrl("activity"), new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await studio.WaitForCircuitAsync();
        await studio.WaitForInteractiveAsync();
    }

    private static Task<bool> FocusIsInTheBoxAsync(IPage page) =>
        page.EvaluateAsync<bool>("() => document.activeElement && document.activeElement.id === 'ms-find-input'");

    /// <summary>The box is enhanced once the circuit has rendered it and script has been given its field.</summary>
    private static async Task WaitForTheBoxAsync(StudioPage studio)
    {
        await studio.WaitForInteractiveAsync();
        await studio.Page.WaitForFunctionAsync("() => { const f = document.getElementById('ms-find-input'); return !!f && !!f.msFindHandlers; }", null, Wait);
    }

    [BrowserFact]
    public Task Slash_and_Ctrl_K_focus_the_box_and_one_match_opens_when_Enter_is_pressed() =>
        RunAsync("marten-find-keys-and-open", async studio =>
        {
            IPage page = studio.Page;
            string id = await FirstIdOfAsync(studio, "customer");

            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await WaitForTheBoxAsync(studio);

            await page.Locator("body").PressAsync("/");
            (await FocusIsInTheBoxAsync(page)).Should().BeTrue("/ goes to the box");

            await page.Locator("a.ms-nav-link").First.FocusAsync();
            await page.Keyboard.PressAsync("Control+k");
            (await FocusIsInTheBoxAsync(page)).Should().BeTrue("Ctrl+K goes to the box");

            await page.Locator("#ms-find-input").FillAsync(id);
            await page.Keyboard.PressAsync("Enter");

            await page.WaitForURLAsync(static url => url.Contains("marten/documents/customer/doc", StringComparison.Ordinal), new PageWaitForURLOptions { Timeout = 30_000 });
            HttpUtility.ParseQueryString(new Uri(page.Url).Query)["id"].Should().Be(id);
            (await page.Locator("#ms-find-input").InputValueAsync()).Should().Be(id, "the value stays in the box");

            studio.AssertNoPageFetch("opening a find result");
            studio.AssertClean("finding a document by its id");
        });

    [BrowserFact]
    public Task A_slash_that_is_a_character_being_typed_or_that_meets_a_dialog_does_not_move_the_focus() =>
        RunAsync("marten-find-keys-ignored", async studio =>
        {
            IPage page = studio.Page;

            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await WaitForTheBoxAsync(studio);

            // In the box itself it is the character.
            await page.Locator("#ms-find-input").FocusAsync();
            await page.Keyboard.TypeAsync("a/b");
            (await page.Locator("#ms-find-input").InputValueAsync()).Should().Be("a/b");

            // With the shortcut sheet open, neither key leaves it.
            await page.Locator("a.ms-nav-link").First.FocusAsync();
            await page.Keyboard.PressAsync("Shift+Slash");
            await page.WaitForFunctionAsync("() => { const d = document.getElementById('ms-shortcuts'); return d !== null && d.open; }", null, Wait);

            await page.Keyboard.PressAsync("Slash");
            await page.Keyboard.PressAsync("Control+k");
            (await FocusIsInTheBoxAsync(page)).Should().BeFalse("a dialog that is open keeps the keyboard");
            (await page.EvaluateAsync<bool>("() => document.activeElement.closest('#ms-shortcuts') !== null")).Should().BeTrue();

            studio.AssertClean("pressing / where it is not a shortcut");
        });

    [BrowserFact]
    public Task Several_matches_are_a_list_the_arrow_keys_walk_and_Escape_leaves() =>
        RunAsync("marten-find-list-keys", async studio =>
        {
            IPage page = studio.Page;

            // An order's summary document and its stream share an id, and both are worth offering.
            string id = await FirstIdOfAsync(studio, "ordersummary");

            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await WaitForTheBoxAsync(studio);
            string before = page.Url;

            await page.Locator("#ms-find-input").FillAsync(id);
            await page.Keyboard.PressAsync("Enter");

            ILocator hits = page.Locator(".ms-find-panel a.ms-find-hit");
            await hits.First.WaitForAsync();
            (await hits.CountAsync()).Should().BeGreaterThanOrEqualTo(2, "the document and its stream");
            (await page.Locator(".ms-find-status").InnerTextAsync()).Should().MatchRegex("^\\d+ results$");
            page.Url.Should().Be(before, "a list is for the visitor to choose from");

            await page.Keyboard.PressAsync("ArrowDown");
            (await page.EvaluateAsync<string>("() => document.activeElement.getAttribute('href')")).Should().Be(await hits.Nth(0).GetAttributeAsync("href"));
            await page.Keyboard.PressAsync("ArrowDown");
            (await page.EvaluateAsync<string>("() => document.activeElement.getAttribute('href')")).Should().Be(await hits.Nth(1).GetAttributeAsync("href"));
            await page.Keyboard.PressAsync("ArrowUp");
            await page.Keyboard.PressAsync("ArrowUp");
            (await FocusIsInTheBoxAsync(page)).Should().BeTrue("ArrowUp from the first result returns to the box");

            await page.Keyboard.PressAsync("ArrowDown");
            await page.Keyboard.PressAsync("Escape");
            (await FocusIsInTheBoxAsync(page)).Should().BeTrue("Escape on a result returns to the box");
            await page.Locator(".ms-find-panel").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached, Timeout = 30_000 });
            (await page.Locator("#ms-find-input").InputValueAsync()).Should().Be(id, "Escape closes the panel and keeps the text");

            // A result is a link the router follows, not a page load.
            await page.Keyboard.PressAsync("Enter");
            await hits.First.WaitForAsync();
            await hits.Nth(1).ClickAsync();
            await page.WaitForURLAsync(static url => url.Contains("marten/events/streams/s", StringComparison.Ordinal), new PageWaitForURLOptions { Timeout = 30_000 });
            studio.AssertNoPageFetch("following a find result");
            studio.AssertClean("walking the find results");
        });

    [BrowserFact]
    public Task A_value_that_matches_nothing_says_so_and_offers_the_other_stores_when_there_are_any() =>
        RunAsync("marten-find-nothing", async studio =>
        {
            IPage page = studio.Page;

            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await WaitForTheBoxAsync(studio);

            await page.Locator("#ms-find-input").FillAsync("no-such-id-anywhere-0001");
            await page.Keyboard.PressAsync("Enter");

            ILocator panel = page.Locator("[data-ms-find-panel]");
            await panel.WaitForAsync();
            (await page.Locator(".ms-find-status").InnerTextAsync()).Should().Be("Nothing found");
            (await panel.InnerTextAsync()).Should().Contain("matched \"no-such-id-anywhere-0001\"").And.Contain("Searched:");

            await page.Keyboard.PressAsync("Escape");
            await panel.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Detached, Timeout = 30_000 });
            (await FocusIsInTheBoxAsync(page)).Should().BeTrue();

            studio.AssertClean("finding nothing");
        });

    [BrowserFact]
    public Task At_1440_px_the_box_is_in_the_header_and_the_magnifier_is_not() =>
        RunAsync("marten-find-wide", async studio =>
        {
            IPage page = studio.Page;

            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await WaitForTheBoxAsync(studio);

            (await page.Locator(".ms-header-find #ms-find-input").IsVisibleAsync()).Should().BeTrue();
            (await page.Locator(".ms-find-toggle").IsVisibleAsync()).Should().BeFalse("the magnifier is for the narrow screens");

            double[] header = await page.EvaluateAsync<double[]>(
                "() => { const h = document.querySelector('.ms-header').getBoundingClientRect(); const f = document.querySelector('.ms-header-find').getBoundingClientRect(); return [h.height, f.left, f.right, document.documentElement.clientWidth]; }");
            header[0].Should().BeLessThan(100, "the header stays one row beside the box");
            header[2].Should().BeLessThanOrEqualTo(header[3]);

            await studio.AssertNoSidewaysScrollAsync("the header with the Find box at 1440 px");
            studio.AssertClean("showing the Find box in the header");
        });

    [BrowserFact]
    public Task At_390_px_the_box_is_a_magnifier_that_opens_a_popover_and_the_header_keeps_its_two_rows() =>
        RunAsync("marten-find-phone", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(390, 844);

            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await WaitForTheBoxAsync(studio);

            (await page.Locator(".ms-find-toggle").IsVisibleAsync()).Should().BeTrue();
            (await page.Locator("#ms-find-input").IsVisibleAsync()).Should().BeFalse("collapsed, the box is not in the header");

            string layout = await page.EvaluateAsync<string>(
                """
                () => JSON.stringify({
                  header: Math.round(document.querySelector('.ms-header').getBoundingClientRect().height),
                  parts: [...document.querySelectorAll('.ms-header-left > *, .ms-header-find > .ms-find-toggle, .ms-header-right > *, .ms-scope-selector > *')].map(e => {
                    const r = e.getBoundingClientRect();
                    return e.className.toString().split(' ')[0] + ':' + Math.round(r.left) + '-' + Math.round(r.right) + ' y' + Math.round(r.top) + '+' + Math.round(r.height);
                  }),
                })
                """);
            bool[] fits = await page.EvaluateAsync<bool[]>(
                """
                () => {
                  const width = document.documentElement.clientWidth;
                  const outside = [...document.querySelectorAll('.ms-header *')].filter(e => {
                    const r = e.getBoundingClientRect();
                    return r.width > 0 && r.height > 0 && getComputedStyle(e).position !== 'absolute' && (r.right > width + 0.5 || r.left < -0.5);
                  });
                  const doc = document.documentElement;
                  return [doc.scrollWidth <= doc.clientWidth, outside.length === 0];
                }
                """);
            int headerHeight = JsonElement.Parse(layout).GetProperty("header").GetInt32();
            headerHeight.Should().BeLessThan(100, "the scope on one row and the environment, the magnifier and the actions on one more: " + layout);
            fits[0].Should().BeTrue("the page does not scroll sideways at 390 px: " + layout);
            fits[1].Should().BeTrue("and the magnifier does not push anything out of the header: " + layout);

            // The key opens it, as the button does.
            await page.Locator("a.ms-nav-link").First.FocusAsync();
            await page.Keyboard.PressAsync("Slash");
            await page.WaitForFunctionAsync("() => document.getElementById('ms-find-popover').matches(':popover-open')", null, Wait);
            (await FocusIsInTheBoxAsync(page)).Should().BeTrue("/ opens the popover and focuses the box");

            string id = await FirstIdOfAsync(studio, "customer");
            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await WaitForTheBoxAsync(studio);

            await page.Locator(".ms-find-toggle").ClickAsync();
            await page.WaitForFunctionAsync("() => document.getElementById('ms-find-popover').matches(':popover-open')", null, Wait);
            await page.Locator("#ms-find-input").FillAsync(id);
            await page.Keyboard.PressAsync("Enter");

            await page.WaitForURLAsync(static url => url.Contains("marten/documents/customer/doc", StringComparison.Ordinal), new PageWaitForURLOptions { Timeout = 30_000 });
            await page.WaitForFunctionAsync("() => !document.getElementById('ms-find-popover').matches(':popover-open')", null, Wait);

            await studio.AssertNoSidewaysScrollAsync("the page after a find at 390 px");
            studio.AssertClean("using the Find popover at 390 px");
        });

    /// <summary>
    /// #204: Find also goes to the studio's pages, on every page. The shell's own box is drawn on a page of no module (Activity here: this host composes one
    /// module, so its front page redirects to the module's home), with the same shortcut and the same ids, and the one page that matches opens.
    /// </summary>
    [BrowserFact]
    public Task On_a_page_of_no_module_slash_goes_to_the_shells_box_and_a_page_name_opens_the_page() =>
        RunAsync("marten-find-pages-activity", async studio =>
        {
            IPage page = studio.Page;

            await GoToPageOfNoModuleAsync(studio);
            await WaitForTheBoxAsync(studio);

            (await page.Locator("#ms-find-input").CountAsync()).Should().Be(1, "one box, one id, on any page");
            (await page.Locator("#ms-find-input").GetAttributeAsync("aria-label")).Should().Be("Find a page");

            await page.Locator("body").PressAsync("/");
            (await FocusIsInTheBoxAsync(page)).Should().BeTrue("/ goes to the box on every page");

            await page.Locator("#ms-find-input").FillAsync("health");
            await page.Keyboard.PressAsync("Enter");

            // Health is the one page the words match, so it opens by itself, and the box it leaves behind is closed: its results and popover close on the
            // location change, a render after the navigation, so that is waited for, as following a listed page below waits for it.
            await studio.WaitForLocationAsync("location.pathname.endsWith('/postgres/health')");
            await WaitForTheBoxAsync(studio);
            await page.WaitForFunctionAsync("() => !document.querySelector('[data-ms-find-panel]') && !document.getElementById('ms-find-popover').matches(':popover-open')", null, Wait);

            studio.AssertNoPageFetch("opening a page Find offered");
            studio.AssertClean("finding a page from a page of no module");
        });

    [BrowserFact]
    public Task At_390_px_a_page_of_no_module_has_the_magnifier_and_does_not_scroll_sideways() =>
        RunAsync("marten-find-pages-phone", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(390, 844);

            await GoToPageOfNoModuleAsync(studio);
            await WaitForTheBoxAsync(studio);

            (await page.Locator(".ms-find-toggle").IsVisibleAsync()).Should().BeTrue("the toggle is reachable");
            (await page.Locator("#ms-find-input").IsVisibleAsync()).Should().BeFalse("collapsed, the box is not in the header");
            await studio.AssertNoSidewaysScrollAsync("Activity at 390 px with the Find toggle");

            bool[] fits = await page.EvaluateAsync<bool[]>(
                """
                () => {
                  const width = document.documentElement.clientWidth;
                  const t = document.querySelector('.ms-find-toggle').getBoundingClientRect();
                  return [t.left >= -0.5 && t.right <= width + 0.5 && t.width > 0, document.documentElement.scrollWidth <= document.documentElement.clientWidth];
                }
                """);
            fits[0].Should().BeTrue("the toggle is inside the window");
            fits[1].Should().BeTrue("the page does not scroll sideways");

            await page.Locator(".ms-find-toggle").ClickAsync();
            await page.WaitForFunctionAsync("() => document.getElementById('ms-find-popover').matches(':popover-open')", null, Wait);
            (await FocusIsInTheBoxAsync(page)).Should().BeFalse("a click on the toggle opens the popover; the field is there to be typed in");
            (await page.Locator("#ms-find-input").IsVisibleAsync()).Should().BeTrue();
            await studio.AssertNoSidewaysScrollAsync("Activity with its Find popover open at 390 px");
            studio.AssertClean("opening the Find popover on a page of no module at 390 px");
        });

    /// <summary>Following a page that was listed closes the box: the same box stays on the next database page, and its results do not.</summary>
    [BrowserFact]
    public Task Following_a_listed_page_closes_the_popover_and_clears_the_results() =>
        RunAsync("marten-find-pages-follow", async studio =>
        {
            IPage page = studio.Page;

            await studio.GoAsync(fixture.Root.StudioUrl("marten"));
            await WaitForTheBoxAsync(studio);

            await page.Locator("#ms-find-input").FillAsync("s");
            await page.Keyboard.PressAsync("Enter");
            ILocator schema = page.Locator("[data-ms-find-panel] a.ms-find-hit", new PageLocatorOptions { HasTextRegex = new System.Text.RegularExpressions.Regex("^Schema") });
            await schema.First.WaitForAsync();

            await schema.First.ClickAsync();
            await studio.WaitForLocationAsync("location.pathname.endsWith('/marten/schema')");

            await page.WaitForFunctionAsync("() => !document.querySelector('[data-ms-find-panel]') && !document.getElementById('ms-find-popover').matches(':popover-open')", null, Wait);
            studio.AssertClean("following a page Find listed");
        });
}
