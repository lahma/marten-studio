using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>Find by a document id and by a stream id, and the Activity page listing the audited reads the other scenarios of this one made.</summary>
[Collection(FisherBrowserSuite.Name)]
public sealed class FisherFindAndActivityBrowserTests(BrowserSuiteFixture fixture) : FisherBrowserTests(fixture)
{
    private const string CustomerId = "0000000a-0002-0001-0000-000000000001";
    private const string StreamId = "00000033-0003-0001-0000-000000000001";

    private static async Task FindAsync(StudioPage studio, string text)
    {
        await studio.Page.Locator("#ms-find-input").FillAsync(text);
        await studio.Page.Keyboard.PressAsync("Enter");
    }

    [BrowserFact]
    public async Task Find_takes_a_document_id_to_the_document()
    {
        await AdminAsync("fisher-find-document", async studio =>
        {
            await OpenAsync(studio, string.Empty);

            await FindAsync(studio, CustomerId);
            ILocator hit = studio.Page.Locator(".ms-find-panel a.ms-find-hit").Filter(new LocatorFilterOptions { HasText = "customer" });
            await VisibleAsync(hit);
            await hit.First.ClickAsync();
            await studio.Page.WaitForURLAsync(x => x.Contains("documents/customer/doc", StringComparison.Ordinal), new PageWaitForURLOptions { Timeout = Timeout });
            await ShowsAsync(Content(studio), "customer3@example.test");
        });
    }

    [BrowserFact]
    public async Task Find_takes_a_stream_id_to_the_stream_of_the_tenant_already_in_scope()
    {
        await AdminAsync("fisher-find-stream", async studio =>
        {
            await OpenAsync(studio, "?tenant=acme");

            await FindAsync(studio, StreamId);
            ILocator stream = studio.Page.Locator(".ms-find-panel a.ms-find-hit").Filter(new LocatorFilterOptions { HasText = "Stream" });
            await VisibleAsync(stream);
            await stream.First.ClickAsync();
            await studio.Page.WaitForURLAsync(x => x.Contains("events/streams/s", StringComparison.Ordinal), new PageWaitForURLOptions { Timeout = Timeout });
            await ShowsAsync(Content(studio), "Timeline");
        });
    }

    /// <summary>
    /// Find on a stream id while the scope is "All tenants" opens the stream and switches the scope to the stream's tenant, and the stream page draws its timeline. Until task 85p5 the tenant
    /// search completed on a thread-pool thread, <c>StudioState</c> told the page from there, and the page's first render ("The current thread is not associated with the Dispatcher") left it on
    /// "Loading..." for good; this suite found it.
    /// </summary>
    [BrowserFact]
    public async Task Find_takes_a_stream_id_to_the_stream_when_it_switches_the_tenant()
    {
        await AdminAsync("fisher-find-stream-switching-tenant", async studio =>
        {
            await OpenAsync(studio, string.Empty);

            await FindAsync(studio, StreamId);
            ILocator stream = studio.Page.Locator(".ms-find-panel a.ms-find-hit").Filter(new LocatorFilterOptions { HasText = "Stream" });
            await VisibleAsync(stream);
            await stream.First.ClickAsync();

            // The premise: the scope moved to the stream's own tenant, which is the path that left the page on "Loading...".
            await studio.Page.WaitForURLAsync(x => x.Contains("events/streams/s", StringComparison.Ordinal) && x.Contains("tenant=", StringComparison.Ordinal), new PageWaitForURLOptions { Timeout = Timeout });
            await ShowsAsync(Content(studio), "Timeline");
        });
    }

    private static async Task<int> EntriesAsync(StudioPage studio, string text)
    {
        await studio.GoAsync(studio.Host.Url(SampleSite.StudioPath + "/activity"), scoped: false);
        await ShowsAsync(studio.Page.Locator("h1"), "Activity");

        return await studio.Page.Locator("table.ms-table tbody tr").Filter(new LocatorFilterOptions { HasText = text }).CountAsync();
    }

    [BrowserFact]
    public async Task The_Activity_page_lists_the_audited_reads_this_scenario_made()
    {
        await AdminAsync("fisher-activity", async studio =>
        {
            int ranBefore = await EntriesAsync(studio, "RunSql");

            // Two audited reads of this scenario's own: the rows of a table that is not the store's, and a statement of the console.
            await OpenSqliteAsync(studio, "database/object?schema=main&name=sqlite_sequence&tab=rows");
            await ShowsAsync(studio.Page.Locator(".ms-row-grid"), "fi_events");

            await OpenSqliteAsync(studio, "query");
            await studio.Page.Locator("#ms-query-sql").FillAsync("select count(*) as activity_probe from fi_doc_customer");
            await studio.Page.Locator("#ms-query-sql").BlurAsync();
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            await ShowsAsync(studio.Page.Locator("table.ms-query-grid tbody tr"), "12");

            _ = await EntriesAsync(studio, "RunSql");
            await Assertions.Expect(studio.Page.Locator("table.ms-table tbody tr").Filter(new LocatorFilterOptions { HasText = "RunSql" }))
                .ToHaveCountAsync(ranBefore + 1, new LocatorAssertionsToHaveCountOptions { Timeout = Timeout });

            ILocator entries = studio.Page.Locator("table.ms-table tbody tr");
            ILocator browsed = entries.Filter(new LocatorFilterOptions { HasText = "Browse database rows" }).Filter(new LocatorFilterOptions { HasText = "sqlite_sequence" });
            await VisibleAsync(browsed);
            await ShowsAsync(browsed.First, "admin");
            await ShowsAsync(browsed.First, "BrowseDatabase");
            await ShowsAsync(browsed.First, "succeeded");
        });
    }
}
