using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The suite's one write, as <c>admin</c>: a customer is edited, the diff previewed, and the document saved through Fisher; the page shows the saved version and Activity lists the save. It
/// touches customer 12 and no document another scenario asserts on.
/// </summary>
[Collection(FisherBrowserSuite.Name)]
public sealed class FisherDocumentWriteBrowserTests(BrowserSuiteFixture fixture) : FisherBrowserTests(fixture)
{
    private const string CustomerId = "0000000a-000b-0001-0000-000000000001";

    [BrowserFact]
    public async Task Editing_a_customer_previews_the_diff_saves_it_and_Activity_lists_the_save()
    {
        await AdminAsync("fisher-document-save", async studio =>
        {
            await OpenAsync(studio, "documents/customer/doc?id=" + CustomerId);
            await ShowsAsync(Content(studio), "Customer 12");
            await studio.Page.Locator(".ms-doc-edit-btn").ClickAsync();

            ILocator editor = studio.Page.Locator(".ms-editor-input");
            await VisibleAsync(editor);
            string json = await editor.InputValueAsync();
            json.Should().Contain("\"name\": \"Customer 12\"");

            await editor.FillAsync(json.Replace("\"name\": \"Customer 12\"", "\"name\": \"Customer 12 (edited)\"", StringComparison.Ordinal));
            await editor.BlurAsync();

            await studio.Page.Locator(".ms-editor-preview").ClickAsync();
            ILocator dialog = studio.Page.Locator(".ms-write-preview");
            await ShowsAsync(dialog, "What your edit changes");
            await ShowsAsync(dialog, "name");
            await ShowsAsync(dialog, "Customer 12 (edited)");

            await dialog.Locator(".ms-write-preview-actions button").Last.ClickAsync();

            // The detail goes back to reading, and shows what was saved.
            await VisibleAsync(studio.Page.Locator(".ms-doc-edit-btn"));
            await ShowsAsync(Content(studio), "Customer 12 (edited)");

            await studio.GoAsync(studio.Host.Url(SampleSite.StudioPath + "/activity"), scoped: false);
            ILocator saved = studio.Page.Locator("table.ms-table tbody tr").Filter(new LocatorFilterOptions { HasText = CustomerId });
            await VisibleAsync(saved);
            await ShowsAsync(saved.First, "admin");
            await ShowsAsync(saved.First, "EditDocuments");
            await ShowsAsync(saved.First, "succeeded");
        });
    }
}
