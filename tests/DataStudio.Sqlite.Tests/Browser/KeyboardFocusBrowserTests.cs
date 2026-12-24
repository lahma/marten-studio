using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// Where the keyboard is left, in Chromium: after a run and after <i>Cancel</i> in the SQL console, through the <i>Save…</i> prompt, and on
/// the page a row opens. The buttons that had the focus are disabled or gone by then, so without the studio's script it falls to the document.
/// </summary>
[Collection(SqliteBrowserSuite.Name)]
public sealed class KeyboardFocusBrowserTests(BrowserSuiteFixture fixture) : SqliteBrowserTests(fixture)
{
    private const string Editor = "#ms-query-sql";

    /// <summary>A statement that ends only when it is stopped: the recursion has no end and the count waits for all of it.</summary>
    private const string Endless = "with recursive r(x) as (select 1 union all select x + 1 from r) select count(*) from r";

    private static async Task TypeAsync(StudioPage studio, string sql)
    {
        // The editor reports its text on change: blur it, so the server holds what the next button press runs.
        await studio.Page.Locator(Editor).FillAsync(sql);
        await studio.Page.Locator(Editor).BlurAsync();
    }

    private static Task FocusedAsync(ILocator locator) =>
        Assertions.Expect(locator).ToBeFocusedAsync(new LocatorAssertionsToBeFocusedOptions { Timeout = Timeout });

    [BrowserFact]
    public async Task A_run_and_a_cancelled_run_leave_the_focus_in_the_editor_and_the_last_results_on_the_page()
    {
        await AdminAsync("focus-console", async studio =>
        {
            IPage page = studio.Page;
            await OpenAsync(studio, "query");
            await TypeAsync(studio, "select name from sqlite_schema order by name limit 3");

            await page.Locator(".ms-query-run").FocusAsync();
            await page.Keyboard.PressAsync("Enter");

            await HasCountAsync(page.Locator("table.ms-query-grid tbody tr"), 3);
            await FocusedAsync(page.Locator(Editor));

            await TypeAsync(studio, Endless);
            await page.Locator(".ms-query-run").FocusAsync();
            await page.Keyboard.PressAsync("Enter");

            ILocator cancel = page.Locator(".ms-query-cancel");
            await VisibleAsync(cancel);
            await cancel.FocusAsync();
            await page.Keyboard.PressAsync("Enter");

            await ShowsAsync(page.Locator(".ms-query-status-text"), "Cancelled.");
            await FocusedAsync(page.Locator(Editor));
            await HasCountAsync(page.Locator("table.ms-query-grid tbody tr"), 3);

            studio.AssertClean("running and cancelling in the SQL console with the keyboard");
        });
    }

    [BrowserFact]
    public async Task The_save_prompt_takes_the_focus_saves_on_enter_and_gives_it_back()
    {
        await AdminAsync("focus-save", async studio =>
        {
            IPage page = studio.Page;
            await OpenAsync(studio, "query");
            await TypeAsync(studio, "select 1");

            ILocator save = page.Locator(".ms-query-save");
            ILocator name = page.Locator(".ms-query-save-name");

            await save.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await FocusedAsync(name);

            // The default name is selected, so typing replaces it.
            await page.Keyboard.TypeAsync("kept by keyboard");
            await page.Keyboard.PressAsync("Enter");

            await ShowsAsync(page.Locator(".ms-query-drawer-saved"), "kept by keyboard");
            await HasCountAsync(name, 0);
            await FocusedAsync(save);

            // And closed without saving.
            await page.Keyboard.PressAsync("Enter");
            await FocusedAsync(name);
            await page.Locator(".ms-query-drawer-save .ms-btn:not(.ms-btn-primary)").FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await HasCountAsync(name, 0);
            await FocusedAsync(save);
            await HasCountAsync(page.Locator(".ms-query-drawer-saved .ms-query-drawer-pick"), 1);

            studio.AssertClean("saving a query with the keyboard");
        });
    }

    /// <summary>The row's page reads before it draws its heading, after <c>FocusOnNavigate</c> has already looked for one.</summary>
    [BrowserFact]
    public async Task A_row_opened_with_enter_puts_the_focus_on_the_opened_pages_heading()
    {
        await AdminAsync("focus-row", async studio =>
        {
            IPage page = studio.Page;
            await OpenObjectAsync(studio, "customers", "rows");

            ILocator row = GridRows(studio).First;
            await VisibleAsync(row);
            await row.FocusAsync();
            await page.Keyboard.PressAsync("Enter");

            await studio.WaitForLocationAsync("location.pathname.endsWith('/database/row')");
            await FocusedAsync(page.Locator("h1"));

            studio.AssertClean("opening a row with the keyboard");
        });
    }
}
