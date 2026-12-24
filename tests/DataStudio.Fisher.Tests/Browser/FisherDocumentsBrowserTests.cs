using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The store kit's document pages over Fisher's SQLite tables: the lists, the recent documents (one id under two tenants is two rows), a document's detail and raw view, the JSON viewer's copy
/// menu, and the editor opened and previewed but never saved. Nothing here writes: the one write of the suite is <see cref="FisherDocumentWriteBrowserTests" />.
/// </summary>
[Collection(FisherBrowserSuite.Name)]
public sealed class FisherDocumentsBrowserTests(BrowserSuiteFixture fixture) : FisherBrowserTests(fixture)
{
    private const string OrderId = "00000016-0005-0001-0000-000000000001";
    private const string OrderSummaryId = "00000033-0000-0001-0000-000000000001";

    /// <summary>A row of the recent list as a reader has it: the text it shows and where its id leads.</summary>
    private sealed class RecentRow
    {
        /// <summary>The text of the row.</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>Where the row's id leads.</summary>
        public string Href { get; set; } = string.Empty;
    }

    private static ILocator ListRows(StudioPage studio) => studio.Page.Locator(".ms-doc-table tbody tr.ms-doc-row");

    [BrowserFact]
    public async Task The_collections_list_the_documents_of_customer_and_of_order()
    {
        await AdminAsync("fisher-documents-lists", async studio =>
        {
            await OpenAsync(studio, "documents");
            await ShowsAsync(Content(studio), "Pick a collection");

            await OpenAsync(studio, "documents/customer");
            await ShowsAsync(Content(studio), "12 documents");
            await HasCountAsync(ListRows(studio), 12);
            await ShowsAsync(ListRows(studio).First, "customer");

            await OpenAsync(studio, "documents/order");
            await ShowsAsync(Content(studio), "12 documents");
            await HasCountAsync(ListRows(studio), 12);
            await ShowsAsync(Content(studio), OrderId);
        });
    }

    /// <summary>The list draws everything but its heading anew for each read, so the pressed button and what is beside it are gone by the time the focus is handed on.</summary>
    [BrowserFact]
    public async Task Paging_and_clearing_the_search_with_the_keyboard_keep_the_focus_in_the_list()
    {
        await AdminAsync("fisher-documents-focus", async studio =>
        {
            IPage page = studio.Page;
            ILocator next = page.Locator(".ms-pager [data-page='next']");
            ILocator previous = page.Locator(".ms-pager [data-page='previous']");
            LocatorAssertionsToBeFocusedOptions wait = new() { Timeout = Timeout };

            await OpenAsync(studio, "documents/customer?size=5");
            await HasCountAsync(ListRows(studio), 5);
            ILocator firstId = ListRows(studio).First.Locator("a.ms-doc-id");
            string first = (await firstId.GetAttributeAsync("href"))!;

            // Five, five and two: the button is there again on the second page, and off on the last.
            await next.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(firstId).Not.ToHaveAttributeAsync("href", first, new LocatorAssertionsToHaveAttributeOptions { Timeout = Timeout });
            await Assertions.Expect(next).ToBeFocusedAsync(wait);
            await page.Keyboard.PressAsync("Enter");
            await HasCountAsync(ListRows(studio), 2);
            await Assertions.Expect(previous).ToBeFocusedAsync(wait);

            await OpenAsync(studio, "documents/customer?q=customer");
            ILocator clear = page.Locator(".ms-doc-search button:text-is('Clear')");
            await clear.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await HasCountAsync(clear, 0);
            await Assertions.Expect(page.Locator("#ms-doc-search-input")).ToBeFocusedAsync(wait);
        });
    }

    [BrowserFact]
    public async Task One_id_under_two_tenants_is_two_recent_documents_each_with_its_tenant()
    {
        await AdminAsync("fisher-documents-recent", async studio =>
        {
            await OpenAsync(studio, "documents/_recent");

            ILocator both = studio.Page.Locator(".ms-doc-table tbody tr").Filter(new LocatorFilterOptions { Has = studio.Page.Locator("a.ms-doc-id[title='2026-01-01']") });
            await HasCountAsync(both, 2);

            // The two rows come in no promised order (both were written in the same moment). What is asserted is what a reader sees and follows, not the markup that draws it: each row's text
            // names its tenant, and the link of that row carries the same tenant.
            RecentRow[] rows = [.. await both.EvaluateAllAsync<RecentRow[]>(
                "rows => rows.map(r => ({ text: r.textContent, href: r.querySelector('a.ms-doc-id').getAttribute('href') }))")];

            rows.Should().ContainSingle(x => x.Text.Contains("acme", StringComparison.Ordinal) && x.Href.Contains("tenant=acme", StringComparison.Ordinal));
            rows.Should().ContainSingle(x => x.Text.Contains("globex", StringComparison.Ordinal) && x.Href.Contains("tenant=globex", StringComparison.Ordinal));
            rows.Should().NotContain(x => x.Text.Contains("acme", StringComparison.Ordinal) && x.Text.Contains("globex", StringComparison.Ordinal), "each row names one tenant");
        });
    }

