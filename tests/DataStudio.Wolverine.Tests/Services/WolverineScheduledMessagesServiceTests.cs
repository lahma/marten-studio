using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.ScheduledMessageManagement;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The Scheduled messages reads (D57): the query Wolverine is asked (50 a page, the message type and the due time's bounds, never a tenant, a saga id, a group id or message ids), the count of what is due now, the grouped
/// counts, whole-store authorization, and that the module cancels and reschedules nothing (the fake throws on any other member).
/// </summary>
public class WolverineScheduledMessagesServiceTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";

    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private sealed record Rig(WolverineShellContext Context, FakeScheduledMessages Items, WolverineStoreEntry Entry, WolverineScheduledMessagesService Service, FakeDurableStore? Store) : IDisposable
    {
        public void Dispose() => Context.Dispose();
    }

    private static Rig MakeRig(bool durable = false, string[]? tenants = null, MessageStoreRole role = MessageStoreRole.Main, Action<WolverineModuleOptions>? configure = null)
    {
        IMessageStore store = durable ? FakeDurableStore.Make(Main, role, tenants ?? []) : FakeMessageStore.Make(Main, role, tenants ?? []);
        FakeScheduledMessages items = durable ? FakeDurableStore.Of(store).Scheduled : FakeMessageStore.ScheduledOf(store);
        WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            configure,
            services => services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedTimeProvider(Now))));
        WolverineStoreEntry entry = context.Services.GetRequiredService<WolverineStoreCatalog>().Stores().Stores.Should().ContainSingle().Which;

        return new Rig(context, items, entry, context.Services.GetRequiredService<WolverineScheduledMessagesService>(), durable ? FakeDurableStore.Of(store) : null);
    }

    private static WolverineScheduledFilter Filter(string query = "") => WolverineScheduledFilter.FromAddress("https://host/studio/wolverine/scheduled" + query);

    [Fact]
    public void The_query_has_the_page_and_the_due_times_bounds_and_never_a_message_type_a_tenant_a_saga_a_group_or_ids_even_for_an_address_that_names_a_type()
    {
        // An address of an earlier build may still carry type: it is read and ignored (Wolverine applies a message type filter in memory over every row, GH-6191).
        ScheduledMessageQuery query = WolverineScheduledMessagesService.BuildQuery(Filter("?type=Orders.Remind&from=2026-12-01T10:00Z&to=2026-12-02T10:00Z&page=3"));

        (query.PageNumber, query.PageSize, query.ExecutionTimeFrom, query.ExecutionTimeTo).Should().Be(
            (3, 50, new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero)));
        (query.MessageType, query.TenantId, query.SagaId, query.GroupId).Should().Be(((string?) null, (string?) null, (string?) null, (string?) null), "none of the four is sent");
        query.MessageIds.Should().BeEmpty();

        ScheduledMessageQuery plain = WolverineScheduledMessagesService.BuildQuery(Filter());
        (plain.PageNumber, plain.MessageType, plain.ExecutionTimeFrom, plain.ExecutionTimeTo, plain.HasCriteria).Should().Be((1, (string?) null, (DateTimeOffset?) null, (DateTimeOffset?) null, false));
    }

    [Fact]
    public async Task A_page_has_fifty_rows_and_wolverines_exact_total_and_a_row_past_due_is_marked()
    {
        using Rig rig = MakeRig();
        rig.Items.Items.AddRange(Enumerable.Range(0, 120).Select(static i => FakeScheduledMessages.Message(due: Now.AddMinutes(i - 10), tenant: i == 0 ? "*DEFAULT*" : null)));

        WolverineScheduledPage third = (await rig.Service.ListAsync(rig.Entry, Filter("?page=3"), TestContext.Current.CancellationToken)).Value!;

        third.Total.Should().Be(120);
        third.Rows.Should().HaveCount(20);
        third.Rows.Should().OnlyContain(static x => !x.PastDue, "page three holds the ones due later");

        WolverineScheduledPage first = (await rig.Service.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken)).Value!;

        first.Rows.Should().HaveCount(50);
        first.Rows.Take(11).Should().OnlyContain(static x => x.PastDue, "a time at or before now is past due");
        first.Rows[0].TenantId.Should().BeNull("Wolverine's default tenant is none");
        first.Rows[0].Source.Should().Be("store");
        first.ShowsSource.Should().BeFalse("a store's own query answers only the store");
        first.Now.Should().Be(Now);
    }

    [Fact]
    public async Task The_due_count_is_asked_of_a_store_that_implements_the_interface_and_not_otherwise()
    {
        using Rig durable = MakeRig(durable: true);
        durable.Store!.Due.AddRange([FakeDurableStore.Stuck(), FakeDurableStore.Stuck()]);
        durable.Items.Items.Add(FakeScheduledMessages.Message());

        (await durable.Service.ListAsync(durable.Entry, Filter(), TestContext.Current.CancellationToken)).Value!.DueNow.Should().Be(2);
        durable.Store.Calls.Should().ContainSingle().Which.Should().Be(("CountDueScheduledAsync", (DateTimeOffset?) Now, (int?) null));

        using Rig plain = MakeRig();
        plain.Items.Items.Add(FakeScheduledMessages.Message());

        (await plain.Service.ListAsync(plain.Entry, Filter(), TestContext.Current.CancellationToken)).Value!.DueNow.Should().BeNull("not asked, not zero");
    }

    [Fact]
    public async Task The_filters_narrow_what_wolverine_returns_and_grouping_counts_per_message_type_largest_first()
    {
        using Rig rig = MakeRig();
        rig.Items.Items.AddRange([
            FakeScheduledMessages.Message("A.One", Now.AddHours(1)), FakeScheduledMessages.Message("B.Two", Now.AddHours(2)), FakeScheduledMessages.Message("B.Two", Now.AddHours(3)), FakeScheduledMessages.Message("C.Three", Now.AddHours(30))]);

        (await rig.Service.ListAsync(rig.Entry, Filter("?type=B.Two"), TestContext.Current.CancellationToken)).Value!.Total.Should().Be(4, "an old address's type is ignored: Wolverine would apply it in memory over every row");
        rig.Items.Queries.Should().OnlyContain(static x => x.MessageType == null, "no message type reaches Wolverine");
        (await rig.Service.ListAsync(rig.Entry, Filter("?to=2026-12-19T14:30Z"), TestContext.Current.CancellationToken)).Value!.Total.Should().Be(2, "the due time's upper bound, UTC");

        WolverineScheduledGroups groups = (await rig.Service.GroupsAsync(rig.Entry, TestContext.Current.CancellationToken)).Value!;

        groups.Groups.Select(static x => (x.MessageType, x.Count)).Should().Equal(("B.Two", 2), ("A.One", 1), ("C.Three", 1));
    }

    [Fact]
    public async Task A_tenant_only_visitor_of_a_shared_store_reads_nothing_and_a_shared_store_says_every_tenants()
    {
        using Rig shared = MakeRig(tenants: ["t1", "t2"], role: MessageStoreRole.Tenant, configure: static o => o.StoreAuthorizationPolicy = "stores");
        shared.Items.Items.Add(FakeScheduledMessages.Message(tenant: "t2"));
        shared.Context.Authorization.Allow(static resource => resource.TenantId == "t1");

        WolverineDeadLetterListing<WolverineScheduledPage> listing = await shared.Service.ListAsync(shared.Entry, Filter(), TestContext.Current.CancellationToken);
        WolverineDeadLetterListing<WolverineScheduledGroups> groups = await shared.Service.GroupsAsync(shared.Entry, TestContext.Current.CancellationToken);

        (listing.Access, listing.Value, groups.Access, groups.Value).Should().Be((WolverineRowAccess.NeedsWholeStore, (WolverineScheduledPage?) null, WolverineRowAccess.NeedsWholeStore, (WolverineScheduledGroups?) null));
        shared.Items.Queries.Should().BeEmpty();

        shared.Context.Authorization.Allow(static _ => true);
        (await shared.Service.ListAsync(shared.Entry, Filter(), TestContext.Current.CancellationToken)).Value!.ShowsEveryTenant.Should().BeTrue();
    }

    [Fact]
    public async Task A_read_that_runs_out_of_time_is_a_value()
    {
        using Rig rig = MakeRig(configure: static o => o.QueryTimeout = TimeSpan.FromMilliseconds(200));
        rig.Items.Before = static () => new TaskCompletionSource().Task;

        WolverineDeadLetterListing<WolverineScheduledPage> listing = await rig.Service.ListAsync(rig.Entry, Filter(), TestContext.Current.CancellationToken);

        (listing.Value, listing.Failure).Should().Be(((WolverineScheduledPage?) null, (WolverineReadFailure?) WolverineReadFailure.TimedOut));
    }

    [Theory]
    [InlineData("?from=2026-12-01T10:00Z&to=2026-12-02T10:00Z&group=type&page=4", true, 4)]
    [InlineData("?page=0&from=nonsense&type=", false, 1)]
    [InlineData("?type=T&page=2", false, 2)]
    public void An_address_round_trips_a_malformed_value_is_absent_and_an_old_type_is_ignored(string query, bool group, int page)
    {
        WolverineScheduledFilter filter = Filter(query);

        (filter.GroupByType, filter.Page).Should().Be((group, page));
        filter.Href("wolverine/scheduled", null, null).Should().NotContain("type=", "the address never writes a message type");

        WolverineScheduledFilter.FromAddress("https://host/" + filter.Href("wolverine/scheduled", "wolverinedb://postgresql/localhost/app/wolverine", "t1")).Should().Be(filter);
    }
}
