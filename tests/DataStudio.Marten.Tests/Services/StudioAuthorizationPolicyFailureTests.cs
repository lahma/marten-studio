using System.Security.Claims;

using DataStudio.Database.Services;
using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Support;
using DataStudio.Services;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Marten.Tests.Services;

/// <summary>
/// Packet 960-H: a source or write policy that cannot answer has allowed nothing. Anything the host supplies that throws while the
/// studio asks about <em>one</em> scope (the authentication state, the authorization service, a handler) is "not authorized", logged as
/// 9231 once per window per cause; a cancellation is not a failure; and a listing (<c>FilterAsync</c>) keeps raising to its caller, which
/// writes 9221 and lists nothing (<c>StudioScopeCatalogTenantFilterTests</c>).
/// </summary>
public class StudioAuthorizationPolicyFailureTests
{
    private const string StorePolicy = "store-policy";
    private const string WritePolicy = "write-policy";
    private const string Secret = "SENTINEL-handler-secret-7f3a";

    private static readonly StudioScope Scope = new("main", "db1", "acme");

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_source_policy_handler_that_throws_is_a_refusal_logged_once_as_9231()
    {
        Harness harness = new(storePolicy: StorePolicy);
        harness.Policies.Allow(static _ => throw new InvalidOperationException(Secret));

        (await harness.Authorization.IsAuthorizedAsync(Scope, capability: null, Token)).Should().BeFalse();

        CapturedLogEntry entry = harness.Logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9231).Which;
        entry.Level.Should().Be(LogLevel.Warning);
        entry.Message.Should().Contain("source policy").And.Contain("source main, database db1");
        entry.Message.Should().NotContain("acme", "a tenant id is visitor-shaped").And.NotContain(Secret, "the exception is attached, never worded");
    }

    [Fact]
    public async Task A_write_policy_handler_that_throws_is_a_refusal_and_says_it_was_the_write_policy()
    {
        Harness harness = new(storePolicy: StorePolicy, writePolicy: WritePolicy);
        harness.Policies.Allow(static _ => throw new InvalidOperationException(Secret));

        (await harness.Authorization.IsAuthorizedAsync(Scope, StudioCapability.EditDocuments, Token)).Should().BeFalse();

        harness.Logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9231).Which.Message
            .Should().Contain("write policy").And.NotContain("EditDocuments");
        harness.Policies.Calls.Should().ContainSingle().Which.Policy.Should().Be(WritePolicy);
    }

    [Fact]
    public async Task The_same_cause_inside_the_window_is_Debug_and_another_cause_is_a_Warning_again()
    {
        Harness harness = new(storePolicy: StorePolicy);
        Exception failure = new InvalidOperationException(Secret);
        harness.Policies.Allow(_ => throw failure);

        (await harness.Authorization.IsAuthorizedAsync(Scope, null, Token)).Should().BeFalse();
        (await harness.Authorization.IsAuthorizedAsync(Scope, null, Token)).Should().BeFalse();

        failure = new TimeoutException(Secret);
        (await harness.Authorization.IsAuthorizedAsync(Scope, null, Token)).Should().BeFalse();

        harness.Logs.Entries.Where(static x => x.EventId.Id == 9231).Select(static x => x.Level)
            .Should().Equal([LogLevel.Warning, LogLevel.Debug, LogLevel.Warning]);

        harness.Time.Advance(StudioLogThrottle.Window + TimeSpan.FromSeconds(1));
        (await harness.Authorization.IsAuthorizedAsync(Scope, null, Token)).Should().BeFalse();
        harness.Logs.Entries.Where(static x => x.EventId.Id == 9231).Last().Level.Should().Be(LogLevel.Warning, "the window passed");
    }

    /// <summary>
    /// The scope is the one the visitor addressed, asked about before any registration is found: what they name is theirs to shape, so it is not in
    /// the throttle's key. A visitor naming 2,000 stores against one failing handler is one Warning, not 2,000.
    /// </summary>
    [Fact]
    public async Task A_visitor_naming_two_thousand_stores_against_one_failing_handler_is_one_Warning()
    {
        Harness harness = new(storePolicy: StorePolicy, writePolicy: WritePolicy);
        Exception failure = new InvalidOperationException(Secret);
        harness.Policies.Allow(_ => throw failure);

        for (int store = 0; store < 2_000; store++)
        {
            (await harness.Authorization.IsAuthorizedAsync(new StudioScope("store-" + store, "db" + store, null), capability: null, Token)).Should().BeFalse();
        }

        List<CapturedLogEntry> entries = [.. harness.Logs.Entries.Where(static x => x.EventId.Id == 9231)];
        entries.Should().HaveCount(2_000, "every refusal is still written, at Debug");
        entries.Where(static x => x.Level == LogLevel.Warning).Should().ContainSingle("one Warning per window per policy and kind of failure");

        failure = new TimeoutException(Secret);
        await harness.Authorization.IsAuthorizedAsync(new StudioScope("store-x", "db-x", null), capability: null, Token);
        harness.Logs.Entries.Where(static x => x.EventId.Id == 9231 && x.Level == LogLevel.Warning).Should().HaveCount(2, "a different kind of failure is another Warning");

        await harness.Authorization.IsAuthorizedAsync(new StudioScope("store-y", "db-y", null), StudioCapability.EditDocuments, Token);
        harness.Logs.Entries.Where(static x => x.EventId.Id == 9231 && x.Level == LogLevel.Warning).Should().HaveCount(3, "the write policy has its own");
        harness.Logs.Entries.Last(static x => x.EventId.Id == 9231).Message.Should().Contain("write policy");
    }

    /// <summary>The store and database the line names are the visitor's spelling, so they reach it escaped and bounded (hard rule 5).</summary>
    [Fact]
    public async Task The_store_and_database_the_line_names_are_escaped_and_bounded()
    {
        Harness harness = new(storePolicy: StorePolicy);
        harness.Policies.Allow(static _ => throw new InvalidOperationException(Secret));

        await harness.Authorization.IsAuthorizedAsync(new StudioScope("a\r\nforged: line" + new string('x', 5_000), "d\nb", null), capability: null, Token);

        string message = harness.Logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9231).Which.Message;
        message.Any(StudioLogValue.IsEscaped).Should().BeFalse("a control character in a name is escaped, so it cannot forge a second line");
        message.Length.Should().BeLessThan(1_000);
    }

    [Fact]
    public async Task An_authentication_state_provider_that_throws_is_a_refusal_too()
    {
        Harness harness = new(storePolicy: StorePolicy, visitor: new ThrowingStateProvider(new InvalidOperationException(Secret)));

        (await harness.Authorization.IsAuthorizedAsync(Scope, null, Token)).Should().BeFalse();

        harness.Logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9231);
        harness.Policies.Calls.Should().BeEmpty("no policy could be asked without a visitor");
    }

    [Fact]
    public async Task An_authorization_service_that_throws_for_a_principal_the_caller_holds_is_a_refusal()
    {
        Harness harness = new(storePolicy: StorePolicy);
        harness.Policies.Allow(static _ => throw new InvalidOperationException(Secret));

        (await harness.Authorization.IsAuthorizedAsync(new ClaimsPrincipal(), Scope, null, Token)).Should().BeFalse();
    }

    /// <summary>When the token is not the caller's, a handler's own cancellation or timeout is a policy that could not answer.</summary>
    [Theory]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(TimeoutException))]
    public async Task A_handlers_own_cancellation_or_timeout_while_the_callers_token_is_not_cancelled_is_a_refusal(Type thrown)
    {
        Harness harness = new(storePolicy: StorePolicy);
        harness.Policies.Allow(_ => throw (Exception) Activator.CreateInstance(thrown)!);

        (await harness.Authorization.IsAuthorizedAsync(Scope, null, Token)).Should().BeFalse();

        harness.Logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9231);
    }

    /// <summary>
    /// When the caller's token is cancelled the question is abandoned, whatever was thrown: a handler's scoped service disposed at circuit teardown is
    /// not a policy failure - no 9231 and no refusal.
    /// </summary>
    [Theory]
    [InlineData(typeof(ObjectDisposedException))]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task A_question_abandoned_by_its_caller_propagates_the_cancellation_whatever_was_thrown(Type thrown)
    {
        Harness harness = new(storePolicy: StorePolicy);
        using CancellationTokenSource caller = new();
        harness.Policies.Allow(_ =>
        {
            caller.Cancel();
            throw (Exception) Activator.CreateInstance(thrown, ["a scoped service of the handler, disposed with the circuit"])!;
        });

        Func<Task> ask = async () => await harness.Authorization.IsAuthorizedAsync(Scope, null, caller.Token);

        await ask.Should().ThrowAsync<OperationCanceledException>();
        harness.Logs.Entries.Should().NotContain(static x => x.EventId.Id == 9231);
    }

    /// <summary>
    /// A listing: an entry whose question throws is not allowed, like a false - dropped, the others listed, 9231 through the same throttle - and a
    /// handler's fault never reaches the caller (a page would put its words, naming a tenant, on screen).
    /// </summary>
    [Fact]
    public async Task A_listing_drops_the_entry_whose_question_throws_and_lists_the_others()
    {
        Harness harness = new(storePolicy: StorePolicy);
        harness.Policies.Allow(static resource => resource.TenantId == "globex" ? throw new KeyNotFoundException("The given key 'globex' was not present in the dictionary: " + Secret) : true);
        StudioScope[] tenants = [Scope with { TenantId = "acme" }, Scope with { TenantId = "globex" }, Scope with { TenantId = "initech" }];

        List<StudioScope> listed = await harness.Authorization.FilterAsync(tenants, static x => x, null, Token);

        listed.Select(static x => x.TenantId).Should().Equal("acme", "initech");
        harness.Logs.Entries.Where(static x => x.EventId.Id == 9231).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
        harness.Logs.Entries.Should().NotContain(static x => x.Message.Contains("globex", StringComparison.Ordinal) || x.Message.Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_listing_with_no_visitor_lists_nothing()
    {
        Harness harness = new(storePolicy: StorePolicy, visitor: new ThrowingStateProvider(new InvalidOperationException(Secret)));

        (await harness.Authorization.FilterAsync([Scope], static x => x, null, Token)).Should().BeEmpty();
        harness.Logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9231);
    }

    [Fact]
    public async Task A_listing_abandoned_by_its_caller_propagates_the_cancellation()
    {
        Harness harness = new(storePolicy: StorePolicy);
        using CancellationTokenSource caller = new();
        harness.Policies.Allow(_ =>
        {
            caller.Cancel();
            throw new ObjectDisposedException("a scoped service of the handler");
        });

        Func<Task> filter = async () => await harness.Authorization.FilterAsync([Scope, Scope], static x => x, null, caller.Token);

        await filter.Should().ThrowAsync<OperationCanceledException>();
        harness.Logs.Entries.Should().NotContain(static x => x.EventId.Id == 9231);
    }

    /// <summary>The raising variant, which only the scope selector's tenant listing calls, keeps today's all-or-nothing behaviour: the fault reaches its caller.</summary>
    [Fact]
    public async Task The_raising_listing_still_raises_to_its_caller_which_alone_decides_what_to_log()
    {
        Harness harness = new(storePolicy: StorePolicy);
        harness.Policies.Allow(static _ => throw new InvalidOperationException(Secret));

        Func<Task> filter = async () => await harness.Authorization.FilterOrThrowAsync([Scope], static x => x, null, Token);

        await filter.Should().ThrowAsync<InvalidOperationException>().WithMessage(Secret);
        harness.Logs.Entries.Should().NotContain(static x => x.EventId.Id == 9231, "9221 is the tenant listing's event, written by the catalog");
    }

    /// <summary>The name an entry is written under is asked for on the refusal path and never throws, whether the provider fails in the call or in its task.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_name_of_a_visitor_the_provider_cannot_name_is_unknown_and_never_an_exception(bool synchronously)
    {
        Harness harness = new(storePolicy: StorePolicy, visitor: new ThrowingStateProvider(new InvalidOperationException(Secret), synchronously));

        (await harness.Authorization.UserNameAsync()).Should().Be("(unknown)");
    }

    /// <summary>The refusal's own entry: the ring entry and 9203 are written, under the name the provider could not give, for a provider that fails either way.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_refusal_is_written_under_unknown_when_the_provider_cannot_name_the_visitor(bool synchronously)
    {
        CapturingLoggerProvider logs = new();
        ThrowingStateProvider visitor = new(new InvalidOperationException(Secret), synchronously);
        StudioActionLogService ring = new();
        StudioState state = new(new FakeStudioScopeCatalog(), Microsoft.Extensions.Logging.Abstractions.NullLogger<StudioState>.Instance);
        StudioActionLog audit = new(
            new StudioActivity(ring, visitor, []),
            logs.CreateFactory().CreateLogger<StudioActionLog>(),
            visitor,
            state,
            MartenDescriptor.Instance,
            MartenSpine.Settings());

        audit.RecordScopeDenied(Scope, StudioPolicyKind.Scope, "ReadDocument", "customer/42");

        ring.GetLatest().Should().ContainSingle().Which.User.Should().Be("(unknown)");
        logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9203).Which.Message.Should().Contain("(unknown)");
    }

    [Fact]
    public async Task With_no_policy_nothing_is_asked_and_everything_passes()
    {
        Harness harness = new(storePolicy: null);
        harness.Policies.Allow(static _ => throw new InvalidOperationException(Secret));

        (await harness.Authorization.IsAuthorizedAsync(Scope, null, Token)).Should().BeTrue();
        harness.Policies.Calls.Should().BeEmpty();
    }

    private sealed class Harness
    {
        public Harness(string? storePolicy, string? writePolicy = null, AuthenticationStateProvider? visitor = null)
        {
            TestAuthenticationStateProvider users = new();
            users.SignIn("tester");

            Time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
            Authorization = MartenSpine.Authorization(
                Options.Create(new MartenOptions { StoreAuthorizationPolicy = storePolicy, WriteAuthorizationPolicy = writePolicy }),
                Policies,
                visitor ?? users,
                Logs.CreateFactory(),
                new StudioLogThrottle(Time));
        }

        public TestStoreAuthorizationService Policies { get; } = new();

        public CapturingLoggerProvider Logs { get; } = new();

        public FakeTimeProvider Time { get; }

        public StudioAuthorization Authorization { get; }
    }

    private sealed class ThrowingStateProvider(Exception failure, bool synchronously = true) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            synchronously ? throw failure : Task.FromException<AuthenticationState>(failure);
    }
}
