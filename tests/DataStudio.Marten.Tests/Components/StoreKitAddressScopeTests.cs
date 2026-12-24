using Bunit;

using JasperFx.Descriptors;

using DataStudio.Marten.Tests.Documents;
using DataStudio.Database.Services;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

using DetailPage = DataStudio.StoreKit.Components.Pages.Documents.DocumentDetail;
using RowPage = DataStudio.Database.Components.Pages.Database.RowDetail;
using ListPage = DataStudio.StoreKit.Components.Pages.Documents.Documents;
using StreamsPage = DataStudio.StoreKit.Components.Pages.Events.Streams;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// The store kit's pages that read their address's scope (<c>PageAddressScope</c>): a database chosen in the header stands although the page's address still names
/// the one before it. A page that applied its address again undid the choice and the shell wrote the undone scope back, so the address went between the two without end.
/// </summary>
public class StoreKitAddressScopeTests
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

    [Theory]
    [InlineData("&tenant=acme", "acme", "acme")]
    [InlineData("&tenant=acme", "globex", "acme")]
    [InlineData("", "acme", null)]
    [InlineData("&tenant=", "acme", null)]
    public async Task An_address_that_names_a_store_and_no_tenant_is_of_all_of_them(string tenant, string before, string? expected)
    {
        using StudioComponentContext context = new();
        await context.ReadyAsync();
        context.Catalog
            .WithStore("default", "Default", databaseIdentities: "localhost.marten")
            .WithTenants("default", new TenantList(["acme", "globex"], IsTruncated: false, TenantListSource.Configured));
        await context.State.RefreshAsync(Token);
        await context.State.SetScopeAsync("default", "localhost.marten", before, Token);
        context.State.ActiveScope!.TenantId.Should().Be(before, "the premise: the tenant of the page the visitor comes back from");

        context.Services.GetRequiredService<NavigationManager>().NavigateTo("studio/marten/events/streams?store=default&db=localhost.marten" + tenant);

        IRenderedComponent<StreamsPage> page = context.Render<StreamsPage>();

        page.WaitForAssertion(() => context.State.ActiveScope!.TenantId.Should().Be(expected));
    }

    /// <summary>The way back keeps the scope of the moment the page was opened, which the header may have left since.</summary>
    [Theory]
    [InlineData("studio/marten/documents/customer/doc?id=7a3f9b2e-5c1d-4e8a-9f60-2b7d4c1e8a35", "marten/documents/customer?q=ada&page=2", ".ms-breadcrumb a:nth-of-type(2)")]
    [InlineData("studio/postgres/database/row?schema=quartz&name=qrtz_triggers&key.trigger_name=a", "postgres/database/object?schema=quartz&name=qrtz_triggers&tab=rows",
        ".ms-db-breadcrumb a:nth-of-type(3)")]
    public async Task The_way_back_of_a_document_and_a_row_goes_to_the_tenant_chosen_in_the_header(string address, string list, string link)
    {
        const string scope = "&store=default&db=localhost.marten";
        using DocumentsComponentContext context = new();
        await context.ReadyAsync();
        context.Catalog
            .WithStore("default", "Default", databaseIdentities: "localhost.marten")
            .WithTenants("default", new TenantList(["acme", "globex"], IsTruncated: false, TenantListSource.Configured));
        await context.State.RefreshAsync(Token);

        context.Navigate(address + scope + "&from=" + Uri.EscapeDataString(list + scope));
        IRenderedComponent<IComponent> page = address.Contains("/doc?", StringComparison.Ordinal)
            ? context.Render<DetailPage>(parameters => parameters.Add(x => x.Alias, "customer"))
            : context.Render<RowPage>();
        page.WaitForAssertion(() => page.Find(link).GetAttribute("href").Should().Be(list + scope, "the premise: the way back is the list's own address"));

        await page.InvokeAsync(() => context.State.SetScopeAsync("default", "localhost.marten", "acme", Token));

        page.WaitForAssertion(() => page.Find(link).GetAttribute("href").Should().Be(list + scope + "&tenant=acme"));
    }

    [Fact]
    public async Task A_page_opened_on_an_entry_that_still_carries_the_shells_mark_applies_its_address()
    {
        using StudioComponentContext context = new();
        await context.ReadyAsync();
        context.Catalog.WithStore("default", "Default", DatabaseCardinality.StaticMultiple, "localhost.marten", "db-b");
        await context.State.RefreshAsync(Token);

        // What Back finds after the shell rewrote the address of a page that applies its own only at its start, and so never took the mark.
        string mark = context.State.MarkAddressWrite();
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(
            "studio/marten/events/streams?store=default&db=db-b",
            new NavigationOptions { HistoryEntryState = mark });

        IRenderedComponent<StreamsPage> page = context.Render<StreamsPage>();

        page.WaitForAssertion(() => context.State.ActiveScope!.DatabaseId.Should().Be("db-b"));
    }
}
