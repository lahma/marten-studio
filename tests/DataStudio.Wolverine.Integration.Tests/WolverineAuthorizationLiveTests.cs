using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Wolverine.Postgresql;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>
/// The module's authorization (D5, D57) over a real Wolverine, through the studio's own services and not by calling Wolverine: the store policy decides which stores are listed, a policy that allows one tenant lists
/// the store that holds the tenant and lets an address that names it in, and a policy whose handler throws lists nothing and says so once.
/// </summary>
public class WolverineAuthorizationLiveTests(WolverineFixture fixture)
{
    private const string Main = "wm4_auth_main";
    private const string First = "wm4_auth_a";
    private const string Second = "wm4_auth_b";

    private async Task<IHost> StartAsync()
    {
        string main = await fixture.CreateDatabaseAsync(Main, TestContext.Current.CancellationToken);
        string first = await fixture.CreateDatabaseAsync(First, TestContext.Current.CancellationToken);
        string second = await fixture.CreateDatabaseAsync(Second, TestContext.Current.CancellationToken);

        return await LiveWolverine.StartAsync(options => options
            .PersistMessagesWithPostgresql(main, "wolverine")
            .RegisterStaticTenants(tenants =>
            {
                tenants.Register("t1", first);
                tenants.Register("t2", second);
            }));
    }

    private static string[] Names(IEnumerable<WolverineStoreEntry> stores) => [.. stores.Select(static x => WolverineDisplay.StoreName(x.Store))];

    [WolverineFact]
    public async Task A_store_policy_that_allows_one_store_lists_only_it_and_reads_only_it()
    {
        using IHost host = await StartAsync();

        try
        {
            using WolverineShellContext context = LiveWolverine.Context(host, static o => o.StoreAuthorizationPolicy = "stores");
            context.Authorization.Allow(static resource => resource.Store.EndsWith("/wm4_auth_a/wolverine", StringComparison.Ordinal));
            WolverineState state = context.Services.GetRequiredService<WolverineState>();

            await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

            Names(state.AvailableStores).Should().Equal("wm4_auth_a/wolverine");
            state.ActiveStore.Should().NotBeNull();

            IRenderedComponent<WolverineHome> page = LiveWolverine.RenderPage(context);

            page.FindAll("table.ms-table tbody tr").Should().ContainSingle();
            page.Markup.Should().NotContain("wm4_auth_b").And.NotContain("wm4_auth_main");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task A_policy_that_allows_one_tenant_lists_reads_and_lets_in_the_database_that_is_exclusively_that_tenants_and_no_other()
    {
        using IHost host = await StartAsync();

        try
        {
            using WolverineShellContext context = LiveWolverine.Context(host, static o => o.StoreAuthorizationPolicy = "stores");
            context.Authorization.Allow(static resource => resource.Store.EndsWith("/wm4_auth_a/wolverine", StringComparison.Ordinal) && resource.TenantId == "t1");
            WolverineState state = context.Services.GetRequiredService<WolverineState>();
            string store = LiveWolverine.Stores(host).Stores.Single(static x => x.TenantIds.Contains("t1")).Store;

            context.Navigate("studio/wolverine?mstore=" + Uri.EscapeDataString(store) + "&mtenant=t1");
            await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

            Names(state.AvailableStores).Should().Equal("wm4_auth_a/wolverine");
            state.Status.Should().Be(WolverineScopeStatus.Ready);
            state.Tenant.Should().Be("t1");

            // The database is exclusively t1's, so its counts are t1's: the tenant's own view shows them, and so does the page with no filter; nothing else is named.
            IRenderedComponent<WolverineHome> filtered = LiveWolverine.RenderPage(context, "studio/wolverine?mstore=" + Uri.EscapeDataString(store) + "&mtenant=t1");
            LiveWolverine.Row(filtered, 0).Should().StartWith("tenant database", "wm4_auth_a/wolverine");

            using WolverineShellContext whole = LiveWolverine.Context(host, static o => o.StoreAuthorizationPolicy = "stores");
            whole.Authorization.Allow(static resource => resource.Store.EndsWith("/wm4_auth_a/wolverine", StringComparison.Ordinal) && resource.TenantId == "t1");
            IRenderedComponent<WolverineHome> page = LiveWolverine.RenderPage(whole);

            page.FindAll("table.ms-table tbody tr").Should().ContainSingle();
            LiveWolverine.Row(page, 0).Should().Equal("tenant database", "wm4_auth_a/wolverine", "0", "0", "0", "n/a", "0", "0");
            page.Markup.Should().NotContain("t2").And.NotContain("wm4_auth_b").And.NotContain("wm4_auth_main");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task A_policy_whose_handler_throws_lists_nothing_and_is_logged_once()
    {
        using IHost host = await StartAsync();

        try
        {
            using WolverineShellContext context = LiveWolverine.Context(host, static o => o.StoreAuthorizationPolicy = "stores");
            context.Authorization.Allow(static _ => throw new InvalidOperationException("the host's handler is broken"));
            WolverineState state = context.Services.GetRequiredService<WolverineState>();

            await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);
            await state.ReloadAsync(cancellationToken: TestContext.Current.CancellationToken);

            state.AvailableStores.Should().BeEmpty();
            state.Status.Should().Be(WolverineScopeStatus.NoStoreYouMaySee);
            context.Log.Entries.Where(static x => x.EventId.Id == 9720 && x.Level == LogLevel.Warning).Should().ContainSingle("once per window per policy and kind of failure");
            context.Log.Entries.Where(static x => x.EventId.Id == 9720).Should().HaveCountGreaterThan(1).And.OnlyContain(static x => !x.Message.Contains("broken", StringComparison.Ordinal));
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
