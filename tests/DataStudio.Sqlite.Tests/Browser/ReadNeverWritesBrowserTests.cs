using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The plan's verification item: a read never writes. The sample's folder is read before and after a walk of every kind of page, through connections of the test's own that stay open for
/// it, and nothing a read could change has changed: the same files (none the sample names but has not created appears), the same bytes in each database file, the same <c>-wal</c> sizes
/// and the same <c>PRAGMA data_version</c>. The fixture repeats the comparison after the whole browser run, so a write by any other scenario fails the suite too.
/// </summary>
[Collection(SqliteBrowserSuite.Name)]
public sealed class ReadNeverWritesBrowserTests(BrowserSuiteFixture fixture) : SqliteBrowserTests(fixture)
{
    private static readonly string[] Pages =
    [
        "",
        "database/connection",
        "storage",
        "database",
        "database?kind=views",
        "database?kind=triggers",
        "database/object?schema=main&name=customers&tab=rows",
        "database/object?schema=main&name=customers&tab=columns",
        "database/object?schema=main&name=products&tab=keys",
        "database/object?schema=main&name=orders&tab=triggers",
        "database/object?schema=main&name=orders&tab=definition",
        "database/object?schema=main&name=order_totals&tab=definition",
        "database/object?schema=main&name=product_search_idx&tab=rows",
        "database/object?schema=main&name=sqlite_sequence&tab=rows",
        "database/row?schema=main&name=orders&key.id=i:1",
        "database/row?schema=main&name=sqlite_stat1&key.rowid=i:1",
        "relationships",
        "database/object?schema=main&name=notes&tab=rows&store=tenants&db=tenant-c",
        "storage?store=tenants&db=tenant-a",
        "query?sql=select%20count%28%2A%29%20from%20orders",
    ];

    [BrowserFact]
    public async Task Walking_every_kind_of_page_and_running_and_refusing_statements_leaves_every_file_as_it_was()
    {
        await AdminAsync("read-never-writes", async studio =>
        {
            DatabaseFiles before = Fixture.ReadNow();

            foreach (string page in Pages)
            {
                await OpenAsync(studio, page);
                await studio.Page.WaitForFunctionAsync(
                    "() => document.querySelector('.ms-content h1, .ms-content .ms-page-title, .ms-content .ms-db-breadcrumb, .ms-content .ms-page') !== null",
                    null,
                    new PageWaitForFunctionOptions { Timeout = Timeout });
                await studio.Page.WaitForFunctionAsync("() => document.querySelector('.ms-spinner, .ms-loading') === null", null, new PageWaitForFunctionOptions { Timeout = Timeout });
            }

            // The console: a read runs, a write is refused, and Explain plans without running.
            await OpenAsync(studio, "query");
            await studio.Page.Locator("#ms-query-sql").FillAsync("select count(*) from order_lines");
            await studio.Page.Locator("#ms-query-sql").BlurAsync();
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            await HasCountAsync(studio.Page.Locator("table.ms-query-grid tbody tr"), 1);

            await studio.Page.Locator("#ms-query-sql").FillAsync("delete from customers");
            await studio.Page.Locator("#ms-query-sql").BlurAsync();
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            await ShowsAsync(studio.Page.Locator(".ms-query-editor-status"), "Refused by the read guard");

            await studio.Page.Locator("#ms-query-sql").FillAsync("select * from orders");
            await studio.Page.Locator("#ms-query-sql").BlurAsync();
            await studio.Page.Locator(".ms-query-explain").ClickAsync();
            await ShowsAsync(studio.Page.Locator(".ms-query-editor-status"), "nothing ran");

            DatabaseFiles after = Fixture.ReadNow();

            before.Hashes.Should().NotBeEmpty("the sample's database files were found");
            before.DataVersions.Should().HaveCount(4, "the demo database and the three tenants were held open by the test");
            ReadOnlyProof.AssertUnchanged(before, after, "a walk of every kind of page and a refused write");

            studio.AssertClean("walking every kind of page");
        });
    }
}
