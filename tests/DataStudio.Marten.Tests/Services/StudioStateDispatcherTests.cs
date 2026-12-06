using DataStudio.Marten.Tests.Conventions;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging.Abstractions;

using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Services;

/// <summary>
/// Task 85p5: every handler of <see cref="StudioState.ScopeChanged" /> and <see cref="StudioState.LinkScopeChanged" /> runs on the circuit's dispatcher,
/// whatever thread the scope's reads completed on. The handlers are component code (a page reloads, draws "Loading..." and asks for a render
/// before it awaits anything), and Blazor refuses a render from any other thread: a handler that ran on a thread-pool thread threw, the state
/// logged "A Data Studio page failed to handle a scope change", and the page stayed on "Loading..." for good.
/// </summary>
/// <remarks>
/// The catalog here answers on a thread-pool thread, as a real store read does; the circuit is Blazor's own dispatcher
/// (<see cref="Dispatcher.CreateDefault" />), which every component of a circuit runs on. <see cref="FakeStudioScopeCatalog" /> alone completes on
/// the caller's thread, which is why no page test saw it.
/// </remarks>
public class StudioStateDispatcherTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static TenantList Lists(params string[] ids) => new(ids, IsTruncated: false, TenantListSource.Descriptor);

    [Fact]
    public async Task A_tenant_switch_whose_reads_complete_off_the_dispatcher_tells_every_handler_on_the_dispatcher()
    {
        Dispatcher dispatcher = Dispatcher.CreateDefault();
        StudioState state = await OnAcmeAsync(dispatcher);
        List<bool> scopeHandlers = [];
        List<bool> linkHandlers = [];
        state.ScopeChanged += () =>
        {
            scopeHandlers.Add(dispatcher.CheckAccess());
            return Task.CompletedTask;
        };
        state.LinkScopeChanged += () => linkHandlers.Add(dispatcher.CheckAccess());

        // The tenant names no database, so the state searches the store's databases for it: reads that complete on another thread.
        await dispatcher.InvokeAsync(() => state.SetScopeAsync("s", null, "globex", Token));

        state.ActiveScope.Should().Be(new StudioScope("s", "db_b", "globex"), "the premise: the tenant was found in another database");
        scopeHandlers.Should().ContainSingle().Which.Should().BeTrue("a page's handler draws before it awaits, which Blazor allows only on the dispatcher");
        linkHandlers.Should().NotBeEmpty().And.OnlyContain(static x => x, "the rail's handler asks for a render the moment the links move");
    }

    [Fact]
    public async Task A_handler_after_one_that_awaited_off_the_dispatcher_still_runs_on_the_dispatcher()
    {
        Dispatcher dispatcher = Dispatcher.CreateDefault();
        StudioState state = await OnAcmeAsync(dispatcher);
        bool? second = null;

        // The first page reloads through a read that completes on another thread, as every page's reload does.
        state.ScopeChanged += static () => Task.Run(static () => { });
        state.ScopeChanged += () =>
        {
            second = dispatcher.CheckAccess();
            return Task.CompletedTask;
        };

        await dispatcher.InvokeAsync(() => state.SetScopeAsync("t", null, null, Token));

        state.ActiveScope.Should().Be(new StudioScope("t", "db_t1", null), "the premise: the store changed, so the scope moved");
        second.Should().BeTrue("the walk over the handlers resumes on the dispatcher after each one, not on the thread the last one finished on");
    }

    [Fact]
    public async Task A_refresh_of_the_listings_tells_every_handler_on_the_dispatcher()
    {
        Dispatcher dispatcher = Dispatcher.CreateDefault();
        StudioState state = await OnAcmeAsync(dispatcher);
        List<bool> handlers = [];
        state.ScopeChanged += () =>
        {
            handlers.Add(dispatcher.CheckAccess());
            return Task.CompletedTask;
        };

        await dispatcher.InvokeAsync(() => state.RefreshScopeListingsAsync(Token));

        handlers.Should().ContainSingle().Which.Should().BeTrue();
    }

    /// <summary>
    /// The rule behind the three tests above, at its source: the state keeps the caller's context on every await, so what follows an await - a
    /// field it changes, an event it raises - runs on the dispatcher its caller, a component, is on (docs/maintainers/ui.md, "Circuit state stays
    /// on the dispatcher").
    /// </summary>
    [Fact]
    public void The_state_never_lets_go_of_its_callers_context()
    {
        // The code alone: the class's remarks name the call they rule out.
        string code = SourceScanner.StripCommentsAndStrings(File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio.Database", "Services", "StudioState.cs")));

        code.Should().Contain("await ", "the premise: the scan reads code").And
            .NotContain("ConfigureAwait(false)", "a continuation on a thread-pool thread raises the scope's events off the circuit's dispatcher");
    }

    /// <summary>Store "s" of three databases, each with a tenant of its own, and store "t" of two; the circuit on the first of "s", all tenants.</summary>
    private static async Task<StudioState> OnAcmeAsync(Dispatcher dispatcher)
    {
        FakeStudioScopeCatalog catalog = new FakeStudioScopeCatalog()
            .WithStore("s", "Store S", databaseIdentities: ["db_a", "db_b", "db_c"])
            .WithDatabaseTenants("s", "db_a", Lists("acme"))
            .WithDatabaseTenants("s", "db_b", Lists("globex"))
            .WithDatabaseTenants("s", "db_c", Lists("initech"))
            .WithStore("t", "Store T", databaseIdentities: ["db_t1", "db_t2"])
            .WithDatabaseTenants("t", "db_t1", Lists("initech"))
            .WithDatabaseTenants("t", "db_t2", Lists("umbrella"));

        StudioState state = new(new OffTheDispatcherCatalog(catalog), NullLogger<StudioState>.Instance);
        await dispatcher.InvokeAsync(() => state.EnsureInitializedAsync(Token));
        state.ActiveScope.Should().Be(new StudioScope("s", "db_a", null), "the premise: the circuit is on the first database, all tenants");

        return state;
    }

    /// <summary>The fake catalog's answers, each completed on a thread-pool thread, as a read of a real store completes.</summary>
    private sealed class OffTheDispatcherCatalog(FakeStudioScopeCatalog inner) : IStudioScopeCatalog
    {
        public Task<StoreListings> ListStoresAsync(CancellationToken cancellationToken = default) =>
            Task.Run(() => inner.ListStoresAsync(cancellationToken), cancellationToken);

        public Task<IReadOnlyList<DatabaseListing>> ListDatabasesAsync(string storeKey, CancellationToken cancellationToken = default) =>
            Task.Run(() => inner.ListDatabasesAsync(storeKey, cancellationToken), cancellationToken);

        public Task<StoreDatabaseListing> TryListDatabasesAsync(string storeKey, CancellationToken cancellationToken = default) =>
            Task.Run(() => inner.TryListDatabasesAsync(storeKey, cancellationToken), cancellationToken);

        public Task<StoreScopeFacts> DescribeAsync(string storeKey, string databaseId, CancellationToken cancellationToken = default) =>
            Task.Run(() => inner.DescribeAsync(storeKey, databaseId, cancellationToken), cancellationToken);

        public Task<DeclaredTenantPlacement> PlaceDeclaredTenantAsync(
            string storeKey,
            IReadOnlyList<string> databaseIds,
            string tenantId,
            CancellationToken cancellationToken = default) =>
            Task.Run(() => inner.PlaceDeclaredTenantAsync(storeKey, databaseIds, tenantId, cancellationToken), cancellationToken);

        public void Invalidate() => inner.Invalidate();
    }
}
