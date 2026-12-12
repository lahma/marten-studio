using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The SQL console and the Activity page in Chromium: a <c>select</c> runs and shows rows, Explain draws the query plan and runs nothing, an <c>insert</c> is refused with its sentence and
/// nothing is written, and the Activity page lists what was audited. The shared-cache memory database (the sample's <c>cache</c> source) is covered here: it is outside the file comparison
/// of <see cref="ReadNeverWritesBrowserTests" /> (no file, held in the host process) and has no read-only open, so what keeps it from being written is the authorizer, and this is where that is
/// seen through the page.
/// </summary>
[Collection(SqliteBrowserSuite.Name)]
public sealed class ConsoleAndActivityBrowserTests(BrowserSuiteFixture fixture) : SqliteBrowserTests(fixture)
{
    private const string Editor = "#ms-query-sql";

    private static async Task TypeAsync(StudioPage studio, string sql)
    {
        // The editor reports its text on change: blur it, then the Run button is pressed with the text the server holds.
        await studio.Page.Locator(Editor).FillAsync(sql);
        await studio.Page.Locator(Editor).BlurAsync();
    }

    [BrowserFact]
    public async Task A_select_runs_in_the_console_and_its_rows_are_shown()
    {
        await AdminAsync("console-select", async studio =>
        {
            await OpenAsync(studio, "query");
            await TypeAsync(studio, "select name from sqlite_schema order by name limit 3");
            await studio.Page.Locator(".ms-query-run").ClickAsync();

            await HasCountAsync(studio.Page.Locator("table.ms-query-grid tbody tr"), 3);
            await ShowsAsync(studio.Page.Locator(".ms-query-status-text"), "3 rows");
            await ShowsAsync(studio.Page.Locator("table.ms-query-grid"), "ix_orders_customer");

            studio.AssertClean("running a select in the SQL console");
        });
    }

    [BrowserFact]
    public async Task Explain_draws_the_query_plan_and_runs_nothing()
    {
        await AdminAsync("console-explain", async studio =>
        {
            await OpenAsync(studio, "query");
            await TypeAsync(studio, "select * from orders where customer_id = 7");
            await studio.Page.Locator(".ms-query-explain").ClickAsync();

            await ShowsAsync(studio.Page.Locator(".ms-query-status-text"), "nothing ran");
            ILocator tree = studio.Page.Locator(".ms-query-plan-tree");
            await ShowsAsync(tree, "ix_orders_customer");

            // It drew a plan and no result set.
            await HasCountAsync(studio.Page.Locator("table.ms-query-grid"), 0);

            studio.AssertClean("asking Explain for a plan");
        });
    }

    [BrowserFact]
    public async Task An_insert_is_refused_with_its_sentence_and_nothing_is_written()
    {
        await AdminAsync("console-insert", async studio =>
        {
            await OpenAsync(studio, "query");
            await TypeAsync(studio, "insert into customers (id, name, email, country, created_at) values (9999, 'x', 'x@example.test', 'FI', '2026-01-01')");
            await studio.Page.Locator(".ms-query-run").ClickAsync();

            ILocator status = studio.Page.Locator(".ms-workbench-result .ms-query-error");
            await ShowsAsync(status, "Refused by the read guard");
            await ShowsAsync(status, "nothing is written");
            await HasCountAsync(studio.Page.Locator("table.ms-query-grid"), 0);

            // And a read of the same table says so: no row 9999.
            await TypeAsync(studio, "select count(*) as written from customers where id = 9999");
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            await ShowsAsync(studio.Page.Locator("table.ms-query-grid tbody tr"), "0");
            await ShowsAsync(studio.Page.Locator("table.ms-query-grid thead"), "written");

            studio.AssertClean("having an insert refused by the SQL console");
        });
    }

    [BrowserFact]
    public async Task The_shared_cache_memory_database_refuses_a_delete_and_keeps_its_rows()
    {
        await AdminAsync("console-cache", async studio =>
        {
            const string Cache = "query?store=cache&db=default";

            // The sample seeds cache_entries with 25 rows and keeps them in the host's process.
            await OpenAsync(studio, Cache);
            await TypeAsync(studio, "select count(*) as entries from cache_entries");
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            await ShowsAsync(studio.Page.Locator("table.ms-query-grid tbody tr"), "25");

            await TypeAsync(studio, "delete from cache_entries");
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            ILocator status = studio.Page.Locator(".ms-workbench-result .ms-query-error");
            await ShowsAsync(status, "Refused by the read guard");
            await ShowsAsync(status, "nothing is written");
            await HasCountAsync(studio.Page.Locator("table.ms-query-grid"), 0);

            await TypeAsync(studio, "select count(*) as entries from cache_entries");
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            await ShowsAsync(studio.Page.Locator("table.ms-query-grid tbody tr"), "25");

            studio.AssertClean("having a delete refused on the shared-cache memory database");
        });
    }

    private static async Task<int> EntriesAsync(StudioPage studio, string text)
    {
        await studio.GoAsync(studio.Host.Url(SampleSite.StudioPath + "/activity"), scoped: false);
        await ShowsAsync(studio.Page.Locator("h1"), "Activity");

        return await studio.Page.Locator("table.ms-table tbody tr").Filter(new LocatorFilterOptions { HasText = text }).CountAsync();
    }

    private static async Task EntriesBeyondAsync(StudioPage studio, string text, int before) =>
        _ = await studio.Page.WaitForFunctionAsync(
            "args => [...document.querySelectorAll('table.ms-table tbody tr')].filter(row => row.textContent.includes(args.text)).length > args.before",
            new { text, before },
            new PageWaitForFunctionOptions { Timeout = Timeout });

    [BrowserFact]
    public async Task The_Activity_page_lists_the_entries_this_scenarios_own_reads_wrote()
    {
        await AdminAsync("activity", async studio =>
        {
            // Other scenarios audit the same actions, so what is asserted is what this one adds: the entries are counted first, and then there are more.
            int browsedBefore = await EntriesAsync(studio, "Browse database rows");
            int ranBefore = await EntriesAsync(studio, "RunSql");

            // Two audited reads of this scenario's own: the rows of a table and a statement of the console.
            await OpenObjectAsync(studio, "customers", "rows");
            await HasCountAsync(GridRows(studio), 50);

            await OpenAsync(studio, "query");
            await TypeAsync(studio, "select count(*) as activity_probe from customers");
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            await HasCountAsync(studio.Page.Locator("table.ms-query-grid tbody tr"), 1);

            _ = await EntriesAsync(studio, "RunSql");
            await EntriesBeyondAsync(studio, "Browse database rows", browsedBefore);
            await EntriesBeyondAsync(studio, "RunSql", ranBefore);

            ILocator entries = studio.Page.Locator("table.ms-table tbody tr");
            ILocator browsed = entries.Filter(new LocatorFilterOptions { HasText = "Browse database rows" }).Filter(new LocatorFilterOptions { HasText = "main.customers" });
            await VisibleAsync(browsed);
            await ShowsAsync(browsed.First, "admin");
            await ShowsAsync(browsed.First, "BrowseDatabase");
            await ShowsAsync(browsed.First, "succeeded");

            ILocator ranSql = entries.Filter(new LocatorFilterOptions { HasText = "RunSql" });
            await ShowsAsync(ranSql.First, "admin");

            studio.AssertClean("reading the Activity page");
        });
    }
}
