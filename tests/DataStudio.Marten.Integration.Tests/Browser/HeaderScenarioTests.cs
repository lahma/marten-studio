using Microsoft.Playwright;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// 1.2-HEADER in Data Studio in a real browser: the shell is the Postgres module's, so the longer set is in its suite; this proves the same
/// header under Data Studio's own mount (<c>/marten</c>), the sample's <c>Development</c> badge, the back link out of the mount and
/// the copied address.
/// </summary>
[Collection(BrowserSuite.Name)]
public class HeaderScenarioTests(BrowserSuiteFixture fixture)
{
    private Task RunAsync(string name, Func<StudioPage, Task> body) =>
        BrowserScenario.RunAsync(fixture.Browser, name, fixture.Root, "admin", body);

    [BrowserFact]
    public Task The_header_shows_the_environment_and_copies_the_address_with_its_scope() =>
        RunAsync("marten-header-copy-link", async studio =>
        {
            IPage page = studio.Page;
            await page.Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"], new BrowserContextGrantPermissionsOptions { Origin = fixture.Root.BaseAddress.GetLeftPart(UriPartial.Authority) });

            await studio.GoAsync(fixture.Root.StudioUrl("marten"));

            ILocator badge = page.Locator(".ms-header-left > .ms-env-badge");
            await badge.WaitForAsync();
            (await badge.InnerTextAsync()).Trim().Should().Be("Development");
            (await badge.GetAttributeAsync("class")).Should().Contain("ms-env-badge-development");

            await page.Locator(".ms-copy-link-button").ClickAsync();
            await page.Locator(".ms-copy-link-status", new PageLocatorOptions { HasTextString = "Link copied" }).WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            string clipboard = await page.EvaluateAsync<string>("() => navigator.clipboard.readText()");
            clipboard.Should().Be(page.Url);
            clipboard.Should().Contain("/studio").And.Contain("store=");

            studio.AssertClean("copying the page's link");
        });

    /// <summary>
    /// The header with the tenant picker the Marten sample draws (<c>?tenant=acme</c>) at 768 and 390 px: no part overlaps another or is
    /// cut off, and the Find box opens, takes focus and fits (1.2-UX-FIX-FU). The sample has one store with one database, so the store and
    /// database pickers are absent; no host here registers more.
    /// </summary>
    [BrowserFact]
    public Task The_header_with_the_tenant_picker_has_no_overlap_and_nothing_cut_off_at_768_px() => HeaderLaidOutAsync(768);

    /// <inheritdoc cref="The_header_with_the_tenant_picker_has_no_overlap_and_nothing_cut_off_at_768_px" />
    [BrowserFact]
    public Task The_header_with_the_tenant_picker_has_no_overlap_and_nothing_cut_off_at_390_px() => HeaderLaidOutAsync(390);

