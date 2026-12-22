using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The same sample as <c>viewer</c>, who may open the studio and holds no capability scope: every write control is disabled with its reason (a rare one, Delete, is an item of More actions that says why on its second line), and the database browser and the console name what refuses them (the policy: the rail follows the module's capabilities, which are on, so Query stays in it; it goes only when the
/// capability is off, which the read-never-provisions walk asserts). What the pages say is asserted as the module draws it; no wording is invented here.
/// </summary>
[Collection(FisherBrowserSuite.Name)]
public sealed class FisherViewerBrowserTests(BrowserSuiteFixture fixture) : FisherBrowserTests(fixture)
{
    [BrowserFact]
    public async Task A_viewer_cannot_edit_a_document_and_is_told_why()
    {
        await RunAsync("fisher-viewer-document", "viewer", async studio =>
        {
            await OpenAsync(studio, "documents/customer/doc?id=0000000a-0001-0001-0000-000000000001");
            await ShowsAsync(Content(studio), "Customer 2");
            await DisabledAsync(studio.Page.Locator(".ms-doc-edit-btn"));
            await ShowsAsync(studio.Page.Locator("#ms-doc-more-item-0 .ms-menu-item-detail"), "Your account may not delete documents here.");
            await ShowsAsync(studio.Page.Locator(".ms-write-refusal"), "Your account may not edit or delete documents here.");

            await AssertNoForeignWordsAsync(studio);
            studio.AssertClean("a viewer opening a document");
        });
    }

    [BrowserFact]
    public async Task The_projections_stream_and_schema_pages_have_nothing_to_refuse_a_viewer()
    {
        await RunAsync("fisher-viewer-operations", "viewer", async studio =>
        {
            // 3.2.0: the projections page has no control of the daemon for anybody, so there is nothing to refuse there.
            await OpenAsync(studio, "projections");
            await ShowsAsync(Content(studio), "Hosted and running");
            await HasCountAsync(studio.Page.Locator(".ms-projection-row").First, 1);
            await HasCountAsync(studio.Page.Locator("button", new PageLocatorOptions { HasTextString = "Pause daemon" }), 0);
            await HasCountAsync(studio.Page.Locator(".ms-projection-row [role='menuitem']"), 0);
            await ShowsNotAsync(Content(studio), "Your account may not control the daemon here.");

            await OpenAsync(studio, "events/streams/s?id=00000033-0001-0001-0000-000000000001");
            await HasCountAsync(studio.Page.Locator(".ms-stream-timeline-pane"), 1);
            await HasCountAsync(studio.Page.Locator(".ms-stream-page .ms-write-refusal, .ms-stream-page .ms-page-head [role='menuitem']"), 0);

            await OpenAsync(studio, "schema");
            await HasCountAsync(studio.Page.Locator(".ms-schema-toolbar [data-action='check']"), 1);
            await HasCountAsync(studio.Page.Locator(".ms-fisher-schema .ms-write-refusal, .ms-fisher-schema .ms-capability-disabled, .ms-fisher-schema [data-action='apply']"), 0);

            await AssertNoForeignWordsAsync(studio);
            studio.AssertClean("a viewer opening the operations pages");
        });
    }

    [BrowserFact]
    public async Task A_viewer_is_told_the_database_browser_and_the_console_are_not_theirs()
    {
        await RunAsync("fisher-viewer-sqlite", "viewer", async studio =>
        {
            await OpenSqliteAsync(studio, "database");
            await ShowsAsync(Content(studio), "Your account may not browse rows and definitions here.");

            await OpenSqliteAsync(studio, "query");
            await ShowsAsync(Content(studio), "Your account may not run SQL here.");
            await studio.Page.Locator("#ms-query-sql").FillAsync("select count(*) from fi_doc_customer");
            await studio.Page.Locator("#ms-query-sql").BlurAsync();
            await studio.Page.Locator(".ms-query-run").ClickAsync();
            await ShowsAsync(studio.Page.Locator(".ms-workbench-result .ms-query-error"), "may not run SQL");
            await HasCountAsync(studio.Page.Locator("table.ms-query-grid"), 0);


            await AssertNoForeignWordsAsync(studio);
            studio.AssertClean("a viewer opening the SQLite pages");
        });
    }
}
