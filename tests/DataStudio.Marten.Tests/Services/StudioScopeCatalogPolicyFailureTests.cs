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
