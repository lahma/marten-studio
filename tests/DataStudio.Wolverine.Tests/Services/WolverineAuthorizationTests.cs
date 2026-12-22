using DataStudio.Database.Services;
using DataStudio.Marten.Tests.Support;
using DataStudio.Postgres.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The module's authorization (D5, D57): every question goes through <c>IAuthorizationService</c> with a <c>WolverineStoreResource</c> whose store is the catalog's own address; a read asks the store policy, a write the
/// store policy and then the write policy with the capability named; a policy that cannot answer has allowed nothing, and event 9720 says so once per window.
/// </summary>
public class WolverineAuthorizationTests
{
    private const string A = "wolverinedb://postgresql/localhost/a/wolverine";
    private const string B = "wolverinedb://postgresql/localhost/b/wolverine";

    private sealed class Rig : IDisposable
    {
        public Rig(Action<WolverineModuleOptions>? configure = null, IAuthorizationService? service = null, Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider? visitor = null)
        {
            Options = new WolverineModuleOptions();
            configure?.Invoke(Options);
            Authorization = new RecordingAuthorizationService();
            Clock = new ManualTimeProvider();
            Log = new CapturingLoggerProvider();
            Subject = new WolverineAuthorization(
                Microsoft.Extensions.Options.Options.Create(Options),
                service ?? Authorization,
                visitor ?? new TestAuthenticationStateProvider(),
                Log.CreateFactory().CreateLogger<WolverineAuthorization>(),
                new StudioLogThrottle(Clock));
        }

        public WolverineModuleOptions Options { get; }

        public RecordingAuthorizationService Authorization { get; }

        public ManualTimeProvider Clock { get; }

        public CapturingLoggerProvider Log { get; }

        public WolverineAuthorization Subject { get; }

        public void Dispose() => Log.Dispose();
    }

    private static WolverineStoreEntry Entry(string store, params string[] tenants) =>
        new(store, WolverineStoreKind.Main, tenants, FakeMessageStore.Make(store, MessageStoreRoleOf(tenants.Length), tenants), tenants.Length == 1 ? tenants[0] : null);

    private static MessageStoreRole MessageStoreRoleOf(int tenants) =>
        tenants > 0 ? MessageStoreRole.Tenant : MessageStoreRole.Main;

