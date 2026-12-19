using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.Hosting;

using Wolverine.Postgresql;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>
/// Host (c): a dynamic tenancy, Wolverine's master-table tenancy in PostgreSQL. A tenant that another node (or an operator) registered after this host started is <b>not</b> listed by the catalog, and no <c>wolverine_*</c>
/// table exists in its database after the module's reads: hard rule 18's "never migrates".
/// </summary>
public class DynamicTenancyLiveTests(WolverineFixture fixture)
{
    [WolverineFact]
    public async Task A_tenant_registered_after_the_host_started_is_neither_listed_nor_migrated_by_any_read_of_the_module()
    {
        string main = await fixture.CreateDatabaseAsync("wm4_dyn_main", TestContext.Current.CancellationToken);
        string known = await fixture.CreateDatabaseAsync("wm4_dyn_known", TestContext.Current.CancellationToken);
        string late = await fixture.CreateDatabaseAsync("wm4_dyn_late", TestContext.Current.CancellationToken);

        using IHost host = await LiveWolverine.StartAsync(options => options
            .PersistMessagesWithPostgresql(main, "wolverine")
            .UseMasterTableTenancy(seed => seed.Register("known", known)));

        try
        {
            WolverineStoreList before = LiveWolverine.Stores(host);

            before.Stores.Select(static x => WolverineDisplay.StoreName(x.Store)).Should().Equal("wm4_dyn_main/wolverine", "wm4_dyn_known/wolverine");
            (await LiveWolverine.WolverineTablesAsync(late)).Should().BeEmpty("nothing has touched the late database yet");

            // Another node registers a tenant: a row in the master table, which this host's Wolverine has not read.
            await WolverineFixture.ExecuteAsync(
                main,
                $"insert into wolverine.wolverine_tenants (tenant_id, connection_string) values ('late', '{late.Replace("'", "''", StringComparison.Ordinal)}')",
                TestContext.Current.CancellationToken);

            using WolverineShellContext context = LiveWolverine.Context(host);
            IRenderedComponent<WolverineHome> page = LiveWolverine.RenderPage(context);
            page.FindAll("table.ms-table tbody tr").Should().HaveCount(2);

            LiveWolverine.Stores(host).Stores.Select(static x => WolverineDisplay.StoreName(x.Store)).Should().Equal(["wm4_dyn_main/wolverine", "wm4_dyn_known/wolverine"], "a tenant Wolverine has not found is not listed");

            // A tenant filter for it, an address that names it and a second render, are reads too.
            LiveWolverine.RenderPage(context, "studio/wolverine?mtenant=late").Dispose();
            LiveWolverine.RenderPage(context, "studio/wolverine").Dispose();

            (await LiveWolverine.WolverineTablesAsync(late)).Should().BeEmpty("a read never migrates: the late tenant's database has no Wolverine table");

            // The positive control: the tenant was discoverable all along, and only the module left it alone. Wolverine's own listing of every store (the call the module may never make) finds it, and migrates it.
            _ = await LiveWolverine.Runtime(host).Stores.FindAllAsync();

            (await LiveWolverine.WolverineTablesAsync(late)).Should().NotBeEmpty("Wolverine's own FindAllAsync found the late tenant and built its message tables, which proves the test could have seen one");
            LiveWolverine.Stores(host).Stores.Select(static x => WolverineDisplay.StoreName(x.Store)).Should().Contain("wm4_dyn_late/wolverine", "once Wolverine itself has found the tenant, the catalog lists it");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
