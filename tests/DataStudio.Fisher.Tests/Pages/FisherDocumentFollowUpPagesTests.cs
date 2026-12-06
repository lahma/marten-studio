using AngleSharp.Dom;

using Bunit;

using Microsoft.AspNetCore.Components;

using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Components.Pages.Documents;

namespace DataStudio.Fisher.Tests.Pages;

/// <summary>The documents pages of the browser walk (UI-4, D1 and D4) rendered over real Fisher files, as the circuit renders them.</summary>
public sealed class FisherDocumentFollowUpPagesTests
{
    private static async Task<FisherComponentContext> ContextAsync(FisherStoreFile file, bool tenanted = false, bool withGhost = false) =>
        await FisherKitPagesContext.Create(
            options => FisherStoreFile.Configure(options, file.FilePath, tenanted, withGhost: withGhost),
            options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true, EditDocuments = true }).ReadyAsync();

    private static IRenderedComponent<T> Page<T>(FisherComponentContext context, string address, Action<ComponentParameterCollectionBuilder<T>> parameters)
        where T : IComponent
    {
        context.Navigate(address);

        return context.Render(parameters);
    }

    [Fact]
    public async Task The_recent_page_of_a_conjoined_store_draws_one_id_under_two_tenants_as_two_rows_each_linking_to_its_tenant()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await using FisherComponentContext context = await ContextAsync(file, tenanted: true);

        IRenderedComponent<Documents> page = Page<Documents>(context, "studio/fisher/documents/_recent", parameters => parameters.Add(x => x.Alias, "_recent"));

        // The page used to throw a duplicate-key exception here, which is a 500 in the circuit.
        page.WaitForAssertion(() => page.FindAll(".ms-doc-table tbody a.ms-doc-id").Should().NotBeEmpty());

        string[] shared = [.. page.FindAll(".ms-doc-table tbody a.ms-doc-id").Select(static x => x.GetAttribute("href")!).Where(static x => x.Contains("id=inv-1", StringComparison.Ordinal))];

        shared.Should().HaveCount(2);
        shared.Should().ContainSingle(static x => x.Contains("tenant=acme", StringComparison.Ordinal));
        shared.Should().ContainSingle(static x => x.Contains("tenant=globex", StringComparison.Ordinal));
        page.Markup.Should().NotContain("ms-error");
    }

    [Fact]
    public async Task The_collection_page_the_filter_help_and_the_document_page_say_SQLite_and_never_jsonb_or_an_index_it_does_not_have()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        IRenderedComponent<Documents> list = Page<Documents>(context, "studio/fisher/documents/customer", parameters => parameters.Add(x => x.Alias, "customer"));

        list.WaitForAssertion(() => list.Markup.Should().Contain("2 documents"));
        list.Markup.Should().NotContainEquivalentOf("jsonb").And.NotContain("GIN index").And.NotContain("@&gt;");

        IRenderedComponent<DocumentDetail> detail = Page<DocumentDetail>(
            context,
            "studio/fisher/documents/customer/doc?id=" + file.CustomerId,
            parameters => parameters.Add(x => x.Alias, "customer"));

        detail.WaitForAssertion(() => detail.Markup.Should().Contain("fi_doc_customer"));

        // The customer's id is a Guid in the type, and TEXT in the table: the panel says what the table has.
        IElement idColumn = detail.FindAll(".ms-kv-row").Single(static x => x.QuerySelector(".ms-kv-key")?.TextContent == "id column");

        idColumn.QuerySelector(".ms-kv-value")!.TextContent.Trim().Should().Be("text");
        detail.Markup.Should().NotContainEquivalentOf("jsonb");
    }

    [Fact]
    public async Task A_collection_whose_table_does_not_exist_yet_is_drawn_as_a_neutral_notice_with_no_retry_and_no_error()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file, withGhost: true);

        IRenderedComponent<Documents> list = Page<Documents>(context, "studio/fisher/documents/ghost", parameters => parameters.Add(x => x.Alias, "ghost"));

        list.WaitForAssertion(() => list.Find(".ms-doc-not-created").TextContent.Should().Contain("no table in this database yet"));
        list.Find(".ms-doc-not-created").GetAttribute("role").Should().Be("status");
        list.Find(".ms-doc-not-created").ClassList.Should().Contain("ms-alert-info");
        list.FindAll(".ms-error-alert, [role=alert]").Should().BeEmpty("it is expected, not a failure");
        list.Markup.Should().NotContain("ms-error").And.NotContain("Retry");
        list.FindAll(".ms-doc-table").Should().BeEmpty("there are no rows to draw, and no row-only actions");
        list.FindAll(".ms-doc-toolbar #ms-doc-search-input").Should().ContainSingle("the toolbar and the search box are drawn as for a collection with no rows");

        IRenderedComponent<DocumentDetail> detail = Page<DocumentDetail>(
            context,
            "studio/fisher/documents/ghost/doc?id=" + Guid.NewGuid(),
            parameters => parameters.Add(x => x.Alias, "ghost"));

        detail.WaitForAssertion(() => detail.Find(".ms-doc-not-created").TextContent.Should().Contain("no table in this database yet"));
        detail.Find(".ms-doc-not-created").GetAttribute("role").Should().Be("status");
        detail.FindAll(".ms-error-alert, [role=alert]").Should().BeEmpty();
        detail.Markup.Should().NotContain("Retry");

        // The way back is the collection's own page, with the scope, as the breadcrumb's is.
        string back = detail.Find(".ms-empty a.ms-btn").GetAttribute("href")!;

        back.Should().Contain("documents/ghost");
        back.Should().Be(detail.FindAll(".ms-breadcrumb a")[1].GetAttribute("href"));
    }
}
