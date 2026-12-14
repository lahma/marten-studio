using Bunit;

using DataStudio.Components.Layout;
using DataStudio.Database.Services;
using DataStudio.Services.Settings;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// #204: Find's Page group offers exactly the entries the rail draws, so an entry the rail draws for some scope states only (Stores: two or more
/// stores; Tenants: a tenant picker) is offered under the same conditions, and with the rail's own links, which carry the scope.
/// </summary>
public class FindPagesRailTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static string[] Labels(StudioComponentContext context) =>
        [.. context.Services.GetRequiredService<StudioRailEntries>().Entries().Select(static x => x.Label)];

    [Fact]
    public async Task Stores_and_Tenants_are_offered_only_when_the_rail_draws_them()
    {
        await using StudioComponentContext one = new();
        one.Catalog.WithStore("default", "Default", databaseIdentities: "localhost.marten");
        await one.State.EnsureInitializedAsync(Token);
        Labels(one).Should().Contain("Overview").And.NotContain(["Stores", "Tenants"]);

        await using StudioComponentContext two = new();
        two.Catalog
            .WithStore("default", "Default", databaseIdentities: "localhost.marten")
            .WithStore("invoicing", "Invoicing", databaseIdentities: "localhost.invoicing")
            .WithTenants("default", new TenantList(["acme"], false, TenantListSource.Configured));
        await two.State.EnsureInitializedAsync(Token);
        Labels(two).Should().Contain(["Stores", "Tenants"]);
    }

    [Fact]
    public async Task The_links_are_the_rails_with_the_scope_in_them_and_the_two_agree_on_every_entry()
    {
        await using StudioComponentContext context = new();
        context.Catalog
            .WithStore("default", "Default", databaseIdentities: "localhost.marten")
            .WithStore("invoicing", "Invoicing", databaseIdentities: "localhost.invoicing");
        await context.State.EnsureInitializedAsync(Token);

        IRenderedComponent<NavMenu> nav = context.Render<NavMenu>();

        context.Services.GetRequiredService<StudioRailEntries>().Entries().Select(static x => x.Href)
            .Should().Equal(nav.FindAll("a.ms-nav-link").Select(static x => x.GetAttribute("href")));
    }

    [Fact]
    public async Task A_page_with_no_rail_entry_is_never_offered()
    {
        await using StudioComponentContext context = new();
        context.Catalog.WithStore("default", "Default", databaseIdentities: "localhost.marten");
        await context.State.EnsureInitializedAsync(Token);

        // The rail's entries are the only source: the stream and document detail pages have no entry, so Find has nothing to offer for them.
        context.Services.GetRequiredService<StudioRailEntries>().Entries()
            .Select(static x => x.Href.Split('?')[0]).Should().NotContain(["marten/stream", "marten/document", "marten/event"]);
    }
}
