using Fisher;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Live;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// Task g5x5, decision 3: a Fisher store's parked identities are a plain read under the store policy, and the policy is asked on <em>every</em> call - the counts too, which sit behind a snapshot cache. A
/// refusal is a value on the page, in words that say nothing about what is behind it, and nothing is read.
/// </summary>
public class FisherParkedIdentityPolicyTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_store_the_policy_refuses_is_refused_for_the_counts_and_the_list_on_every_call_and_no_file_is_opened()
    {
        using TempFiles files = new();
        using ServiceProvider host = FisherHost.Build(
            options => options.StoreAuthorizationPolicy = "no",
            services =>
            {
                services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false));
                services.AddFisher(o => FisherParkingFile.Configure(o, files.Path, ParkingLayout.Single));
            });
        using IServiceScope scope = host.CreateScope();
        IParkedIdentityDataService service = scope.ServiceProvider.GetRequiredService<IParkedIdentityDataService>();
        StudioScope store = new("default", "store.db", null);

        service.Lists.Should().BeTrue();

        // Twice: the policy is asked on each call.
        for (int i = 0; i < 2; i++)
        {
            ParkedCounts counts = await service.GetCountsAsync(store, Token);

            counts.Error.Should().NotBeNull();
            counts.Error!.Message.Should().Be(FisherWords.EventsNotAuthorized, "the sentence says nothing of what is behind the refusal, and a read that was attempted would have said the file is missing");
            counts.Rows.Should().BeEmpty();
        }

        ParkedIdentityPage page = await service.ListAsync(store, new ParkedIdentityQuery { ProjectionName = "ParkTally" }, Token);

        page.Error.Should().NotBeNull();
        page.Error!.Message.Should().Be(FisherWords.EventsNotAuthorized);
        page.Rows.Should().BeEmpty();
        files.Entries().Should().BeEmpty("no file was opened or created");
    }

    /// <summary>
    /// The policy comes before the snapshot cache, on every call. Proved with a cache that is warm: a pinned tenant on a file whose tenant list is not whole (a source the studio does not list) is not attributable, an answer that needs no
    /// connection and is cached; the policy then turns the visitor away, and the very next call - the same scope, the same cache entry - is refused, not handed the cached answer.
    /// </summary>
    [Fact]
    public async Task A_cached_answer_is_never_handed_to_a_visitor_the_policy_now_refuses()
    {
        using FisherParkingFile file = await FisherParkingFile.CreateAsync(ParkingLayout.UnlistedSource, (FisherStoreFile.Acme, "poison-acme"), (null, "poison-default"));
        bool allowed = true;
        using ServiceProvider host = file.Host(
            options => options.StoreAuthorizationPolicy = "gate",
            services =>
            {
                services.AddAuthorizationBuilder().AddPolicy("gate", policy => policy.RequireAssertion(_ => allowed));
                services.AddSingleton(new StudioSnapshotCache(TimeProvider.System, TimeSpan.FromMinutes(5)));
            });
        using IServiceScope scope = host.CreateScope();
        IParkedIdentityDataService service = scope.ServiceProvider.GetRequiredService<IParkedIdentityDataService>();
        StudioScope pinned = new("default", "*DEFAULT*", "*DEFAULT*");

        ParkedCounts warm = await service.GetCountsAsync(pinned, Token);
        warm.Availability.Should().Be(ParkedAvailability.NotAttributable, "the premise: a connection-free answer, now in the cache");
        warm.Error.Should().BeNull();

        allowed = false;

        ParkedCounts refused = await service.GetCountsAsync(pinned, Token);

        refused.Error.Should().NotBeNull("the cache is read after the policy, never before it");
        refused.Error!.Message.Should().Be(FisherWords.EventsNotAuthorized);
        refused.Availability.Should().NotBe(ParkedAvailability.NotAttributable);
    }
}
