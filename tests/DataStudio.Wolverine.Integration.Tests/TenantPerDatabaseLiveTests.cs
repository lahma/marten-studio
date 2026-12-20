using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.Hosting;

using Wolverine.Postgresql;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>Host (b): database per tenant, static. The catalog lists the main store and one store per tenant database, each with its tenant ids, and the page counts each database apart.</summary>
public class TenantPerDatabaseLiveTests(WolverineFixture fixture)
{
    [WolverineFact]
    public async Task The_catalog_lists_the_main_store_and_one_store_per_tenant_database_with_its_tenant_ids_and_the_page_counts_each()
    {
        string main = await fixture.CreateDatabaseAsync("wm4_tdb_main", TestContext.Current.CancellationToken);
        string first = await fixture.CreateDatabaseAsync("wm4_tdb_a", TestContext.Current.CancellationToken);
        string second = await fixture.CreateDatabaseAsync("wm4_tdb_b", TestContext.Current.CancellationToken);

        using IHost host = await LiveWolverine.StartAsync(options => options
            .PersistMessagesWithPostgresql(main, "wolverine")
            .RegisterStaticTenants(tenants =>
            {
                tenants.Register("t1", first);
                tenants.Register("t2", second);
            }));

        try
        {
            WolverineStoreList list = LiveWolverine.Stores(host);

            list.Stores.Select(static x => (WolverineDisplay.StoreName(x.Store), x.Kind)).Should().Equal(
                ("wm4_tdb_main/wolverine", WolverineStoreKind.Main),
                ("wm4_tdb_a/wolverine", WolverineStoreKind.TenantDatabase),
                ("wm4_tdb_b/wolverine", WolverineStoreKind.TenantDatabase));
            list.Stores.Select(static x => string.Join(",", x.TenantIds)).Should().Equal(string.Empty, "t1", "t2");
            list.Stores.Select(static x => x.Store).Should().OnlyHaveUniqueItems();

            await LiveWolverine.SeedAsync(list.Stores[1].MessageStore, new SeededCounts(Incoming: 2, Scheduled: 0, Outgoing: 0, Handled: 0, DeadLetters: 1));
            await LiveWolverine.SeedAsync(list.Stores[2].MessageStore, new SeededCounts(Incoming: 0, Scheduled: 4, Outgoing: 0, Handled: 0, DeadLetters: 0));

            using WolverineShellContext context = LiveWolverine.Context(host);
            IRenderedComponent<WolverineHome> page = LiveWolverine.RenderPage(context);

            LiveWolverine.Row(page, 0).Should().Equal("main", "wm4_tdb_main/wolverine", "0", "0", "0", "none", "0", "0");
            LiveWolverine.Row(page, 1).Should().Equal("tenant database", "wm4_tdb_a/wolverine", "2", "0", "0", "none", "1", "0");
            LiveWolverine.Row(page, 2).Should().Equal("tenant database", "wm4_tdb_b/wolverine", "0", "4", "0", "none", "0", "0");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task A_tenant_filter_shows_the_database_that_is_that_tenants_and_a_policy_for_that_tenant_lists_it()
    {
        string main = await fixture.CreateDatabaseAsync("wm4_tdb2_main", TestContext.Current.CancellationToken);
        string first = await fixture.CreateDatabaseAsync("wm4_tdb2_a", TestContext.Current.CancellationToken);
        string second = await fixture.CreateDatabaseAsync("wm4_tdb2_b", TestContext.Current.CancellationToken);

        using IHost host = await LiveWolverine.StartAsync(options => options
            .PersistMessagesWithPostgresql(main, "wolverine")
            .RegisterStaticTenants(tenants =>
            {
                tenants.Register("t1", first);
                tenants.Register("t2", second);
            }));

        try
        {
            WolverineStoreList list = LiveWolverine.Stores(host);
            await LiveWolverine.SeedAsync(list.Stores[1].MessageStore, new SeededCounts(Incoming: 7, Scheduled: 0, Outgoing: 0, Handled: 0, DeadLetters: 0));

            using WolverineShellContext context = LiveWolverine.Context(host, static o => o.StoreAuthorizationPolicy = "stores");
            context.Authorization.Allow(static resource => resource.TenantId == "t1");
            IRenderedComponent<WolverineHome> page = LiveWolverine.RenderPage(context, "studio/wolverine?mtenant=t1");

            page.FindAll("table.ms-table tbody tr").Should().ContainSingle("only the database that holds tenant t1 is listed for a visitor allowed that tenant alone");
            LiveWolverine.Row(page, 0).Should().Equal("tenant database", "wm4_tdb2_a/wolverine", "7", "0", "0", "none", "0", "0");
            page.Markup.Should().NotContain("wm4_tdb2_b").And.NotContain("wm4_tdb2_main");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