    [BrowserFact]
    public async Task A_document_opens_in_its_detail_and_its_raw_view_shows_the_stored_json()
    {
        await AdminAsync("fisher-document-detail", async studio =>
        {
            await OpenAsync(studio, "documents/order/doc?id=" + OrderId);
            await ShowsAsync(Content(studio), "fi_doc_order");
            await ShowsAsync(Content(studio), "ORD-globex-5");
            await ShowsAsync(Content(studio), "text");

            await studio.Page.Locator(".ms-segmented-item", new PageLocatorOptions { HasTextString = "Raw" }).ClickAsync();
            await ShowsAsync(Content(studio), "\"reference\": \"ORD-globex-5\"");
            await ShowsAsync(Content(studio), "\"status\": \"Shipped\"");
        });
    }

    [BrowserFact]
    public async Task The_copy_menu_offers_SQLite_expressions_and_the_Fisher_LINQ_path_and_nothing_for_Postgres_or_Marten()
    {
        await AdminAsync("fisher-copy-menu", async studio =>
        {
            await OpenAsync(studio, "documents/order/doc?id=" + OrderId);

            await studio.Page.Locator(".ms-json-key", new PageLocatorOptions { HasTextString = "customerId" }).First.ClickAsync();

            ILocator menu = studio.Page.Locator(".ms-copy-menu:popover-open");
            await VisibleAsync(menu);

            await ShowsAsync(menu, "Copy SQLite json_extract");
            await ShowsAsync(menu, "json_extract(data, '$.customerId')");
            await ShowsAsync(menu, "Copy SQLite ->> path");
            await ShowsAsync(menu, "data ->> '$.customerId'");
            await ShowsAsync(menu, "Copy Fisher LINQ path");
            await ShowsAsync(menu, "x.CustomerId");

            string text = await menu.InnerTextAsync();
            text.Should().NotMatchRegex("(?i)postgres|marten|jsonb|#>>|->>\\s*'\\{");
            (await menu.Locator(".ms-menu-item-label").AllInnerTextsAsync()).Select(static x => x.Trim())
                .Should().BeEquivalentTo(["Copy value", "Copy JSONPath", "Copy SQLite json_extract", "Copy SQLite ->> path", "Copy Fisher LINQ path"]);

            await studio.Page.Keyboard.PressAsync("Escape");
        });
    }

    [BrowserFact]
    public async Task An_order_with_a_strongly_typed_id_opens_in_the_editor_and_previews_without_an_id_error()
    {
        await AdminAsync("fisher-editor-order", async studio =>
        {
            await OpenAsync(studio, "documents/order/doc?id=" + OrderId);
            await EnabledAsync(studio.Page.Locator(".ms-doc-edit-btn"));
            await studio.Page.Locator(".ms-doc-edit-btn").ClickAsync();

            await VisibleAsync(studio.Page.Locator(".ms-editor-input"));
            await ShowsAsync(Content(studio), "Fisher saves the document as its type serializes it");

            await studio.Page.Locator(".ms-editor-preview").ClickAsync();
            ILocator dialog = studio.Page.Locator(".ms-write-preview");
            await ShowsAsync(dialog, "What saving would do");
            await ShowsAsync(dialog, "Nothing is lost");
            await HasCountAsync(studio.Page.Locator(".ms-doc-edit-refusal, .ms-editor-error"), 0);
            (await studio.Page.Locator(".ms-content").InnerTextAsync()).Should().NotContain("changes the document's id");

            // Nothing is saved: back to the editor, and out of it with Cancel.
            await studio.Page.Locator(".ms-write-preview-actions button", new PageLocatorOptions { HasTextString = "Back to the editor" }).ClickAsync();
            await studio.Page.Locator(".ms-editor-toolbar button", new PageLocatorOptions { HasTextString = "Cancel" }).ClickAsync();
            await VisibleAsync(studio.Page.Locator(".ms-doc-edit-btn"));
        });
    }

    [BrowserFact]
    public async Task The_inline_projected_ordersummary_is_refused_as_projection_owned_with_its_note()
    {
        await AdminAsync("fisher-editor-ordersummary", async studio =>
        {
            await OpenAsync(studio, "documents/ordersummary/doc?id=" + OrderSummaryId + "&tenant=acme");
            await ShowsAsync(Content(studio), "is written by a projection from the events it reads: the studio does not edit it.");
            await DisabledAsync(studio.Page.Locator(".ms-doc-edit-btn"));
            await HasCountAsync(studio.Page.Locator(".ms-editor-input"), 0);
        });
    }
}
