using DataStudio.Database.Services;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Marten.Tests.Services;

/// <summary>
/// Packet 960-H, the rule's consequence for the store list where the list asks the single-scope question: a source that is registered but whose
/// databases cannot be listed is kept apart, "but only for a visitor the policy passes for the source as a whole" - one question about one scope. A source
/// whose policy handler throws has allowed nothing, so it is not even kept apart, while the others are listed, and the fault is written once as 9231.
/// </summary>
/// <remarks>
/// The listing of a source that <em>does</em> list its databases filters them with <c>FilterAsync</c>, which raises to its caller as it always did; that is
/// the listing's behaviour (decision 2), not this one's.
/// </remarks>
public class StudioScopeCatalogPolicyFailureTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_store_that_cannot_list_and_whose_policy_handler_throws_is_not_kept_apart_and_the_others_are_listed_with_one_9231()
    {
        (StoreListings listings, CapturingLoggerProvider logs) = await ListAsync(handlerThrowsFor: "bad");

        listings.Listed.Select(static x => x.Key).Should().Equal("good", "also-good");
        listings.Unlistable.Should().BeEmpty("a store the policy could not answer for is not even kept apart");
        logs.Entries.Where(static x => x.EventId.Id == 9231).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
        logs.Entries.Should().NotContain(static x => x.Message.Contains("SENTINEL", StringComparison.Ordinal));
    }

    /// <summary>The anti-vacuity half: where the handler answers, the same store is kept apart, and nothing is logged as a policy fault.</summary>
    [Fact]
    public async Task The_same_store_with_a_handler_that_answers_is_kept_apart()
    {
        (StoreListings listings, CapturingLoggerProvider logs) = await ListAsync(handlerThrowsFor: null);

        listings.Listed.Select(static x => x.Key).Should().Equal("good", "also-good");
        listings.Unlistable.Select(static x => x.Key).Should().Equal("bad");
        logs.Entries.Should().NotContain(static x => x.EventId.Id == 9231);
    }

    /// <summary>
    /// Cancellation is the caller's, in the catalog's own catches too: a handler's own cancellation or timeout, under a token that is not
    /// cancelled, is a policy that could not answer - event 9221 and no tenant listed.
    /// </summary>
    [Theory]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(TimeoutException))]
    public async Task A_handlers_own_cancellation_under_an_uncancelled_token_is_9221_and_lists_no_tenant(Type thrown)
    {
        (StudioScopeCatalog catalog, CapturingLoggerProvider logs, TestStoreAuthorizationService policies, _) = TenantCatalog();
        policies.Allow(resource => resource.TenantId is null ? true : throw (Exception) Activator.CreateInstance(thrown)!);

        StoreScopeFacts facts = await catalog.DescribeAsync("default", "db-a", Token);

        facts.Tenants.Ids.Should().BeEmpty();
        logs.Entries.Where(static x => x.EventId.Id == 9221).Should().ContainSingle();
    }

    /// <summary>With the caller's own token cancelled the question is abandoned, whatever the handler threw: the cancellation propagates and nothing is logged.</summary>
    [Theory]
    [InlineData(typeof(TaskCanceledException))]
    [InlineData(typeof(ObjectDisposedException))]
    public async Task A_listing_abandoned_by_its_caller_propagates_the_cancellation_and_logs_nothing(Type thrown)
    {
        (StudioScopeCatalog catalog, CapturingLoggerProvider logs, TestStoreAuthorizationService policies, _) = TenantCatalog();
        using CancellationTokenSource caller = new();
        policies.Allow(resource =>
        {
            if (resource.TenantId is null)
            {
                return true;
            }

            caller.Cancel();
            throw (Exception) Activator.CreateInstance(thrown, ["a scoped service of the handler, disposed with the circuit"])!;
        });

        Func<Task> describe = async () => await catalog.DescribeAsync("default", "db-a", caller.Token);

        await describe.Should().ThrowAsync<OperationCanceledException>();
        logs.Entries.Should().NotContain(static x => x.EventId.Id == 9221 || x.EventId.Id == 9219);
    }

    /// <summary>
    /// A source's own timeout while its databases are enumerated, under a token that is not cancelled, is that source's failure - logged, the facts
    /// unavailable - and ends neither the description nor a search for a tenant's database.
    /// </summary>
    [Fact]
    public async Task A_sources_own_timeout_under_an_uncancelled_token_is_its_failure_and_ends_no_search()
    {
        (StudioScopeCatalog catalog, CapturingLoggerProvider logs, _, FakeStudioSourceProvider sources) = TenantCatalog();
        sources.FailingSources.Add("default");
        sources.EnumerationFailure = new TaskCanceledException("the source's own timeout");

        StoreScopeFacts facts = await catalog.DescribeAsync("default", "db-a", Token);
        TenantDatabaseHit? hit = await ((IStudioScopeCatalog) catalog).FindTenantDatabaseAsync("default", ["db-a", "db-b"], "acme", Token);

        facts.Tenants.Ids.Should().BeEmpty();
        hit.Should().BeNull();
        logs.Entries.Should().Contain(static x => x.EventId.Id == 9213 || x.EventId.Id == 9219);
    }

    private static (StudioScopeCatalog Catalog, CapturingLoggerProvider Logs, TestStoreAuthorizationService Policies, FakeStudioSourceProvider Sources) TenantCatalog()
    {
        CapturingLoggerProvider logs = new();
        ILoggerFactory factory = logs.CreateFactory();
        TestAuthenticationStateProvider users = new();
        users.SignIn("tester");
        TestStoreAuthorizationService policies = new();

        StudioAuthorization authorization = MartenSpine.Authorization(
            Options.Create(new MartenOptions { StoreAuthorizationPolicy = "store-policy" }), policies, users, factory, new StudioLogThrottle());
        FakeStudioSourceProvider sources = new FakeStudioSourceProvider().WithSource("default", "db-a", "db-b").WithTenants("default", "db-a", "acme", "globex");

        return (new StudioScopeCatalog(sources, authorization, factory.CreateLogger<StudioScopeCatalog>(), new StudioLogThrottle()), logs, policies, sources);
    }

    private static async Task<(StoreListings Listings, CapturingLoggerProvider Logs)> ListAsync(string? handlerThrowsFor)
    {
        CapturingLoggerProvider logs = new();
        ILoggerFactory factory = logs.CreateFactory();
        TestAuthenticationStateProvider users = new();
        users.SignIn("tester");
        TestStoreAuthorizationService policies = new();
        policies.Allow(resource => resource.StoreName == handlerThrowsFor ? throw new InvalidOperationException("SENTINEL-list-handler-secret") : true);

        StudioAuthorization authorization = MartenSpine.Authorization(
            Options.Create(new MartenOptions { StoreAuthorizationPolicy = "store-policy" }), policies, users, factory, new StudioLogThrottle());
        FakeStudioSourceProvider sources = new FakeStudioSourceProvider().WithSource("good", "db-a").WithSource("bad", "db-b").WithSource("also-good", "db-c");
        sources.FailingSources.Add("bad");
        StudioScopeCatalog catalog = new(sources, authorization, factory.CreateLogger<StudioScopeCatalog>(), new StudioLogThrottle());

        return (await catalog.ListStoresAsync(Token), logs);
    }
}
