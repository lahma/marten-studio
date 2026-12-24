using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// Where the keyboard is left, in Chromium: after a run and after <i>Cancel</i> in the SQL console, through the <i>Save…</i> prompt, on the page a table or a
/// row opens, and after a button of the rows that goes or goes off. What had the focus is gone or disabled by then, so without the studio's script it falls to
/// the document.
/// </summary>
[Collection(SqliteBrowserSuite.Name)]
public sealed class KeyboardFocusBrowserTests(BrowserSuiteFixture fixture) : SqliteBrowserTests(fixture)
{
    private const string Editor = "#ms-query-sql";

    /// <summary>The buttons that take the row filter away, and go with it.</summary>
    private static readonly string[] Clearing = [".ms-row-filter button:text-is('Clear')", ".ms-row-filter-clear", ".ms-row-chip-remove"];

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
            const string sql = "select name from sqlite_schema order by name limit 3";
            await TypeAsync(studio, sql);

            // Held down until after the run: the box that got the focus is not written into.
            await page.Locator(".ms-query-run").FocusAsync();
            await page.Keyboard.DownAsync("Enter");

            await HasCountAsync(page.Locator("table.ms-query-grid tbody tr"), 3);
            await FocusedAsync(page.Locator(Editor));
            await page.Keyboard.DownAsync("Enter");
            await page.Keyboard.DownAsync("Enter");
            await page.Keyboard.UpAsync("Enter");
            await Assertions.Expect(page.Locator(Editor)).ToHaveValueAsync(sql);

            await TypeAsync(studio, Endless);
            await page.Locator(".ms-query-run").FocusAsync();
            await page.Keyboard.PressAsync("Enter");

            // Cancel is where Run was, and answers both keys.
            ILocator cancel = page.Locator(".ms-query-cancel");
            await FocusedAsync(cancel);
            await page.Keyboard.PressAsync("Escape");

            await ShowsAsync(page.Locator(".ms-query-status-text"), "Cancelled.");
            await FocusedAsync(page.Locator(Editor));
            await HasCountAsync(page.Locator("table.ms-query-grid tbody tr"), 3);

            await page.Locator(".ms-query-run").FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await FocusedAsync(cancel);
            await page.Keyboard.PressAsync("Enter");
            await FocusedAsync(page.Locator(Editor));

            // Enter held down on Run repeats on Cancel, which only a press of its own answers.
            await page.Locator(".ms-query-run").FocusAsync();
            await page.Keyboard.DownAsync("Enter");
            await FocusedAsync(cancel);
            await page.Keyboard.DownAsync("Enter");
            await page.Keyboard.DownAsync("Enter");
            await page.Keyboard.UpAsync("Enter");
            await FocusedAsync(cancel);
            await page.Keyboard.PressAsync("Enter");
            await FocusedAsync(page.Locator(Editor));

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

            await page.Keyboard.PressAsync("Enter");
            await FocusedAsync(name);
            await page.Keyboard.PressAsync("Escape");
            await HasCountAsync(name, 0);
            await FocusedAsync(save);
            await HasCountAsync(page.Locator(".ms-query-drawer-saved .ms-query-drawer-pick"), 1);

            studio.AssertClean("saving a query with the keyboard");
        });
    }

    /// <summary>
    /// Each page draws a heading that says what kind of page it is until it has read what the table or the row is called: the focus goes on to the one that says it.
    /// </summary>
    [BrowserFact]
    public async Task A_table_and_a_row_opened_with_enter_put_the_focus_on_the_opened_pages_heading()
    {
        await AdminAsync("focus-row", async studio =>
        {
            IPage page = studio.Page;
            await OpenAsync(studio, "database");

            ILocator table = page.Locator(".ms-db-table a", new PageLocatorOptions { HasTextString = "customers" }).First;
            await VisibleAsync(table);
            await table.FocusAsync();
            await page.Keyboard.PressAsync("Enter");

            await studio.WaitForLocationAsync("location.pathname.endsWith('/database/object')");
            await ShowsAsync(page.Locator("h1"), "customers");
            await FocusedAsync(page.Locator("h1"));

            await OpenObjectAsync(studio, "customers", "rows");
            ILocator row = GridRows(studio).First;
            await VisibleAsync(row);
            await row.FocusAsync();
            await page.Keyboard.PressAsync("Enter");

            await studio.WaitForLocationAsync("location.pathname.endsWith('/database/row')");
            await ShowsAsync(page.Locator("h1"), "customers (");
            await FocusedAsync(page.Locator("h1"));

            studio.AssertClean("opening a table and a row with the keyboard");
        });
    }

    [BrowserFact]
    public async Task A_button_of_the_rows_that_goes_or_goes_off_leaves_the_focus_beside_it()
    {
        await AdminAsync("focus-rows", async studio =>
        {
            IPage page = studio.Page;
            await OpenObjectAsync(studio, "customers", "rows");
            ILocator filter = page.Locator("#ms-row-filter-input");

            foreach (string clear in Clearing)
            {
                await filter.FillAsync("id > 0");
                await page.Keyboard.PressAsync("Enter");
                await VisibleAsync(page.Locator(clear));
                await page.Locator(clear).FocusAsync();
                await page.Keyboard.PressAsync("Enter");
                await HasCountAsync(page.Locator(clear), 0);
                await FocusedAsync(filter);
            }

            // The last page has no next one, and the first none before it.
            ILocator rows = GridRows(studio);
            ILocator next = page.Locator(".ms-pager [data-page='next']");
            ILocator previous = page.Locator(".ms-pager [data-page='previous']");

            async Task PressAsync(string firstId, ILocator focused)
            {
                await page.Keyboard.PressAsync("Enter");
                await Assertions.Expect(FirstColumn(rows.First)).ToHaveTextAsync(firstId, new LocatorAssertionsToHaveTextOptions { Timeout = Timeout });
                await FocusedAsync(focused);
            }

            await next.FocusAsync();
            await PressAsync("51", next);
            await PressAsync("101", next);
            await PressAsync("151", previous);
            await page.Locator(".ms-pager [data-page='first']").FocusAsync();
            await PressAsync("1", next);

            studio.AssertClean("clearing a filter and paging with the keyboard");
        });
    }
}
