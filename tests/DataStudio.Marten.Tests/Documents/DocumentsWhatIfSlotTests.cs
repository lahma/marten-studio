using Bunit;

using DataStudio.Marten.Services.Documents;
using DataStudio.Marten.Tests.Support;
using DataStudio.Postgres.Services.Query;

namespace DataStudio.Marten.Tests.Documents;

/// <summary>
/// The documents page's "What if?" now that the page is the store kit's: it hosts the module's <c>DocumentsWhatIf</c> slot, which draws the Postgres module's panel over the Marten module's own
/// <see cref="IDocumentWhatIfService" /> - gated by <c>RunLinqQueries</c> in the page, as the page always gated it.
/// </summary>
public class DocumentsWhatIfSlotTests
{
    private static readonly HypotheticalIndex Imagined = new()
    {
        Key = "marten:Name",
        Definition = "create index on \"studio_sample\".\"mt_doc_customer\" ((data ->> 'Name'))",
        Caption = "an index on mt_doc_customer (Name)",
        Origin = HypotheticalIndexOrigin.Marten,
        Table = "mt_doc_customer",
    };

    private static DocumentsComponentContext Context(bool linqMode)
    {
        DocumentsComponentContext context = new();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Page = FakeDocuments.Page() with { WhatIf = [Imagined] };

        if (linqMode)
        {
            context.WithAllCapabilities();
        }

        return context;
    }

    private static IRenderedComponent<DataStudio.StoreKit.Components.Pages.Documents.Documents> Render(DocumentsComponentContext context) =>
        context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>(parameters => parameters.Add(x => x.Alias, "customer"));

    [Fact]
    public void A_list_with_candidates_and_LINQ_mode_on_hosts_the_slot_with_the_candidate_and_the_Marten_note()
    {
        using DocumentsComponentContext context = Context(linqMode: true);

        IRenderedComponent<DataStudio.StoreKit.Components.Pages.Documents.Documents> page = Render(context);

        page.Find(".ms-whatif-caption").TextContent.Should().Be(Imagined.Caption);
        page.Find(".ms-whatif-definition").TextContent.Should().Be(Imagined.Definition);
        page.Find(".ms-whatif-note").TextContent.Should().Contain("Each is the index Marten would create for the advice's line");
    }

    [Fact]
    public void Without_LINQ_mode_the_page_draws_no_what_if()
    {
        using DocumentsComponentContext context = Context(linqMode: false);

        Render(context).FindAll(".ms-whatif").Should().BeEmpty("the plan gate is the page's, asked before the slot is hosted");
    }

    [Fact]
    public void A_list_with_no_candidates_draws_no_what_if()
    {
        using DocumentsComponentContext context = Context(linqMode: true);
        context.Data.Page = FakeDocuments.Page();

        Render(context).FindAll(".ms-whatif").Should().BeEmpty();
    }

    [Fact]
    public async Task Running_a_candidate_asks_the_modules_service_with_the_alias_and_the_request_the_list_was_read_with()
    {
        using DocumentsComponentContext context = Context(linqMode: true);
        IRenderedComponent<DataStudio.StoreKit.Components.Pages.Documents.Documents> page = Render(context);

        await page.InvokeAsync(() => page.Find(".ms-whatif-run").ClickAsync());

        page.WaitForAssertion(() => page.Find(".ms-whatif-reason").TextContent.Should().StartWith("hypopg is not installed"));
        (string alias, DocumentListRequest request, HypotheticalIndex index) = context.Data.WhatIfs.Should().ContainSingle().Subject;
        alias.Should().Be("customer");
        index.Should().Be(Imagined);
        request.Should().BeSameAs(context.Data.Requests[^1], "the what-if plans the statement the list ran, from the same request");
    }
}
