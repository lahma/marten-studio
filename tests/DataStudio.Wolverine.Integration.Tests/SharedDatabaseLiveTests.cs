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
            LiveWolverine.Row(alone, 1).Should().Equal("tenant database", "wm4_shared_alone/wolverine", "0", "0", "0", "none", "0", "0");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task A_tenant_on_the_main_database_does_not_make_the_main_store_that_tenants_a_visitor_allowed_only_t1_is_listed_nothing_gets_the_whole_store_line_and_opens_only_its_own_dead_letter()
    {
        // GH-5840: a tenant may point at the main database. Wolverine's tenancy builds a store for it with the main store's own Uri, and the main store holds no tenant id.
        string main = await fixture.CreateDatabaseAsync("wm5_main_tenant", TestContext.Current.CancellationToken);

        using IHost host = await LiveWolverine.StartAsync(options => options
            .PersistMessagesWithPostgresql(main, "wolverine")
            .RegisterStaticTenants(tenants => tenants.Register("t1", main)));

        try
        {
            WolverineStoreEntry entry = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            entry.Kind.Should().Be(WolverineStoreKind.Main);
            entry.TenantIds.Should().Equal("t1");
            entry.ExclusiveTenant.Should().BeNull("the main database holds every untenanted message too");

            await LiveWolverine.SeedAsync(entry.MessageStore, new SeededCounts(Incoming: 5, Scheduled: 0, Outgoing: 0, Handled: 0, DeadLetters: 0));
            await LiveWolverine.SeedDeadLetterAsync(entry.MessageStore, "Seeded.Untenanted", new InvalidOperationException("nobody's"));
            Guid mine = await LiveWolverine.SeedDeadLetterAsync(entry.MessageStore, "Seeded.Tenanted", new InvalidOperationException("t1's"), tenant: "t1");

            using WolverineShellContext context = LiveWolverine.Context(host, static o => o.StoreAuthorizationPolicy = "stores");
            context.Authorization.Allow(resource => resource.Store == entry.Store && resource.TenantId == "t1");
            WolverineState state = context.Services.GetRequiredService<WolverineState>();
            string address = "mstore=" + Uri.EscapeDataString(entry.Store) + "&mtenant=t1";

            IRenderedComponent<WolverineHome> counts = LiveWolverine.RenderPage(context, "studio/wolverine?" + address);

            state.AvailableStores.Should().BeEmpty("a visitor allowed only t1 is listed nothing: the main database is not exclusively t1's");
            LiveWolverine.Row(counts, 0).Should().Equal("main", "wm5_main_tenant/wolverine", WholeStoreLine);
            counts.Markup.Should().NotContain(">5<");

            IRenderedComponent<WolverineDeadLetters> queue = LiveWolverine.RenderQueue(context, "?" + address);

            queue.Find("[data-ms-main]").TextContent.Trim().Should().Be("These dead letters are the whole store's, which its tenants share. Reading them needs access to the whole store and no tenant filter.");
            queue.Markup.Should().NotContain("Seeded.");

            LiveWolverine.RenderDeadLetter(context, mine, "&" + address).Find(".ms-page-head nav.ms-breadcrumb").TextContent.Should().Contain("Tenanted");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
