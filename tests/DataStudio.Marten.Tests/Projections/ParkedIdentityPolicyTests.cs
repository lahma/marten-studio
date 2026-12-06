using DataStudio.Database.Services;
using DataStudio.Marten.Tests.Support;

using Marten;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// Task x6sz, decision 4: the parked identities are a plain read under the store policy, and the policy is asked on <em>every</em> call - the counts too, which sit behind a snapshot cache. A refusal is a value
/// on the page, in words that say nothing about what is behind it, and nothing is read: the host here does not resolve, so a read that was attempted would not have said "Not authorized".
/// </summary>
public class ParkedIdentityPolicyTests
{
    private const string Unreachable = "Host=parked-identity-policy.invalid;Database=none;Username=none;Password=none";

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static ServiceProvider Build(TestStoreAuthorizationService policies, Action<StoreOptions>? store = null)
    {
        var users = new TestAuthenticationStateProvider();
        users.SignIn("tester");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMarten(x => (store ?? (static options => options.Connection(Unreachable)))(x));
        services.AddDataStudio().AddMarten(options => options.StoreAuthorizationPolicy = "store-policy");
        services.AddSingleton<IAuthorizationService>(policies);
        services.AddScoped<AuthenticationStateProvider>(_ => users);

        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task A_store_the_policy_refuses_is_refused_for_the_counts_and_the_list_on_every_call_and_nothing_is_read()
    {
        var policies = new TestStoreAuthorizationService();
        policies.DenyEverything();

        await using ServiceProvider provider = Build(policies);
        using IServiceScope scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IParkedIdentityDataService>();
        var studio = new StudioScope("default", string.Empty, null);

        service.Lists.Should().BeTrue();

        // Twice: the policy is asked on each call. (That a warm cache could not answer a refused visitor is the next test's: with everything denied nothing is ever cached.)
        for (int i = 0; i < 2; i++)
        {
            ParkedCounts counts = await service.GetCountsAsync(studio, Token);

            counts.Error.Should().NotBeNull();
            counts.Error!.Message.Should().Be("Not authorized for this store, database or tenant.");
            counts.Rows.Should().BeEmpty();
        }

        ParkedIdentityPage page = await service.ListAsync(studio, new ParkedIdentityQuery { ProjectionName = "DailySales" }, Token);

        page.Error.Should().NotBeNull();
        page.Error!.Message.Should().Be("Not authorized for this store, database or tenant.");
        page.Rows.Should().BeEmpty();

        policies.Calls.Should().HaveCountGreaterThanOrEqualTo(3, "each of the three calls asked the store policy");
        policies.Calls.Should().OnlyContain(static x => x.Policy == "store-policy" && x.Resource.Capability == null, "a plain read: no capability travels");
    }

    /// <summary>
    /// The policy comes before the snapshot cache, on every call. Proved with a cache that is warm: a pinned tenant on a store whose events are not conjoined and whose one database holds two tenants is
    /// not attributable, an answer that needs no connection and is cached for a second; the policy then turns the visitor away, and the very next call - the same scope, the same cache entry - is refused,
    /// not handed the cached answer.
    /// </summary>
    [Fact]
    public async Task A_cached_answer_is_never_handed_to_a_visitor_the_policy_now_refuses()
    {
        var policies = new TestStoreAuthorizationService();
        policies.Allow(static _ => true);

        await using ServiceProvider provider = Build(
            policies,
            static options => options.MultiTenantedDatabases(tenancy => tenancy.AddMultipleTenantDatabase(Unreachable, "shared").ForTenants("acme", "globex")));
        using IServiceScope scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IParkedIdentityDataService>();
        var pinned = new StudioScope("default", string.Empty, "acme");

        ParkedCounts warm = await service.GetCountsAsync(pinned, Token);
        warm.Availability.Should().Be(ParkedAvailability.NotAttributable, "the premise: a connection-free answer, now in the cache");
        warm.Error.Should().BeNull();

        policies.DenyEverything();

        ParkedCounts refused = await service.GetCountsAsync(pinned, Token);

        refused.Error.Should().NotBeNull("the cache is read after the policy, never before it");
        refused.Error!.Message.Should().Be("Not authorized for this store, database or tenant.");
        refused.Availability.Should().NotBe(ParkedAvailability.NotAttributable);
    }
}
