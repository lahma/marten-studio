using Bunit;

using JasperFx.Descriptors;

using DataStudio.Marten.Tests.Documents;

using Microsoft.AspNetCore.Components;

using DetailPage = DataStudio.StoreKit.Components.Pages.Documents.DocumentDetail;
using ListPage = DataStudio.StoreKit.Components.Pages.Documents.Documents;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// The store kit's pages that read their address's scope (<c>PageAddressScope</c>): a database chosen in the header stands although the page's address still names
/// the one before it. A page that applied its address again undid the choice and the shell wrote the undone scope back, so the address went between the two without end.
/// </summary>
public class DocumentAddressScopeTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("studio/marten/documents/customer")]
    [InlineData("studio/marten/documents/customer/doc?id=7a3f9b2e-5c1d-4e8a-9f60-2b7d4c1e8a35")]
    public async Task A_database_chosen_in_the_header_is_not_undone_by_the_address_the_page_still_has(string address)
    {
        using DocumentsComponentContext context = new();
        await context.ReadyAsync();
        context.Catalog.WithStore("default", "Default", DatabaseCardinality.StaticMultiple, "localhost.marten", "db-b");
        await context.State.RefreshAsync(Token);

        context.Navigate(address + (address.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "store=default&db=localhost.marten");

        IRenderedComponent<IComponent> page = address.Contains("/doc?", StringComparison.Ordinal)
            ? context.Render<DetailPage>(parameters => parameters.Add(x => x.Alias, "customer"))
            : context.Render<ListPage>(parameters => parameters.Add(x => x.Alias, "customer"));
        page.WaitForAssertion(() => context.State.ActiveScope!.DatabaseId.Should().Be("localhost.marten", "the premise: the address's database"));

        await page.InvokeAsync(() => context.State.SetScopeAsync("default", "db-b", null, Token));

        page.WaitForAssertion(() => context.State.ActiveScope!.DatabaseId.Should().Be("db-b"));
    }
}
