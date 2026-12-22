using global::Fisher;

using JasperFx.Events.Projections;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Fisher.Internal.Sql;
using DataStudio.Fisher.Services.Projections;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>The projections' pure parts: which rows are bookkeeping, what the configuration says each row is, and how the page's shard rows are merged. Memory only; no file.</summary>
public class FisherProjectionModelTests
{
    private static ProjectionInfo Async(string name, uint version = 1, params string[] shards) =>
        new(name, ProjectionLifecycle.Async, "Projection", version, name, shards.Length == 0 ? [ShardName.Compose(name, "All", null, version).Identity] : shards);

    private static ProgressionRowClassifier Classifier(IReadOnlyList<ProjectionInfo> projections, params (ShardName Name, bool Gates)[] shards) => FisherProjectionModel.ClassifierFor(projections, shards);

    [Theory]
    [InlineData("HighWaterMark", true)]
    [InlineData("HighWaterMark:acme", true)]
    [InlineData("anything without a colon", true)]
    [InlineData("", true)]
    [InlineData("Booking:All", false)]
    [InlineData("Booking:V2:All", false)]
    public void A_name_without_a_colon_is_the_stores_bookkeeping_and_never_a_shard(string name, bool bookkeeping) =>
        FisherProjectionModel.IsBookkeepingRow(name).Should().Be(bookkeeping);

    [Fact]
    public void A_shard_belongs_to_the_projection_named_before_the_first_colon() =>
        FisherProjectionModel.ProjectionNameOf("Booking:V2:All").Should().Be("Booking");

    [Fact]
    public void The_classifier_tells_a_shard_a_composites_member_and_each_kind_of_orphan_apart()
    {
        ProjectionInfo booking = Async("Booking");
        ProjectionInfo composite = Async("Daily") with { MemberShardNames = ["Member:All"] };
        ProjectionInfo inline = new("Inline", ProjectionLifecycle.Inline, "Projection", 1, "Inline", ["Inline:All"]);
        ProjectionInfo versioned = Async("Versioned", version: 2);
        ProgressionRowClassifier classifier = Classifier([booking, composite, inline, versioned]);

        classifier.Classify("HighWaterMark").Kind.Should().Be(ProgressionRowKind.Bookkeeping);
        classifier.Classify("Booking:All").Should().Be(new ProgressionRowClass(ProgressionRowKind.Shard, "Booking"));
        classifier.Classify("Member:All").Should().Be(new ProgressionRowClass(ProgressionRowKind.CompositeMember, "Daily"));

        classifier.Classify("Ghost:All").Should().Match<ProgressionRowClass>(x => x.Kind == ProgressionRowKind.Orphan && x.Reason == OrphanReason.NoSuchProjection && !x.ReadByDaemon);
        classifier.Classify("Inline:All").Reason.Should().Be(OrphanReason.NotAsync);
        classifier.Classify("Booking:Other").Reason.Should().Be(OrphanReason.ShardNotRegistered);

        // The version bump left the old shard behind.
        ProgressionRowClass old = classifier.Classify("Versioned:All");
        old.Reason.Should().Be(OrphanReason.OtherVersion);
        old.RegisteredVersion.Should().Be(2u);
        old.ReadByDaemon.Should().BeFalse();

        // A tenant's row of a registered shard is an orphan here: Fisher keeps no row per tenant.
        classifier.Classify("Booking:All:acme").Reason.Should().Be(OrphanReason.TenantRowWithoutPartitioning);
    }

    [Fact]
    public void A_prior_version_is_read_by_the_daemon_only_where_the_newer_one_gates_its_side_effects_behind_it()
    {
        ProjectionInfo versioned = Async("Versioned", version: 2);
        ShardName current = ShardName.Compose("Versioned", "All", null, 2);

        Classifier([versioned], (current, true)).Classify("Versioned:All").ReadByDaemon.Should().BeTrue();
        Classifier([versioned], (current, false)).Classify("Versioned:All").ReadByDaemon.Should().BeFalse();
    }