    [Fact]
    public async Task With_no_policy_configured_nothing_is_asked_and_everything_passes()
    {
        using Rig rig = new();

        rig.Subject.IsEnabled.Should().BeFalse();
        (await rig.Subject.IsAuthorizedAsync(A, null, null, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await rig.Subject.IsAuthorizedAsync(A, "t", WolverineCapability.ReplayDeadLetters, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await rig.Subject.FilterStoresAsync([Entry(A), Entry(B)], TestContext.Current.CancellationToken)).Should().HaveCount(2);
        rig.Authorization.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task A_read_asks_the_store_policy_about_the_whole_store_or_about_the_tenant_and_never_the_write_policy()
    {
        using Rig rig = new(static o => (o.StoreAuthorizationPolicy, o.WriteAuthorizationPolicy) = ("stores", "writes"));

        await rig.Subject.IsAuthorizedAsync(A, null, null, TestContext.Current.CancellationToken);
        await rig.Subject.IsAuthorizedAsync(A, "red", null, TestContext.Current.CancellationToken);

        rig.Authorization.Calls.Should().Equal(
            ("stores", new WolverineStoreResource(A, null, null)),
            ("stores", new WolverineStoreResource(A, "red", null)));
    }

    [Fact]
    public async Task A_write_asks_the_store_policy_with_no_capability_and_then_the_write_policy_with_the_capability_named()
    {
        using Rig rig = new(static o => (o.StoreAuthorizationPolicy, o.WriteAuthorizationPolicy) = ("stores", "writes"));

        (await rig.Subject.IsAuthorizedAsync(A, "red", WolverineCapability.DiscardDeadLetters, TestContext.Current.CancellationToken)).Should().BeTrue();

        rig.Authorization.Calls.Should().Equal(
            ("stores", new WolverineStoreResource(A, "red", null)),
            ("writes", new WolverineStoreResource(A, "red", "DiscardDeadLetters")));
    }

    [Fact]
    public async Task A_write_with_no_write_policy_falls_back_to_the_store_policy_with_the_capability_named()
    {
        using Rig rig = new(static o => o.StoreAuthorizationPolicy = "stores");

        await rig.Subject.IsAuthorizedAsync(A, null, WolverineCapability.ReplayDeadLetters, TestContext.Current.CancellationToken);

        rig.Authorization.Calls.Should().Equal(
            ("stores", new WolverineStoreResource(A, null, null)),
            ("stores", new WolverineStoreResource(A, null, "ReplayDeadLetters")));
        rig.Subject.PolicyFor(WolverineCapability.ReplayDeadLetters).Should().Be("stores");
        rig.Subject.PolicyFor(null).Should().Be("stores");
    }

    [Fact]
    public async Task A_write_the_store_policy_refuses_never_reaches_the_write_policy()
    {
        using Rig rig = new(static o => (o.StoreAuthorizationPolicy, o.WriteAuthorizationPolicy) = ("stores", "writes"));
        rig.Authorization.Allow(static (policy, _) => policy != "stores");

        (await rig.Subject.IsAuthorizedAsync(A, null, WolverineCapability.ReplayDeadLetters, TestContext.Current.CancellationToken)).Should().BeFalse();

        rig.Authorization.Calls.Should().ContainSingle().Which.Policy.Should().Be("stores");
    }

    [Fact]
    public async Task A_write_policy_alone_decides_a_write_and_a_blank_store_policy_asks_nothing_for_a_read()
    {
        using Rig rig = new(static o => (o.StoreAuthorizationPolicy, o.WriteAuthorizationPolicy) = (" ", "writes"));

        (await rig.Subject.IsAuthorizedAsync(A, null, null, TestContext.Current.CancellationToken)).Should().BeTrue();
        rig.Authorization.Calls.Should().BeEmpty("blank means allowed");

        await rig.Subject.IsAuthorizedAsync(A, null, WolverineCapability.DiscardDeadLetters, TestContext.Current.CancellationToken);

        rig.Authorization.Calls.Should().ContainSingle().Which.Should().Be(("writes", new WolverineStoreResource(A, null, "DiscardDeadLetters")));
    }

    [Fact]
    public async Task One_dead_letter_is_asked_with_its_own_tenant_and_one_with_none_with_the_whole_store_and_then_the_tenant_whose_database_it_is()
    {
        using Rig rig = new(static o => o.WriteAuthorizationPolicy = "writes");
        rig.Authorization.Allow(static resource => resource.TenantId == "red");

        (await rig.Subject.MayWriteOneAsync(Entry(A, "red", "blue"), "red", WolverineCapability.ReplayDeadLetters, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await rig.Subject.MayWriteOneAsync(Entry(A, "red", "blue"), "blue", WolverineCapability.ReplayDeadLetters, TestContext.Current.CancellationToken)).Should().BeFalse();
        (await rig.Subject.MayWriteOneAsync(Entry(A, "red", "blue"), null, WolverineCapability.ReplayDeadLetters, TestContext.Current.CancellationToken)).Should().BeFalse("a database two tenants share is nobody's alone");
        rig.Authorization.ClearCalls();

        (await rig.Subject.MayWriteOneAsync(Entry(B, "red"), null, WolverineCapability.DiscardDeadLetters, TestContext.Current.CancellationToken)).Should().BeTrue();

        rig.Authorization.Calls.Should().Equal(
            ("writes", new WolverineStoreResource(B, null, "DiscardDeadLetters")),
            ("writes", new WolverineStoreResource(B, "red", "DiscardDeadLetters")));
    }

    [Fact]
    public async Task Rows_of_a_list_are_asked_with_what_the_visitor_may_read_of_the_store_and_not_at_all_when_that_is_nothing()
    {
        using Rig rig = new(static o => o.WriteAuthorizationPolicy = "writes");
        WolverineStoreEntry entry = Entry(A, "red");

        (await rig.Subject.MayWriteRowsAsync(entry, WolverineRowAccess.NeedsWholeStore, WolverineCapability.ReplayDeadLetters, TestContext.Current.CancellationToken)).Should().BeFalse();
        rig.Authorization.Calls.Should().BeEmpty();

        (await rig.Subject.MayWriteRowsAsync(entry, WolverineRowAccess.Whole, WolverineCapability.ReplayDeadLetters, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await rig.Subject.MayWriteRowsAsync(entry, WolverineRowAccess.Tenant, WolverineCapability.ReplayDeadLetters, TestContext.Current.CancellationToken)).Should().BeTrue();

        rig.Authorization.Calls.Should().Equal(
            ("writes", new WolverineStoreResource(A, null, "ReplayDeadLetters")),
            ("writes", new WolverineStoreResource(A, "red", "ReplayDeadLetters")));
    }

    [Fact]
    public async Task A_handler_that_throws_has_allowed_nothing_and_is_a_warning_once_per_window_per_policy_and_kind()
    {
        ThrowingService service = new(new InvalidOperationException("secret detail"));
        using Rig rig = new(static o => (o.StoreAuthorizationPolicy, o.WriteAuthorizationPolicy) = ("stores", "writes"), service);

        for (int i = 0; i < 3; i++)
        {
            (await rig.Subject.IsAuthorizedAsync(A, null, null, TestContext.Current.CancellationToken)).Should().BeFalse();
        }

        rig.Log.Entries.Select(static x => x.Level).Should().Equal(LogLevel.Warning, LogLevel.Debug, LogLevel.Debug);
        rig.Log.Entries.Should().OnlyContain(static x => x.EventId.Id == 9720);
        rig.Log.Entries[0].Message.Should().Contain("store").And.Contain(A).And.NotContain("secret detail");

        // The other policy, and another kind of failure, are told in their own right.
        await rig.Subject.IsAuthorizedAsync(A, null, WolverineCapability.ReplayDeadLetters, TestContext.Current.CancellationToken);
        rig.Log.Entries.Count(static x => x.Level == LogLevel.Warning).Should().Be(1, "the write was refused by the store policy first, which had already been told");

        rig.Clock.Advance(StudioLogThrottle.Window + TimeSpan.FromSeconds(1));
        await rig.Subject.IsAuthorizedAsync(A, null, null, TestContext.Current.CancellationToken);
        rig.Log.Entries[^1].Level.Should().Be(LogLevel.Warning);
    }

    [Fact]
    public async Task An_authentication_state_that_throws_has_allowed_nothing_and_the_listing_names_no_store()
    {
        using Rig rig = new(static o => o.StoreAuthorizationPolicy = "stores", visitor: new ThrowingVisitor());

        (await rig.Subject.IsAuthorizedAsync(A, null, null, TestContext.Current.CancellationToken)).Should().BeFalse();
        (await rig.Subject.FilterStoresAsync([Entry(A)], TestContext.Current.CancellationToken)).Should().BeEmpty();
        rig.Log.Entries.Should().NotBeEmpty().And.OnlyContain(static x => x.EventId.Id == 9720);
        rig.Authorization.Calls.Should().BeEmpty();
        (await rig.Subject.UserNameAsync()).Should().Be("(unknown)");
    }

    [Fact]
    public async Task The_callers_own_cancellation_propagates_and_is_not_a_refusal()
    {
        using Rig rig = new(static o => o.StoreAuthorizationPolicy = "stores");
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await FluentActions.Awaiting(async () => await rig.Subject.IsAuthorizedAsync(A, null, null, cancelled.Token)).Should().ThrowAsync<OperationCanceledException>();

        // A handler's own cancellation, with the caller's token still live, is a refusal.
        using Rig other = new(static o => o.StoreAuthorizationPolicy = "stores", new ThrowingService(new OperationCanceledException()));

        (await other.Subject.IsAuthorizedAsync(A, null, null, TestContext.Current.CancellationToken)).Should().BeFalse();
        rig.Log.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task A_store_is_listed_when_the_whole_store_is_allowed_or_it_is_exclusively_one_tenants_and_that_tenant_is()
    {
        const string C = "wolverinedb://postgresql/localhost/c/wolverine";
        const string D = "wolverinedb://postgresql/localhost/d/wolverine";
        const string E = "wolverinedb://postgresql/localhost/e/wolverine";

        using Rig rig = new(static o => o.StoreAuthorizationPolicy = "stores");

        // A: the whole store is allowed. B: shared by two tenants, one of which the policy allows. C: exclusively t1's, which the policy allows. D: exclusively t1's, refused. E: no tenant id, and only a tenant is allowed.
        rig.Authorization.Allow(static resource => (resource.Store, resource.TenantId) is (A, null) or (B, "t1") or (C, "t1") or (E, "t1"));

        IReadOnlyList<WolverineStoreEntry> listed = await rig.Subject.FilterStoresAsync(
            [Entry(A), Entry(B, "t0", "t1"), Entry(C, "t1"), Entry(D, "t2"), Entry(E)],
            TestContext.Current.CancellationToken);

        listed.Select(static x => x.Store).Should().Equal(A, C);
        rig.Authorization.Calls.Should().OnlyContain(static x => x.Policy == "stores" && x.Resource.Capability == null);
    }

    [Fact]
    public async Task The_listing_asks_at_most_two_questions_a_store_however_many_tenant_ids_it_holds()
    {
        using Rig rig = new(static o => o.StoreAuthorizationPolicy = "stores");
        rig.Authorization.Allow(static _ => false);

        string[] tenants = [.. Enumerable.Range(0, 500).Select(static i => "tenant" + i)];

        await rig.Subject.FilterStoresAsync([Entry(A, tenants), Entry(B, "only"), Entry("wolverinedb://postgresql/localhost/c/wolverine")], TestContext.Current.CancellationToken);

        rig.Authorization.Calls.GroupBy(static x => x.Resource.Store).Should().OnlyContain(static group => group.Count() <= 2);
        rig.Authorization.Calls.Should().HaveCount(1 + 2 + 1, "the whole store, then the one tenant of a store that is exclusively that tenant's; a shared store has no second question");
        rig.Authorization.Calls.Select(static x => x.Resource.TenantId).Should().Equal([null, null, "only", null]);
    }

    [Fact]
    public async Task A_listing_whose_handler_throws_lists_nothing_and_logs_once()
    {
        using Rig rig = new(static o => o.StoreAuthorizationPolicy = "stores", new ThrowingService(new InvalidOperationException("boom")));

        (await rig.Subject.FilterStoresAsync([Entry(A), Entry(B)], TestContext.Current.CancellationToken)).Should().BeEmpty();

        rig.Log.Entries.Count(static x => x.Level == LogLevel.Warning).Should().Be(1);
        rig.Log.Entries.Count(static x => x.EventId.Id == 9720).Should().Be(2);
    }

    private sealed class ThrowingService(Exception exception) : IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(System.Security.Claims.ClaimsPrincipal user, object? resource, IEnumerable<IAuthorizationRequirement> requirements) => throw exception;

        public Task<AuthorizationResult> AuthorizeAsync(System.Security.Claims.ClaimsPrincipal user, object? resource, string policyName) => throw exception;
    }

    private sealed class ThrowingVisitor : Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider
    {
        public override Task<Microsoft.AspNetCore.Components.Authorization.AuthenticationState> GetAuthenticationStateAsync() => throw new InvalidOperationException("no visitor");
    }
}
