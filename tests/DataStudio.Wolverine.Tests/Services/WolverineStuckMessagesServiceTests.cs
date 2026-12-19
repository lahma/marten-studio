using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine;
using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The Stuck messages reads (D57): what Wolverine is asked (the count first and the first 50 of a finding that has any, the stale-before time from the settings in force, and nothing else of the store: the fake throws on any
/// other member, a claim, a restart or a reassignment among them), a store that answers neither question, whole-store authorization and the failures that are values.
/// </summary>
public class WolverineStuckMessagesServiceTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";

    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private sealed record Rig(WolverineShellContext Context, FakeDurableStore Store, WolverineStoreEntry Entry, WolverineStuckMessagesService Service) : IDisposable
    {
        public void Dispose() => Context.Dispose();
    }

    private static Rig MakeRig(WolverineDurabilitySettings? settings = null, string[]? tenants = null, MessageStoreRole role = MessageStoreRole.Main, Action<WolverineModuleOptions>? configure = null)
    {
        IFakeDurableStore store = FakeDurableStore.Make(Main, role, tenants ?? []);
        WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            configure,
            services =>
            {
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedTimeProvider(Now)));
                services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new FakeDurability(settings ?? new WolverineDurabilitySettings(null, null, true))));
            });
        WolverineStoreEntry entry = context.Services.GetRequiredService<WolverineStoreCatalog>().Stores().Stores.Should().ContainSingle().Which;

        return new Rig(context, FakeDurableStore.Of(store), entry, context.Services.GetRequiredService<WolverineStuckMessagesService>());
    }

    [Fact]
    public async Task A_finding_is_counted_first_and_its_first_fifty_rows_are_read_only_when_it_has_any()
    {
        using Rig rig = MakeRig();
        rig.Store.Incoming.AddRange(Enumerable.Range(0, 60).Select(static _ => FakeDurableStore.Stuck()));
        rig.Store.Due.Add(FakeDurableStore.Stuck(scheduled: Now.AddMinutes(-3)));

        WolverineStuckReport report = await rig.Service.ReadAsync(rig.Entry, TestContext.Current.CancellationToken);

        report.Findings.Select(static x => (x.Kind, x.Supported, x.Count, x.Rows.Count)).Should().Equal(
            (WolverineStuckKind.IncomingNotHandled, true, 60, 50),
            (WolverineStuckKind.OutgoingNotSent, true, 0, 0),
            (WolverineStuckKind.ScheduledPastDue, true, 1, 1));
        rig.Store.Calls.Select(static x => x.Member).Should().BeEquivalentTo(
            ["CountRecoverableIncomingAsync", "LoadRecoverableIncomingAsync", "CountStaleOutgoingAsync", "CountDueScheduledAsync", "LoadDueScheduledAsync"],
            "an empty finding is never listed");
        rig.Store.Calls.Where(static x => x.Limit is not null).Select(static x => x.Limit).Should().OnlyContain(static x => x == 50);
        report.Findings[0].Opens.Should().BeTrue();
        report.Findings[1].Opens.Should().BeFalse("none does not open");
    }

    [Fact]
    public async Task The_stale_before_time_is_now_less_the_stale_time_in_force_and_none_when_none_is_set()
    {
        using Rig rig = MakeRig(new WolverineDurabilitySettings(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(2), true, TimeSpan.FromSeconds(5)));
        rig.Store.Incoming.Add(FakeDurableStore.Stuck());
        rig.Store.Outgoing.Add(FakeDurableStore.Stuck());
        rig.Store.Due.Add(FakeDurableStore.Stuck(scheduled: Now.AddMinutes(-1)));

        await rig.Service.ReadAsync(rig.Entry, TestContext.Current.CancellationToken);

        rig.Store.Calls.Single(static x => x.Member == "CountRecoverableIncomingAsync").Time.Should().Be(Now.AddMinutes(-10));
        rig.Store.Calls.Single(static x => x.Member == "LoadRecoverableIncomingAsync").Time.Should().Be(Now.AddMinutes(-10));
        rig.Store.Calls.Single(static x => x.Member == "CountStaleOutgoingAsync").Time.Should().Be(Now.AddMinutes(-2));
        rig.Store.Calls.Single(static x => x.Member == "LoadStaleOutgoingAsync").Time.Should().Be(Now.AddMinutes(-2));
        rig.Store.Calls.Single(static x => x.Member == "CountDueScheduledAsync").Time.Should().Be(Now.AddSeconds(-5), "a message that fell due within Wolverine's poll interval has not been reached by its poller yet, so it is not stuck");
        rig.Store.Calls.Single(static x => x.Member == "LoadDueScheduledAsync").Time.Should().Be(Now.AddSeconds(-5));

        using Rig unset = MakeRig();
        unset.Store.Incoming.Add(FakeDurableStore.Stuck());
        unset.Store.Outgoing.Add(FakeDurableStore.Stuck());

        await unset.Service.ReadAsync(unset.Entry, TestContext.Current.CancellationToken);

        unset.Store.Calls.Where(static x => x.Member is "CountRecoverableIncomingAsync" or "CountStaleOutgoingAsync").Select(static x => x.Time).Should().OnlyContain(static x => x == null);
        unset.Store.Calls.Where(static x => x.Member is "CountDueScheduledAsync").Select(static x => x.Time).Should().OnlyContain(static x => x == Now, "with no poll interval to read the cut-off is now");
    }

    [Fact]
    public async Task A_row_has_the_facts_of_its_envelope_and_the_default_tenant_is_none()
    {
        using Rig rig = MakeRig();
        Envelope owned = FakeDurableStore.Stuck("Orders.PlaceOrder", new DateTimeOffset(2026, 12, 19, 11, 0, 0, TimeSpan.Zero), owner: 7, attempts: 4, tenant: "*DEFAULT*");
        rig.Store.Incoming.Add(owned);

        WolverineStuckRow row = (await rig.Service.ReadAsync(rig.Entry, TestContext.Current.CancellationToken)).Findings[0].Rows.Should().ContainSingle().Which;

        row.Should().Be(new WolverineStuckRow(owned.Id, "Orders.PlaceOrder", "local://orders/", new DateTimeOffset(2026, 12, 19, 11, 0, 0, TimeSpan.Zero), 7, 4, null));
    }

    [Fact]
    public async Task A_scheduled_row_is_stuck_since_it_was_due()
    {
        using Rig rig = MakeRig();
        rig.Store.Due.Add(FakeDurableStore.Stuck(scheduled: Now.AddHours(-2)));

        WolverineStuckFinding finding = (await rig.Service.ReadAsync(rig.Entry, TestContext.Current.CancellationToken)).Findings[2];

        finding.Rows.Single().Time.Should().Be(Now.AddHours(-2));
    }

    [Fact]
    public async Task A_store_that_answers_neither_question_says_so_and_no_count_is_zero()
    {
        IMessageStore plain = FakeMessageStore.Make(Main);
        using WolverineShellContext context = new(new FakeStoreParts { Main = plain });
        WolverineStoreEntry entry = context.Services.GetRequiredService<WolverineStoreCatalog>().Stores().Stores.Single();

        WolverineStuckReport report = await context.Services.GetRequiredService<WolverineStuckMessagesService>().ReadAsync(entry, TestContext.Current.CancellationToken);

        report.NoSource.Should().BeTrue();
        report.Findings.Should().OnlyContain(static x => !x.Supported && x.Count == null && !x.Opens);
    }

    [Fact]
    public async Task A_tenant_only_visitor_of_a_shared_store_reads_nothing_and_an_exclusive_tenant_database_opens_for_its_tenant()
    {
        using Rig shared = MakeRig(tenants: ["t1", "t2"], role: MessageStoreRole.Tenant, configure: static o => o.StoreAuthorizationPolicy = "stores");
        shared.Store.Incoming.Add(FakeDurableStore.Stuck(tenant: "t2"));
        shared.Context.Authorization.Allow(static resource => resource.TenantId == "t1");

        WolverineStuckReport refused = await shared.Service.ReadAsync(shared.Entry, TestContext.Current.CancellationToken);

        refused.Access.Should().Be(WolverineRowAccess.NeedsWholeStore);
        refused.Findings.Should().BeEmpty();
        shared.Store.Calls.Should().BeEmpty("a store whose rows are every tenant's is read only for a visitor who may read all of it");

        using Rig exclusive = MakeRig(tenants: ["t1"], role: MessageStoreRole.Tenant, configure: static o => o.StoreAuthorizationPolicy = "stores");
        exclusive.Store.Incoming.Add(FakeDurableStore.Stuck());
        exclusive.Context.Authorization.Allow(static resource => resource.TenantId == "t1");

        WolverineStuckReport opened = await exclusive.Service.ReadAsync(exclusive.Entry, TestContext.Current.CancellationToken);

        opened.Access.Should().Be(WolverineRowAccess.Tenant);
        opened.Findings[0].Count.Should().Be(1);
        exclusive.Context.Authorization.Calls.Select(static x => x.Resource.TenantId).Should().Equal([null, "t1"]);
    }

    [Fact]
    public async Task A_shared_store_with_tenant_rows_says_every_tenants()
    {
        using Rig rig = MakeRig(tenants: ["t1", "t2"], role: MessageStoreRole.Tenant);
        rig.Store.Incoming.Add(FakeDurableStore.Stuck(tenant: "t2"));

        (await rig.Service.ReadAsync(rig.Entry, TestContext.Current.CancellationToken)).ShowsEveryTenant.Should().BeTrue();
    }

    [Fact]
    public async Task A_read_that_runs_out_of_time_is_a_value_of_its_finding_and_the_others_still_answer()
    {
        using Rig rig = MakeRig(configure: static o => o.QueryTimeout = TimeSpan.FromMilliseconds(200));
        rig.Store.Outgoing.Add(FakeDurableStore.Stuck());
        rig.Store.Before = static () => new TaskCompletionSource().Task;

        WolverineStuckReport report = await rig.Service.ReadAsync(rig.Entry, TestContext.Current.CancellationToken);

        report.Findings.Should().OnlyContain(static x => x.Failure == WolverineReadFailure.TimedOut && x.Count == null && x.Opens);
    }
}
