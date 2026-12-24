using DataStudio.Database.Services;

using Microsoft.Playwright;

namespace DataStudio.Firebird.Integration.Tests.Browser;

/// <summary>
/// The same sample as a visitor the host's write policy refuses: <c>viewer</c> may open the studio and holds no capability's scope. Each page says what it will not show, the
/// structure stays, and no request fails.
/// </summary>
[Collection(FirebirdBrowserSuite.Name)]
public sealed class ViewerWalkBrowserTests(BrowserSuiteFixture fixture) : FirebirdBrowserTests(fixture)
{
    [BrowserFact]
    public async Task A_viewer_sees_the_overview_and_is_refused_rows_and_the_console()
    {
        await RunAsync("viewer-pages", "viewer", async studio =>
        {
            await studio.GoAsync(Host.StudioUrl(), scoped: false);
            await VisibleAsync(studio.Page.Locator(".ms-content"));

            await OpenAsync(studio, string.Empty);
            await ShowsAsync(Content(studio), "ODS version");

            await studio.GoAsync(Host.StudioUrl("activity"), scoped: false);
            await VisibleAsync(studio.Page.Locator(".ms-content"));

            // The console says why and offers nothing to press. Neither is the guard: the service refuses a visitor who drives the circuit (hard rule 5).
            await OpenAsync(studio, "query");
            await ShowsAsync(Content(studio), WritePolicyRefusal.For(StudioCapability.RunSql));
            await Assertions.Expect(studio.Page.Locator(".ms-query-run")).ToBeDisabledAsync(new LocatorAssertionsToBeDisabledOptions { Timeout = Timeout });
            await HasCountAsync(studio.Page.Locator("table.ms-query-grid"), 0);

            studio.AssertClean("a viewer walking the pages");
        });
    }

    [BrowserFact]
    public async Task A_viewer_sees_the_structure_and_no_rows()
    {
        await RunAsync("viewer-browser", "viewer", async studio =>
        {
            await OpenAsync(studio, "database");
            await ShowsAsync(Content(studio), "Your account may not browse the database here");
            await ShowsAsync(Content(studio), "CUSTOMER");

            await OpenRelationAsync(studio, "CUSTOMER");
            await OpenTabAsync(studio, "Rows");
            await ShowsAsync(Content(studio), "Your account may not browse the database here");
            await HasCountAsync(GridRows(studio), 0);

            await OpenAsync(studio, "relationships");
            await ShowsAsync(Content(studio), "SALES_ORDER");

            studio.AssertClean("a viewer walking the database browser");
        });
    }
}