    [Fact]
    public void Each_shard_is_drawn_once_with_the_orphans_carried_apart_and_the_worst_lag_first()
    {
        ProjectionInfo booking = Async("Booking");
        ProjectionInfo daily = Async("Daily") with { MemberShardNames = ["Member:All"] };
        ProjectionInfo inline = new("Inline", ProjectionLifecycle.Inline, "Projection", 1, "Inline", ["Inline:All"]);
        List<ProjectionInfo> projections = [booking, daily, inline];

        ShardState[] stored = [new("Booking:All", 90), new("Member:All", 40), new("Ghost:All", 5)];

        List<ShardProgress> progress = FisherProjectionDataService.MergeProgress(
            projections, stored, new Dictionary<string, ShardState>(), 100, null, Classifier(projections));

        progress.Select(static x => x.ShardName).Should().Equal("Daily:All", "Ghost:All", "Member:All", "Booking:All");

        progress.Single(static x => x.ShardName == "Daily:All").HasProgressRow.Should().BeFalse("a shard that never ran is not a shard at zero");
        progress.Single(static x => x.ShardName == "Member:All").Should().Match<ShardProgress>(x => x.IsCompositeMember && x.ProjectionName == "Daily" && x.IsRegistered);
        progress.Single(static x => x.ShardName == "Ghost:All").Should().Match<ShardProgress>(x => !x.IsRegistered && x.Classification!.Kind == ProgressionRowKind.Orphan);
        progress.Should().NotContain(static x => x.ShardName == "Inline:All", "the async daemon never runs an inline projection");
        FisherProjectionDataService.OrphanRowsOf(progress).Select(static x => x.ShardName).Should().Equal("Ghost:All");
    }

    [Fact]
    public void The_trackers_number_wins_over_the_files_only_when_it_is_ahead()
    {
        ProjectionInfo booking = Async("Booking");

        List<ShardProgress> ahead = FisherProjectionDataService.MergeProgress(
            [booking], [new ShardState("Booking:All", 10)], new Dictionary<string, ShardState> { ["Booking:All"] = new("Booking:All", 15) }, 20, null);
        List<ShardProgress> behind = FisherProjectionDataService.MergeProgress(
            [booking], [new ShardState("Booking:All", 10)], new Dictionary<string, ShardState> { ["Booking:All"] = new("Booking:All", 5) }, 20, null);

        ahead.Single().Should().Match<ShardProgress>(x => x.Sequence == 15 && x.IsLive);
        behind.Single().Should().Match<ShardProgress>(x => x.Sequence == 10 && !x.IsLive);
    }

    [Fact]
    public void A_rows_own_thresholds_colour_it()
    {
        ProjectionInfo booking = Async("Booking");
        FisherProgressionRow row = new("Booking:All", 0, null, null, null, null, null, null, null, null, 5, 50, null, null, null, null);

        ShardProgress shard = FisherProjectionDataService.MergeProgress(
            [booking], [new ShardState("Booking:All", 0)], new Dictionary<string, ShardState>(), 30, new Dictionary<string, FisherProgressionRow> { ["Booking:All"] = row }).Single();

        shard.WarningThreshold.Should().Be(5);
        shard.CriticalThreshold.Should().Be(50);
        shard.Severity.Should().Be(LagSeverity.Warning);
    }

    [Fact]
    public async Task The_registered_projections_and_their_shards_come_from_the_options_with_no_file()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: false);

        IDocumentStore store = host.GetRequiredService<IDocumentStore>();
        List<ProjectionInfo> projections = FisherProjectionModel.RegisteredProjectionsOf(store);

        projections.Should().ContainSingle().Which.Should().Match<ProjectionInfo>(x => x.Name == "Booking" && x.IsAsync && x.ShardNames[0] == FisherProjectionFile.Shard);
        projections[0].ImplementationTypeName.Should().Be("SingleStreamProjection<Booking, String>", "Snapshot<T>() registers a closed generic, and SingleStreamProjection`2 is not a name anybody wrote");
        FisherProjectionModel.FindSource(store, "booking").Should().NotBeNull("a name is found whatever its case");
        FisherProjectionModel.FindSource(store, "Nothing").Should().BeNull();
        FisherProjectionModel.AsyncShardsOf(store).Should().ContainSingle().Which.Name.Identity.Should().Be(FisherProjectionFile.Shard);
    }

    [Fact]
    public async Task The_projections_service_is_registered_by_the_module_and_the_host_builds_with_every_service_validated()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: false);
        using IServiceScope scope = host.CreateScope();

        scope.ServiceProvider.GetRequiredService<IProjectionDataService>().Should().BeOfType<FisherProjectionDataService>();
        host.GetRequiredService<FisherLiveState>().Should().BeSameAs(host.GetRequiredService<FisherLiveState>(), "one subscription serves every circuit");
    }
}
