using AngleSharp.Dom;

using Bunit;

using Fisher;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Components.Pages.Documents;

namespace DataStudio.Fisher.Tests.Pages;

/// <summary>A Fisher host's Query page is the SQL console and nothing else, so the document pages offer "Open in Query" to who the console admits.</summary>
public sealed class FisherQueryLinkTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public async Task The_document_list_and_the_document_offer_the_console_to_who_may_run_SQL(bool runSql, bool writePolicyRefuses, bool offered)
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await FisherKitPagesContext.Create(
            options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false),
            options =>
            {
                options.Capabilities = new FisherCapabilities { RunSql = runSql };
                options.WriteAuthorizationPolicy = writePolicyRefuses ? "no" : null;
            },
            services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false))).ReadyAsync();

        context.Navigate("studio/fisher/documents/customer");
        IRenderedComponent<Documents> list = context.Render<Documents>(parameters => parameters.Add(x => x.Alias, "customer"));
        list.WaitForAssertion(() => list.Markup.Should().Contain("2 documents"), Wait);

        list.FindAll(".ms-doc-toolbar a").Count(static x => x.TextContent.Trim() == "Open in Query").Should().Be(offered ? 1 : 0);

        context.Navigate("studio/fisher/documents/customer/doc?id=" + file.CustomerId);
        IRenderedComponent<DocumentDetail> detail = context.Render<DocumentDetail>(parameters => parameters.Add(x => x.Alias, "customer"));
        detail.WaitForAssertion(() => detail.FindAll(".ms-doc-detail-actions").Should().NotBeEmpty(), Wait);

        detail.WaitForAssertion(
            () => detail.FindAll(".ms-doc-detail-actions a").Count(static x => x.TextContent.Trim() == "Open in Query").Should().Be(offered ? 1 : 0),
            Wait);
    }

    [Fact]
    public async Task The_console_opens_with_the_statement_of_the_table_or_of_the_one_row_in_its_editor()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();

        await using (IDocumentSession session = file.Store.LightweightSession())
        {
            session.Store(new Part { Id = "o'1", Label = "washer" });
            await session.SaveChangesAsync(Xunit.TestContext.Current.CancellationToken);
        }

        await using FisherComponentContext context = await FisherKitPagesContext.Create(
            options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false),
            options => options.Capabilities = new FisherCapabilities { RunSql = true }).ReadyAsync();

        context.Navigate("studio/fisher/documents/part?search=washer");
        IRenderedComponent<Documents> list = context.Render<Documents>(parameters => parameters.Add(x => x.Alias, "part"));
        list.WaitForAssertion(() => list.Markup.Should().Contain("3 documents"), Wait);

        IElement listLink = list.FindAll(".ms-doc-toolbar a").Single(static x => x.TextContent.Trim() == "Open in Query");
        Sql(listLink).Should().Be("select * from \"main\".\"fi_doc_part\" limit 100");
        listLink.GetAttribute("title").Should().Be("Open the SQL console with a SELECT of this relation written into it");

        context.Navigate("studio/fisher/documents/part/doc?id=" + Uri.EscapeDataString("o'1"));
        IRenderedComponent<DocumentDetail> detail = context.Render<DocumentDetail>(parameters => parameters.Add(x => x.Alias, "part"));
        detail.WaitForAssertion(
            () => detail.FindAll(".ms-doc-detail-actions a").Should().Contain(static x => x.TextContent.Trim() == "Open in Query"),
            Wait);

        IElement rowLink = detail.FindAll(".ms-doc-detail-actions a").Single(static x => x.TextContent.Trim() == "Open in Query");
        Sql(rowLink).Should().Be("select * from \"main\".\"fi_doc_part\"\nwhere \"id\" = 'o''1'");
        rowLink.GetAttribute("title").Should().Be("Open the SQL console with a SELECT of this row written into it");
    }

    private static string Sql(IElement link)
    {
        string href = link.GetAttribute("href") ?? string.Empty;
        href.Should().StartWith("sqlite/query?mode=sql&sql=").And.NotContain("tenant=");

        return Uri.UnescapeDataString(href.Split("sql=")[1].Split('&')[0]);
    }
}
