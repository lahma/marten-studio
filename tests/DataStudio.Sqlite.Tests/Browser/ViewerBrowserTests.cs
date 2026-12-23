using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The same sample as a visitor the host's write policy refuses: <c>viewer</c> may open the studio and holds neither the scope that reads rows and definitions (<c>BrowseDatabase</c>) nor
/// the one that runs SQL (<c>RunSql</c>), and <c>ops</c> holds the first only. Each page says what it will not show and why, the structure stays, and no request fails.
/// </summary>
/// <remarks>
/// The sample has no read-only switch and registers every capability on, so the capabilities-off wording of D4 (the capability chip naming the property, a page reached by its address saying
/// only that it is not available here) is not reachable through the sample; the module's own tests cover it in bUnit. What the browser can show is the other refusal: the policy's.
/// </remarks>
[Collection(SqliteBrowserSuite.Name)]
public sealed class ViewerBrowserTests(BrowserSuiteFixture fixture) : SqliteBrowserTests(fixture)
{
    [BrowserFact]
    public async Task A_viewer_sees_the_structure_and_is_told_why_rows_and_definitions_are_withheld()
    {
        await RunAsync("viewer-browser", "viewer", async studio =>
        {
            await OpenAsync(studio, "database");
            ILocator content = Content(studio);
            await ShowsAsync(content, "Your account may not browse the database here");
            await ShowsAsync(content, "The structure of its one schema, main, is still shown");
            await HasCountAsync(studio.Page.Locator("table.ms-db-relations tbody tr"), 13);

            // The rows tab says it, and its structure tabs are still there.
            await OpenObjectAsync(studio, "orders", "rows");
            await ShowsAsync(content, "Your account may not read rows here");
            await ShowsAsync(content, "Its structure is on the other tabs");
            await HasCountAsync(GridRows(studio), 0);

            await OpenObjectAsync(studio, "orders", "columns");
            await ShowsAsync(content, "customer_id");

            // A row reached by its address is not shown, and the page does not say whether it exists.
            await OpenAsync(studio, "database/row?schema=main&name=orders&key.id=i:1");
            await ShowsAsync(content, "There is no row with this key here that this studio shows you.");

            studio.AssertClean("a viewer walking the database browser");
        });
    }

    [BrowserFact]
    public async Task A_viewer_is_told_the_console_is_not_theirs_and_it_runs_nothing()
    {
        await RunAsync("viewer-console", "viewer", async studio =>
        {
            await OpenAsync(studio, "query");
            await ShowsAsync(Content(studio), "Your account may not run SQL here.");

            // The button is off for them; the guard is the service's, which refuses regardless (hard rule 5) and has its own test.
            await studio.Page.Locator("#ms-query-sql").FillAsync("select count(*) from customers");
            await studio.Page.Locator("#ms-query-sql").BlurAsync();
            await Assertions.Expect(studio.Page.Locator(".ms-query-run")).ToBeDisabledAsync();
            await studio.Page.Locator("#ms-query-sql").PressAsync("Control+Enter");

            await HasCountAsync(studio.Page.Locator("table.ms-query-grid"), 0);

            studio.AssertClean("a viewer opening the SQL console");
        });
    }

    [BrowserFact]
    public async Task An_ops_user_reads_rows_and_is_told_the_console_is_not_theirs()
    {
        await RunAsync("ops-browser", "ops", async studio =>
        {
            await OpenObjectAsync(studio, "orders", "rows");
            await HasCountAsync(GridRows(studio), 50);

            await OpenAsync(studio, "query");
            await ShowsAsync(Content(studio), "Your account may not run SQL here.");

            studio.AssertClean("an ops user reading rows and opening the SQL console");
        });
    }
}
