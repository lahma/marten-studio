using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The same sample as <c>viewer</c>, who may open the studio and holds no capability scope: every write control is disabled with its reason (a rare one, Delete and Archive, is an item of More actions that says why on its second line), and the database browser and the console name what refuses them (the policy: the rail follows the module's capabilities, which are on, so Query stays in it; it goes only when the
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
    public async Task A_viewer_cannot_steer_the_daemon_rebuild_archive_or_apply_a_schema_and_is_told_why()
    {
        await RunAsync("fisher-viewer-operations", "viewer", async studio =>
        {
            await OpenAsync(studio, "projections");
            await ShowsAsync(Content(studio), "Hosted and running");
            await ShowsAsync(Content(studio), "Your account may not control the daemon here.");
            await DisabledAsync(studio.Page.Locator("button", new PageLocatorOptions { HasTextString = "Pause daemon" }));

            // Rebuild is an item of the row's menu: disabled, with the refusal as its second line, which is the notice for it (UX3-PROJECTIONS).
            await Assertions.Expect(studio.Page.Locator(".ms-projection-row [role='menuitem']").First).ToHaveAttributeAsync("aria-disabled", "true", new LocatorAssertionsToHaveAttributeOptions { Timeout = Timeout });
            await ShowsAsync(studio.Page.Locator(".ms-projection-row .ms-menu-item-detail").First, "Your account may not rebuild projections here.");

            await OpenAsync(studio, "events/streams/s?id=00000033-0001-0001-0000-000000000001");
            await ShowsAsync(studio.Page.Locator("#ms-stream-more-item-0 .ms-menu-item-detail"), "Your account may not archive streams here.");

            await OpenAsync(studio, "schema");
            await DisabledAsync(studio.Page.Locator("button", new PageLocatorOptions { HasTextString = "Apply changes" }));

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
