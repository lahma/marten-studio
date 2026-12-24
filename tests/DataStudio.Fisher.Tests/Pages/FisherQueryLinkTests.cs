using Bunit;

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
}