    private Task HeaderLaidOutAsync(int width) =>
        RunAsync("marten-header-tenant-" + width, async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(width, 800);

            await studio.GoAsync(fixture.Root.StudioUrl("marten") + "?tenant=acme");
            await page.Locator(".ms-header-left > .ms-env-badge").WaitForAsync();
            await page.Locator("#ms-tenant-select").WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached, Timeout = 30_000 });
            (await page.EvaluateAsync<string>("() => document.querySelector('#ms-tenant-select').value")).Should().Be("acme");

            string[] problems = await page.EvaluateAsync<string[]>(
                """
                () => {
                  const width = document.documentElement.clientWidth;
                  const parts = [...document.querySelectorAll('.ms-header select, .ms-header button, .ms-header a, .ms-header input, .ms-header .ms-env-badge')]
                    .filter(e => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 && getComputedStyle(e).position !== 'absolute'; })
                    .map(e => ({ e, r: e.getBoundingClientRect() }));
                  const problems = [];
                  for (const p of parts) {
                    if (p.r.right > width + 0.5 || p.r.left < -0.5) problems.push('outside the screen: ' + (p.e.className || p.e.tagName) + ' ' + Math.round(p.r.left) + '-' + Math.round(p.r.right));
                  }
                  for (let i = 0; i < parts.length; i++) {
                    for (let j = i + 1; j < parts.length; j++) {
                      const a = parts[i], b = parts[j];
                      if (a.e.contains(b.e) || b.e.contains(a.e)) continue;
                      const w = Math.min(a.r.right, b.r.right) - Math.max(a.r.left, b.r.left);
                      const h = Math.min(a.r.bottom, b.r.bottom) - Math.max(a.r.top, b.r.top);
                      if (w > 1 && h > 1) problems.push('overlap: ' + (a.e.className || a.e.tagName) + ' and ' + (b.e.className || b.e.tagName));
                    }
                  }
                  const doc = document.documentElement;
                  if (doc.scrollWidth > doc.clientWidth) problems.push('the page scrolls sideways');
                  return problems;
                }
                """);

            problems.Should().BeEmpty("the header with its tenant picker is laid out at " + width + " px");

            ILocator toggle = page.Locator(".ms-find-toggle");
            if (await toggle.IsVisibleAsync())
            {
                await toggle.ClickAsync();
            }

            ILocator find = page.Locator(".ms-find input").First;
            await find.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });
            await find.FocusAsync();

            LocatorBoundingBoxResult box = (await find.BoundingBoxAsync())!;
            box.Width.Should().BeGreaterThanOrEqualTo(120, "the Find box is wide enough to type an id into");
            ((double) (box.X + box.Width)).Should().BeLessThanOrEqualTo(width + 0.5);

            studio.AssertClean("showing the header with the tenant picker at " + width + " px");
        });

    [BrowserFact]
    public Task Back_to_application_leaves_the_mount_as_a_normal_navigation() =>
        RunAsync("marten-header-back-to-application", async studio =>
        {
            IPage page = studio.Page;

            await studio.GoAsync(fixture.Root.StudioUrl("marten"));

            ILocator link = page.Locator(".ms-header-right a.ms-back-link");
            await link.WaitForAsync();
            (await link.GetAttributeAsync("href")).Should().Be("/", "the option as written, not re-rooted under /marten");

            // Anything the document fetched while it started is discounted, so only what the click itself does is judged.
            int enhancedBefore = studio.EnhancedNavigations.Count;

            await page.EvaluateAsync("() => { window.__msBeforeBack = 1; }");
            await link.ClickAsync();

            await page.WaitForFunctionAsync("() => location.pathname === '/'", null, new PageWaitForFunctionOptions { Timeout = 30_000 });
            await page.Locator("p", new PageLocatorOptions { HasTextString = "Signed in as" }).WaitForAsync(new LocatorWaitForOptions { Timeout = 30_000 });

            (await page.EvaluateAsync<bool>("() => window.__msBeforeBack === undefined")).Should().BeTrue("the host's page was loaded afresh");
            studio.EnhancedNavigations.Skip(enhancedBefore).Should().BeEmpty("leaving the studio is not an enhanced navigation");
            page.Url.Should().Be(fixture.Root.Url("/"));
        });

    /// <summary>
    /// #204: on a page of no module (Activity) the shell's own Find box is its toggle at 390 px, and the toggle shares the header's row with the
    /// control before it: the header is as tall as the same header with the box taken out of the document, level with its first control, and the page
    /// does not scroll sideways. (The Kafka page, whose scope row the toggle joins, is measured by hand: this host composes no Kafka module.)
    /// </summary>
    [BrowserFact]
    public Task At_390_px_the_shells_Find_toggle_shares_the_row_and_adds_nothing_to_the_headers_height() =>
        RunAsync("marten-header-find-toggle-row", async studio =>
        {
            IPage page = studio.Page;
            await page.SetViewportSizeAsync(390, 800);

            await page.GotoAsync(fixture.Root.StudioUrl("activity"), new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await studio.WaitForCircuitAsync();
            await studio.WaitForInteractiveAsync();
            await page.Locator(".ms-header-find-pages .ms-find-toggle").WaitForAsync();

            double[] m = await page.EvaluateAsync<double[]>(
                """
                () => {
                  const header = document.querySelector('.ms-header');
                  const toggle = document.querySelector('.ms-find-toggle').getBoundingClientRect();
                  const first = document.querySelector('.ms-header .ms-env-badge').getBoundingClientRect();
                  const withBox = header.getBoundingClientRect().height;
                  const find = document.querySelector('.ms-header-find');
                  find.style.display = 'none';
                  const without = header.getBoundingClientRect().height;
                  find.style.display = '';
                  const doc = document.documentElement;
                  return [toggle.top + toggle.height / 2, first.top + first.height / 2, withBox, without, doc.scrollWidth - doc.clientWidth, toggle.width, toggle.height, toggle.left, toggle.right, doc.clientWidth];
                }
                """);

            m[0].Should().BeApproximately(m[1], 2, "the toggle is level with the first control of the header's row (centres: the badge is shorter than the button)");
            m[2].Should().BeLessThanOrEqualTo(m[3] + 0.5, "the box adds no row to the header");
            m[4].Should().BeLessThanOrEqualTo(0, "the page does not scroll sideways (D25)");
            m[5].Should().BeGreaterThanOrEqualTo(24);
            m[6].Should().BeGreaterThanOrEqualTo(24);
            m[7].Should().BeGreaterThanOrEqualTo(0);
            m[8].Should().BeLessThanOrEqualTo(m[9], "the toggle is inside the window");
            studio.AssertClean("the header's Find toggle at 390 px");
        });
}
