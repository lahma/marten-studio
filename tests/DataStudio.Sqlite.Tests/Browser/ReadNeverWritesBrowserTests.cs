using Microsoft.Playwright;

namespace DataStudio.Sqlite.Tests.Browser;

/// <summary>
/// The plan's verification item: a read never writes. The sample's folder is read before and after a walk of every kind of page, through connections of the test's own that stay open for
/// it, and nothing a read could change has changed: the same files, the same bytes in each database file, the same <c>-wal</c> sizes and the same <c>PRAGMA data_version</c>. The fixture
/// repeats the comparison after the whole browser run, so a write by any other scenario fails the suite too.
/// </summary>
/// <remarks>
/// <para>
/// <b>The one exception, named:</b> a read-only open of a database in WAL mode that nobody holds open makes a <c>-shm</c> (SQLite's shared-memory index) and an empty <c>-wal</c> beside it
/// and leaves them (D52, accepted in REVIEW-2B and REVIEW-2F). The fixture lists the folder <em>before the suite opens a connection of its own</em>, lets the studio's own read connection be
/// the first to open the default source, and <see cref="ReadOnlyProof.AssertOnlyReadSidecarsAdded" /> allows exactly those two names, and a 0-byte <c>-wal</c>, beside a database whose
/// header says WAL. Any other new file, any file that goes and any changed byte of a <c>.db</c> fails.
/// </para>
/// <para>
/// <b>Outside the file comparison:</b> the sample's <c>cache</c> source is a shared-cache memory database that lives in the host process, so there is no file to hash and no connection the test
/// can hold to it. It is also the one source with no read-only open (a shared-cache memory database cannot be opened that way), which rests on the authorizer and <c>query_only</c> alone, so it
/// has its own scenario: <see cref="ConsoleAndActivityBrowserTests" /> refuses a <c>delete</c> on it and counts its rows again.
/// </para>
/// </remarks>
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
                await studio.Page.WaitForFunctionAsync("() => document.querySelector('.ms-content :is(.ms-spinner, .ms-loading)') === null", null, new PageWaitForFunctionOptions { Timeout = Timeout });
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
            await ShowsAsync(studio.Page.Locator(".ms-workbench-result .ms-query-error"), "Refused by the read guard");

            await studio.Page.Locator("#ms-query-sql").FillAsync("select * from orders");
            await studio.Page.Locator("#ms-query-sql").BlurAsync();
            await studio.Page.Locator(".ms-query-explain").ClickAsync();
            await ShowsAsync(studio.Page.Locator(".ms-query-status-text"), "nothing ran");

            DatabaseFiles after = Fixture.ReadNow();

            before.Hashes.Should().NotBeEmpty("the sample's database files were found");
            before.DataVersions.Should().HaveCount(4, "the demo database and the three tenants were held open by the test");
            ReadOnlyProof.AssertUnchanged(before, after, "a walk of every kind of page and a refused write");
            ReadOnlyProof.AssertOnlyReadSidecarsAdded(Fixture.Initial, after, "a walk of every kind of page and a refused write");

            // The default source's WAL is the one the exception is about, and the studio opened it first: the -wal beside it, if there is one, is empty.
            Fixture.Initial.WalModeDatabases.Should().Contain("demo.db", "the sample's demo database is in WAL mode, which is what makes the exception reachable");

            studio.AssertClean("walking every kind of page");
        });
    }
}
