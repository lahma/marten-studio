using System.Text.RegularExpressions;

using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// Another source chosen in the header while a page that reads the address is on screen (Tables, an object, a row). The choice writes the address once, and the address
/// written back never becomes a choice of its own: the two answering each other rewrote the address without end, read and audited on every pass.
/// </summary>
[Collection(SqliteBrowserSuite.Name)]
public sealed class SourceSwitchBrowserTests(BrowserSuiteFixture fixture) : SqliteBrowserTests(fixture)
{
    /// <summary>
    /// Records every address the page writes to its history from here on, with when it did: an address the studio writes (<c>replaceState</c>) and a link's
    /// (<c>pushState</c>). Back and Forward write nothing, so they are not among them.
    /// </summary>
    private const string RecordAddressWrites = """
        () => {
          window.__msWrites = [];
          window.__msWrittenAt = performance.now();
          for (const name of ['pushState', 'replaceState']) {
            const original = history[name].bind(history);
            history[name] = (state, title, url) => {
              window.__msWrites.push(String(url));
              window.__msWrittenAt = performance.now();
              return original(state, title, url);
            };
          }
        }
        """;

    /// <summary>
    /// Waits until the address has not been written for a second and a half, or has been written so often that it never will be still, and answers what was written.
    /// A condition on the page, so a slow host waits as long as it needs and a page that loops fails with its addresses rather than with a timeout.
    /// </summary>
    private static async Task<string[]> SettledWritesAsync(StudioPage studio)
    {
        await studio.Page.WaitForFunctionAsync(
            "() => window.__msWrites.length > 20 || performance.now() - window.__msWrittenAt > 1500",
            null,
            new PageWaitForFunctionOptions { Timeout = Timeout });

        return await studio.Page.EvaluateAsync<string[]>("() => window.__msWrites.slice(0, 30)");
    }

    /// <summary>How many refusals (event 9232: the studio's own audit of one) the host has logged.</summary>
    private int RefusalsLogged() => Regex.Count(Host.Process.Log, Regex.Escape("[9232]"));

    /// <summary>
    /// Chooses the tenants source in the header of the page on screen, which the visitor reached by a link from a page of the default source, and asserts that
    /// the address is written once, that the page shows <paramref name="shownAfter" />, that it was refused at most once, and that Back returns to the page the
    /// link was on, of the default source, without a write of its own.
    /// </summary>
    private async Task SwitchAndGoBackAsync(StudioPage studio, Func<Task> shownAfter, Func<Task> shownBefore)
    {
        await studio.WaitForInteractiveAsync();
        await studio.Page.EvaluateAsync(RecordAddressWrites);
        int refused = RefusalsLogged();

        await studio.Page.Locator("#ms-store-select").SelectOptionAsync("tenants");

        string[] writes = await SettledWritesAsync(studio);

        writes.Should().ContainSingle("one choice in the header is one address, and the address the studio wrote is not a choice of its own")
            .Which.Should().Contain("store=tenants").And.Contain("db=tenant-a");
        studio.Page.Url.Should().Contain("store=tenants").And.Contain("db=tenant-a");
        await Assertions.Expect(studio.Page.Locator("#ms-store-select")).ToHaveValueAsync("tenants");
        await shownAfter();
        (RefusalsLogged() - refused).Should().BeLessThanOrEqualTo(1, "a page that says it has nothing to show is refused once, not once for every pass");

        await studio.Page.EvaluateAsync("() => { window.__msWrites = []; window.__msWrittenAt = performance.now(); }");
        await studio.Page.GoBackAsync();

        await studio.WaitForLocationAsync("location.search.includes('store=default')");
        await Assertions.Expect(studio.Page.Locator("#ms-store-select")).ToHaveValueAsync("default");
        await shownBefore();
        (await SettledWritesAsync(studio)).Should().BeEmpty("Back opens an address that already names its source, and nothing has to write it again");

        studio.AssertClean("choosing another source and going back");
    }

    [BrowserFact]
    public async Task Another_source_chosen_on_the_Tables_list_shows_its_tables()
    {
        await AdminAsync("switch-source-tables", async studio =>
        {
            await OpenObjectAsync(studio, "orders", "columns");
            await studio.Page.Locator(".ms-db-breadcrumb a").First.ClickAsync();
            ILocator tables = studio.Page.Locator("table.ms-db-relations tbody");
            await ShowsAsync(tables, "order_lines");

            await SwitchAndGoBackAsync(
                studio,
                async () =>
                {
                    await ShowsAsync(tables, "members");
                    await Assertions.Expect(tables).Not.ToContainTextAsync("order_lines", new LocatorAssertionsToContainTextOptions { Timeout = Timeout });
                },
                () => ShowsAsync(Content(studio), "customer_id"));
        });
    }

    [BrowserFact]
    public async Task Another_source_chosen_on_an_objects_page_says_it_has_no_such_object()
    {
        await AdminAsync("switch-source-object", async studio =>
        {
            await OpenAsync(studio, "database");
            await studio.Page.Locator("a.ms-db-name[title='main.customers']").First.ClickAsync();
            ILocator title = studio.Page.Locator(".ms-db-object-detail h1");
            await ShowsAsync(title, "customers");

            await SwitchAndGoBackAsync(
                studio,
                () => ShowsAsync(studio.Page.Locator(".ms-db-not-found"), "main.customers"),
                () => ShowsAsync(studio.Page.Locator("table.ms-db-relations tbody"), "order_lines"));
        });
    }

    [BrowserFact]
    public async Task Another_source_chosen_on_a_rows_page_says_it_has_no_such_row()
    {
        await AdminAsync("switch-source-row", async studio =>
        {
            await OpenObjectAsync(studio, "orders", "rows");
            await GridRows(studio).First.Locator("a.ms-row-open-link").ClickAsync();
            await studio.WaitForLocationAsync("location.pathname.endsWith('/database/row')");
            await ShowsAsync(Content(studio), "Referenced by");

            await SwitchAndGoBackAsync(
                studio,
                () => VisibleAsync(studio.Page.Locator(".ms-row-not-found")),
                () => HasCountAsync(GridRows(studio), 50));
        });
    }
}
