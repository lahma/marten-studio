using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine.Postgresql;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>
/// Two tenants on one database (<c>RegisterStaticTenants</c> with the same connection string twice). Wolverine keeps no tenant filter inside one database (D57) and builds one store per tenant id, so the catalog keeps
/// one entry with both ids, and nothing of the database's counts is one tenant's: a visitor allowed either tenant alone does not have the store listed, is let in by an address that names their tenant, and is given
/// the whole-store line in place of counts.
/// </summary>
public class SharedDatabaseLiveTests(WolverineFixture fixture)
{
    private const string WholeStoreLine = "These counts are the whole store's, which its tenants share. Reading them needs access to the whole store and no tenant filter.";

    private async Task<IHost> StartAsync()
    {
        string main = await fixture.CreateDatabaseAsync("wm4_shared_main", TestContext.Current.CancellationToken);
        string shared = await fixture.CreateDatabaseAsync("wm4_shared_db", TestContext.Current.CancellationToken);
        string alone = await fixture.CreateDatabaseAsync("wm4_shared_alone", TestContext.Current.CancellationToken);

        IHost host = await LiveWolverine.StartAsync(options => options
            .PersistMessagesWithPostgresql(main, "wolverine")
            .RegisterStaticTenants(tenants =>
            {
                tenants.Register("t1", shared);
                tenants.Register("t2", shared);
                tenants.Register("t3", alone);
            }));

        // Seeded, so that a count that reached the page would be seen: the shared database holds dead letters of both tenants' (it cannot tell them apart).
        WolverineStoreEntry entry = LiveWolverine.Stores(host).Stores.Single(static x => WolverineDisplay.StoreName(x.Store) == "wm4_shared_db/wolverine");
        await LiveWolverine.SeedAsync(entry.MessageStore, new SeededCounts(Incoming: 11, Scheduled: 0, Outgoing: 0, Handled: 0, DeadLetters: 13));

        return host;
    }

    [WolverineFact]
    public async Task The_catalog_keeps_one_entry_for_the_database_with_both_tenant_ids()
    {
        using IHost host = await StartAsync();

        try
        {
            WolverineStoreList list = LiveWolverine.Stores(host);

            list.Stores.Select(static x => WolverineDisplay.StoreName(x.Store)).Should().Equal("wm4_shared_main/wolverine", "wm4_shared_alone/wolverine", "wm4_shared_db/wolverine");
            WolverineStoreEntry shared = list.Stores[2];
            shared.TenantIds.Should().Equal("t1", "t2");
            shared.ExclusiveTenant.Should().BeNull();
            list.Stores[1].ExclusiveTenant.Should().Be("t3");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task A_visitor_allowed_one_of_the_two_tenants_reaches_the_shared_store_by_address_and_is_given_the_whole_store_line_never_a_count()
    {
        using IHost host = await StartAsync();

        try
        {
            string store = LiveWolverine.Stores(host).Stores.Single(static x => x.TenantIds.Count == 2).Store;

            foreach (string tenant in new[] { "t1", "t2" })
            {
                using WolverineShellContext context = LiveWolverine.Context(host, static o => o.StoreAuthorizationPolicy = "stores");
                context.Authorization.Allow(resource => resource.Store == store && resource.TenantId == tenant);
                WolverineState state = context.Services.GetRequiredService<WolverineState>();

                IRenderedComponent<WolverineHome> page = LiveWolverine.RenderPage(context, "studio/wolverine?mstore=" + Uri.EscapeDataString(store) + "&mtenant=" + tenant);

                state.AvailableStores.Should().BeEmpty(tenant + " alone does not list a store that the other tenant shares");
                state.Status.Should().Be(WolverineScopeStatus.Ready);
                LiveWolverine.Row(page, 0).Should().Equal("tenant database", "wm4_shared_db/wolverine", WholeStoreLine);
                page.Markup.Should().NotContain(">11<").And.NotContain(">13<", "no count of the shared database reaches a visitor of one tenant");
                page.FindAll("table.ms-table tbody tr").Should().ContainSingle();
            }
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task A_visitor_allowed_the_database_that_is_exclusively_one_tenants_reads_it_and_a_tenant_filter_does_not_read_the_shared_one()
    {
        using IHost host = await StartAsync();

        try
        {
            using WolverineShellContext context = LiveWolverine.Context(host);

            IRenderedComponent<WolverineHome> page = LiveWolverine.RenderPage(context, "studio/wolverine?mtenant=t1");

            // The main store holds no tenant id (it may hold any): the whole-store line. The shared one holds t1: the line. The one that is exclusively t3's holds not t1: it is not here.
            page.FindAll("table.ms-table tbody tr").Should().HaveCount(2);
            LiveWolverine.Row(page, 0).Should().Equal("main", "wm4_shared_main/wolverine", WholeStoreLine);
            LiveWolverine.Row(page, 1).Should().Equal("tenant database", "wm4_shared_db/wolverine", WholeStoreLine);
            page.Markup.Should().NotContain(">11<").And.NotContain("wm4_shared_alone");

            IRenderedComponent<WolverineHome> alone = LiveWolverine.RenderPage(context, "studio/wolverine?mtenant=t3");

            alone.FindAll("table.ms-table tbody tr").Should().HaveCount(2);
            LiveWolverine.Row(alone, 1).Should().Equal("tenant database", "wm4_shared_alone/wolverine", "0", "0", "0", "n/a", "0", "0");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
