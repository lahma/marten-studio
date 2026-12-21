using Marten;

using DataStudio.Marten.Services.Projections;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// Which progression rows are Marten's own bookkeeping, and the leadership interval the daemon card quotes.
/// </summary>
/// <remarks>
/// No database and no daemon. The predicate is a pure function over a string, and the store's polling interval is
/// readable off a store that <c>DocumentStore.For</c> builds without ever opening a connection.
/// </remarks>
public class DaemonFactsTests
{
    // --------------------------------------------------------------------------------------------
    // Bookkeeping rows
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// Every name Marten writes into <c>mt_event_progression</c> that is not a shard.
    /// </summary>
    /// <remarks>
    /// <c>HighWaterMark</c> and <c>HighWaterMark:{tenant}</c> come from <c>ShardName.Identity</c>, which
    /// hard-codes both; <c>HighWaterAllocationFence</c> and <c>HighWaterStuckGap</c> are
    /// <c>HighWaterStatisticsDetector</c>'s two <c>ProgressionName</c> constants. The stuck-gap row
    /// trails the mark by the detection gap <em>by design</em>, so a table sorted by lag descending put
    /// a projection that does not exist at the top of the operations screen.
    /// </remarks>
    [Theory]
    [InlineData("HighWaterMark")]
    [InlineData("HighWaterMark:acme")]
    [InlineData("HighWaterMark:acme_corp")]
    [InlineData("HighWaterAllocationFence")]
    [InlineData("HighWaterStuckGap")]
    [InlineData("SomethingMartenAddsLater")]
    [InlineData("")]
    [InlineData("   ")]
    public void A_progression_name_without_a_shard_key_is_bookkeeping(string progressionName) =>
        ProjectionDataService.IsBookkeepingRow(progressionName).Should().BeTrue();

    /// <summary>
    /// And every shard identity <c>ShardName</c> can compose is not.
    /// </summary>
    /// <remarks>
    /// All three grammars, because the general rule is "a real shard carries a colon" and a version
    /// marker or a tenant slot must not accidentally look like bookkeeping - nor must a projection
    /// somebody called <c>HighWaterMarkAudit</c>, whose shard is <c>HighWaterMarkAudit:All</c> and which
    /// the prefix rule would eat if it were not anchored on the colon.
    /// </remarks>
    [Theory]
    [InlineData("DailySales:All")]
    [InlineData("DailySales:All:acme")]
    [InlineData("DailySales:V2:All")]
    [InlineData("DailySales:V2:All:acme")]
    [InlineData("Name:V2:All")]
    [InlineData("Name:All:tenant")]
    [InlineData("HighWaterMarkAudit:All")]
    public void A_real_shard_identity_is_never_bookkeeping(string shardName) =>
        ProjectionDataService.IsBookkeepingRow(shardName).Should().BeFalse();

    // --------------------------------------------------------------------------------------------
    // Attributing a progression row to a tenant
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// A row belongs to a tenant when its name <em>parses</em> with that tenant, not when it ends in it.
    /// </summary>
    /// <remarks>
    /// The studio's progression read narrows to a tenant with a trailing-substring comparison in SQL,
    /// which is the most a string comparison can do - and <c>ShardName.Identity</c> without a tenant is
    /// <c>{Name}:{ShardKey}</c>, so a projection sliced by a shard key that happens to equal a tenant id
    /// ends in the same suffix. Marten's own per-tenant read settles it by parsing, and so does this:
    /// <c>Foo:acme</c>'s trailing segment is a shard key, <c>Orders:All:acme</c>'s is a tenant. Getting
    /// this wrong reports one tenant's progress as another's, which is the same class of mistake as
    /// reading another tenant's rows.
    /// </remarks>
    [Theory]
    [InlineData("Orders:All:acme", "acme", true)]
    [InlineData("Orders:V2:All:acme", "acme", true)]
    [InlineData("HighWaterMark:acme", "acme", true)]
    [InlineData("Foo:acme", "acme", false)]
    [InlineData("Orders:All:acme", "beta", false)]
    [InlineData("Orders:All", "acme", false)]
    [InlineData("HighWaterAllocationFence", "acme", false)]
    [InlineData("", "acme", false)]
    public void A_progression_row_belongs_to_the_tenant_its_name_parses_with(
        string progressionName, string tenantId, bool expected) =>
        ProjectionDataService.BelongsToTenant(progressionName, tenantId).Should().Be(expected);

    // --------------------------------------------------------------------------------------------
    // The daemon card's control state
    /// <summary>The default is JasperFx's own, so a status nobody enriched still quotes a real number.</summary>
    [Fact]
    public void The_polling_interval_defaults_to_the_documented_five_seconds() =>
        Hosted().LeadershipPollingTime.Should().Be(TimeSpan.FromSeconds(5));

    // --------------------------------------------------------------------------------------------
    // Reading the interval off a real store
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// The route to <c>LeadershipPollingTime</c> is not the one the plan named, so it is proved here
    /// against a real Marten store rather than assumed.
    /// </summary>
    /// <remarks>
    /// <c>DocumentStore.For</c> never opens a connection. <c>IDocumentStore.Options</c> is
    /// <c>IReadOnlyStoreOptions</c>, which has no <c>Projections</c> member at all, and
    /// <c>IReadOnlyDaemonSettings</c> does not surface the interval either - what works is that
    /// <c>Events.Daemon</c> <em>is</em> the store's <c>ProjectionOptions</c>, which derives from
    /// <c>DaemonSettings</c>. <c>MartenApiSurfaceTest</c> pins that identity.
    /// </remarks>
    [Fact]
    public void The_stores_configured_polling_interval_is_what_the_card_quotes()
    {
        using IDocumentStore configured = DocumentStore.For(options =>
        {
            options.Connection(NeverConnected);
            options.Projections.LeadershipPollingTime = 1_000;
        });

        ProjectionDataService.LeadershipPollingMillisecondsOf(configured).Should().Be(1_000);
        ProjectionDataService.LeadershipPollingTimeOf(configured).Should().Be(TimeSpan.FromSeconds(1));

        using IDocumentStore untouched = DocumentStore.For(options => options.Connection(NeverConnected));

        ProjectionDataService.LeadershipPollingMillisecondsOf(untouched)
            .Should().Be(DaemonDefaults.LeadershipPollingMilliseconds);
    }

    private const string NeverConnected =
        "Host=marten-studio-daemon-control-test.invalid;Database=none;Username=none;Password=none";

    private static DaemonStatus Hosted() => new(
        DaemonHostingState.Hosted, true, "Solo", [], false, DateTimeOffset.UnixEpoch,
        "The async daemon is hosted in this process.");
}
