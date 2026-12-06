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

    private static ServiceProvider Build(TestStoreAuthorizationService policies)
    {
        var users = new TestAuthenticationStateProvider();
        users.SignIn("tester");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMarten(x => x.Connection(Unreachable));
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

        // Twice, so that a warm snapshot cache could not have answered the second: the policy is asked first, each time.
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
}
