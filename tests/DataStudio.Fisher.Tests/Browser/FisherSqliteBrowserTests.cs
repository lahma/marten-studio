using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The SQLite module's pages the Fisher module brings, at <c>/studio/sqlite</c>: Storage, the database browser (a <c>fi_</c> table drawn as the store's own, its rows refused as the store's),
/// Relationships, and the SQL console (a select shows rows, Explain draws the tree, an insert is refused with its sentence), reached from the rail's Query.
/// </summary>
[Collection(FisherBrowserSuite.Name)]
public sealed class FisherSqliteBrowserTests(BrowserSuiteFixture fixture) : FisherBrowserTests(fixture)
{
    private const string Editor = "#ms-query-sql";

    private static async Task TypeAsync(StudioPage studio, string sql)
    {
        // The editor reports its text on change: blur it, then the Run button is pressed with the text the server holds.
        await studio.Page.Locator(Editor).FillAsync(sql);
        await studio.Page.Locator(Editor).BlurAsync();
    }

    [BrowserFact]
    public async Task Storage_shows_the_files_and_the_pages_of_the_store()
    {
        await AdminAsync("fisher-sqlite-storage", async studio =>
        {
            await OpenSqliteAsync(studio, "storage");
            await ShowsAsync(Content(studio), "Database file");
            await ShowsAsync(Content(studio), "Write-ahead log");
            await ShowsAsync(Content(studio), "Page size");
            await ShowsAsync(Content(studio), "orders.db");
        });
    }

    [BrowserFact]
    public async Task The_database_browser_draws_a_fi_table_as_the_stores_own_and_refuses_its_rows_as_the_stores()
    {
        await AdminAsync("fisher-sqlite-database", async studio =>
        {
            await OpenSqliteAsync(studio, "database");

            ILocator order = studio.Page.Locator("table.ms-db-relations tbody tr").Filter(new LocatorFilterOptions { Has = studio.Page.Locator("a.ms-db-name[title='main.fi_doc_order']") });
            await HasCountAsync(order, 1);
            await ShowsAsync(order, "order");
            await ShowsAsync(studio.Page.Locator("table.ms-db-relations tbody tr").Filter(new LocatorFilterOptions { Has = studio.Page.Locator("a.ms-db-name[title='main.fi_events']") }), "event store");

            await OpenSqliteAsync(studio, "database/object?schema=main&name=fi_doc_order&tab=rows");
            await ShowsAsync(Content(studio), "Browsed in Documents, where tenancy, soft delete and the serializer apply");
            await HasCountAsync(studio.Page.Locator(".ms-row-grid"), 0);

            await OpenSqliteAsync(studio, "database/object?schema=main&name=fi_events&tab=rows");
            await ShowsAsync(Content(studio), "Fisher's event store tables are never read raw.");
            await HasCountAsync(studio.Page.Locator(".ms-row-grid"), 0);

            // The structure is still there, and a table that is not the store's reads its rows as any database's.
            await OpenSqliteAsync(studio, "database/object?schema=main&name=fi_doc_order&tab=columns");
            await ShowsAsync(Content(studio), "customer_id");
            await OpenSqliteAsync(studio, "database/object?schema=main&name=sqlite_sequence&tab=rows");
            await ShowsAsync(studio.Page.Locator(".ms-row-grid"), "fi_events");
        });
    }

    [BrowserFact]
    public async Task Relationships_draws_the_foreign_keys_the_store_declares()
    {
        await AdminAsync("fisher-sqlite-relationships", async studio =>
        {
            await OpenSqliteAsync(studio, "relationships");
            await VisibleAsync(studio.Page.Locator("svg.ms-graph-svg"));
            await ShowsAsync(Content(studio), "declared and physical");
            await ShowsAsync(studio.Page.Locator(".ms-graph-table"), "invoice");
            await ShowsAsync(studio.Page.Locator(".ms-graph-table"), "customer_id");
        });
    }

    [BrowserFact]
    public async Task The_console_runs_a_select_explains_a_plan_and_refuses_an_insert_with_its_sentence()
    {
        await AdminAsync("fisher-sqlite-console", async studio =>
        {
            await OpenSqliteAsync(studio, "query");

            await TypeAsync(studio, "select count(*) as customers from fi_doc_customer");
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            await ShowsAsync(studio.Page.Locator("table.ms-query-grid tbody tr"), "12");
            await ShowsAsync(studio.Page.Locator("table.ms-query-grid thead"), "customers");

            await TypeAsync(studio, "select * from fi_doc_order where id = 'x'");
            await studio.Page.Locator(".ms-query-explain").ClickAsync();
            await ShowsAsync(studio.Page.Locator(".ms-query-status-text"), "nothing ran");
            await ShowsAsync(studio.Page.Locator(".ms-query-plan-tree"), "fi_doc_order");
            await HasCountAsync(studio.Page.Locator("table.ms-query-grid"), 0);

            await TypeAsync(studio, "insert into fi_doc_minimalnote (id, data) values ('x', '{}')");
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            ILocator status = studio.Page.Locator(".ms-workbench-result .ms-query-error");
            await ShowsAsync(status, "Refused by the read guard");
            await ShowsAsync(status, "nothing is written");
            await HasCountAsync(studio.Page.Locator("table.ms-query-grid"), 0);

            await TypeAsync(studio, "select count(*) as notes from fi_doc_minimalnote");
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            await ShowsAsync(studio.Page.Locator("table.ms-query-grid tbody tr"), "12");
        });
    }

    [BrowserFact]
    public async Task Query_is_in_the_rail_and_its_page_runs_a_search()
    {
        await AdminAsync("fisher-query-rail", async studio =>
        {
            await OpenAsync(studio, string.Empty);
            await studio.Page.Locator("a.ms-nav-link", new PageLocatorOptions { HasTextString = "Query" }).First.ClickAsync();
            await studio.Page.WaitForURLAsync(x => x.Contains("/studio/sqlite/query", StringComparison.Ordinal), new PageWaitForURLOptions { Timeout = Timeout });
            await studio.WaitForInteractiveAsync();

            await TypeAsync(studio, "select email from fi_doc_customer where email = 'customer3@example.test'");
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            await ShowsAsync(studio.Page.Locator("table.ms-query-grid tbody"), "customer3@example.test");
        });
    }
}
