using Fisher;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Projections;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The projections' service on real Fisher files: what the page reads with and without the application's own daemon (numbers real, the card honest about where the daemon is), what the
/// dead letters' rewind dialog reads, and the orphaned rows it lists. No Docker.
/// </summary>
public class FisherProjectionDataServiceTests
{
    private static readonly StudioScope Scope = new("default", "store.db", null);

    private static IProjectionDataService ServiceOf(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<IProjectionDataService>();

    /// <summary>A host as an application builds it: the kit's singletons the service takes are the module's own registration's.</summary>
    private static ServiceProvider BuildHost(Action<FisherOptions>? options, Action<IServiceCollection> register) =>
        FisherHost.Build(options, register);

    private static void Everything(FisherOptions options) => options.Capabilities = FisherCapabilities.All();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ---- reading, with no daemon ----

    [Fact]
    public async Task With_no_coordinator_the_numbers_are_read_from_the_file_and_the_card_says_the_daemon_is_not_here()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync(events: 3);
        using ServiceProvider host = file.Host(daemon: false);
        using IServiceScope scope = host.CreateScope();

        ProjectionsView view = await ServiceOf(scope).GetProjectionsAsync(Scope, Token);

        view.HasEventStore.Should().BeTrue();
        view.HighWaterMark.Should().Be(3, "the events table's last sequence, which every lag is measured against");
        view.Projections.Should().ContainSingle().Which.Should().Match<ProjectionInfo>(x => x.Name == "Booking" && x.IsAsync && x.ShardNames.Count == 1 && x.ShardNames[0] == FisherProjectionFile.Shard);

        ShardProgress shard = view.Progress.Should().ContainSingle().Subject;
        shard.ShardName.Should().Be(FisherProjectionFile.Shard);
        shard.HasProgressRow.Should().BeFalse("a shard that never ran has no row, which is not the same as one at zero");
        shard.Sequence.Should().Be(0);
        shard.Lag.Should().Be(3);

        view.Daemon.Hosting.Should().Be(DaemonHostingState.NotHostedInThisProcess);
        view.Daemon.Explanation.Should().Be(FisherWords.DaemonNoCoordinator("default"));
        view.Daemon.IsHostedHere.Should().BeFalse();
        view.Orphans.Count.Should().Be(0);
    }

    [Fact]
    public async Task A_coordinator_that_has_not_started_has_no_daemon_for_the_file_and_the_card_says_so()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: true);
        using IServiceScope scope = host.CreateScope();

        ProjectionsView view = await ServiceOf(scope).GetProjectionsAsync(Scope, Token);

        view.Daemon.Hosting.Should().Be(DaemonHostingState.NotHostedInThisProcess);
        view.Daemon.Explanation.Should().Be(FisherWords.DaemonNoneForFile(view.DatabaseId!, "default"));
        view.Daemon.Explanation.Should().NotContain(file.Folder, "a path is never said");
    }

    [Fact]
    public async Task A_read_leaves_the_file_as_it_found_it()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: false);
        using IServiceScope scope = host.CreateScope();
        FisherFileProof before = FisherFileProof.Of(file.Folder);

        _ = await ServiceOf(scope).GetProjectionsAsync(Scope, Token);
        _ = await ServiceOf(scope).GetSummaryAsync(Scope, Token);
        _ = await ServiceOf(scope).DescribeRebuildAsync(Scope, "Booking", Token);
        _ = await ServiceOf(scope).ExplainHighWaterAsync(Scope, Token);

        FisherFileProof.AssertOnlyReadSidecarsAdded(before, FisherFileProof.Of(file.Folder));
    }

    [Fact]
    public async Task A_read_of_a_zero_byte_file_is_a_value_and_creates_nothing()
    {
        using TempFiles files = new();
        files.Touch("store.db");
        using ServiceProvider host = BuildHost(Everything, services => services.AddFisher(o => FisherProjectionFile.Configure(o, files.FileNamed("store.db"))));
        using IServiceScope scope = host.CreateScope();

        ProjectionsView view = await ServiceOf(scope).GetProjectionsAsync(Scope, Token);

        view.HasEventStore.Should().BeFalse("the tables are not there, so there is no progression to report");
        view.HighWaterMark.Should().Be(0);
        new FileInfo(files.FileNamed("store.db")).Length.Should().Be(0);
    }

    [Fact]
    public async Task The_summary_is_the_same_facts_reduced_and_an_unreadable_scope_is_a_value_not_a_throw()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync(events: 5);
        using ServiceProvider host = file.Host(daemon: false);
        using IServiceScope scope = host.CreateScope();

        ProjectionSummary summary = await ServiceOf(scope).GetSummaryAsync(Scope, Token);

        summary.Error.Should().BeNull();
        summary.ProjectionCount.Should().Be(1);
        summary.AsyncProjectionCount.Should().Be(1);
        summary.MaxLag.Should().Be(5);
        summary.WorstShardName.Should().Be(FisherProjectionFile.Shard);
        summary.HighWaterMark.Should().Be(5);

        ProjectionSummary unreadable = await ServiceOf(scope).GetSummaryAsync(new StudioScope("default", "nothing.db", null), Token);

        unreadable.Error.Should().Be(FisherWords.SummaryUnreadable(nameof(KeyNotFoundException)), "the studio's sentence, never the failure's own words");
    }

    [Fact]
    public async Task The_replay_description_counts_what_would_be_replayed_and_names_the_tables()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync(events: 4);
        using ServiceProvider host = file.Host(daemon: false, Everything);
        using IServiceScope scope = host.CreateScope();

        RebuildScope rebuild = await ServiceOf(scope).DescribeRebuildAsync(Scope, "Booking", Token);

        rebuild.ProjectionName.Should().Be("Booking");
        rebuild.EventsToReplay.Should().Be(4);
        rebuild.ShardNames.Should().Equal(FisherProjectionFile.Shard);
        rebuild.TablesAffected.Should().ContainSingle().Which.Should().EndWith("doc_booking");

        Func<Task> unknown = () => ServiceOf(scope).DescribeRebuildAsync(Scope, "Nothing", Token);

        (await unknown.Should().ThrowAsync<KeyNotFoundException>()).Which.Message.Should().Be(FisherWords.UnknownProjection("Nothing"));
    }

    [Fact]
    public async Task The_high_water_explanation_is_a_value_that_says_a_sqlite_file_has_nothing_to_ask()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: false);
        using IServiceScope scope = host.CreateScope();

        HighWaterExplanation explanation = await ServiceOf(scope).ExplainHighWaterAsync(Scope, Token);

        explanation.Unavailable.Should().Be(FisherWords.HighWaterNotExplained);
    }

    // ---- reading, with a daemon ----

    [Fact]
    public async Task A_running_daemon_is_on_the_card_with_its_agents_and_the_progress_has_caught_up()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync(events: 3);
        using ServiceProvider host = file.Host(daemon: true);
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();

        ProjectionsView view = await ServiceOf(scope).GetProjectionsAsync(Scope, Token);

        view.Daemon.Hosting.Should().Be(DaemonHostingState.Hosted);
        view.Daemon.IsRunning.Should().BeTrue();
        view.Daemon.Mode.Should().Be("Solo");
        view.Daemon.Coordination.Should().Be(DaemonCoordination.Explicit, "Fisher's coordinator has no leadership loop");
        view.Daemon.Agents.Should().ContainSingle(x => x.ShardName == FisherProjectionFile.Shard && x.Status == "Running");

        ShardProgress shard = view.Progress.Should().ContainSingle().Subject;
        shard.HasProgressRow.Should().BeTrue();
        shard.Sequence.Should().Be(3);
        shard.Lag.Should().Be(0);
        shard.Severity.Should().Be(LagSeverity.Ok);
    }

    [Fact]
    public async Task The_live_page_holds_a_lease_on_the_daemons_tracker_only_while_it_is_open_and_only_where_a_daemon_is_hosted()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: true);
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();
        FisherLiveState live = host.GetRequiredService<FisherLiveState>();

        IDisposable lease = await ServiceOf(scope).SubscribeToLiveStateAsync(Scope, Token);
        live.WatchCount.Should().Be(1);

        lease.Dispose();
        lease.Dispose();
        live.WatchCount.Should().Be(0, "the last lease detaches the observer, and disposing one twice is harmless");

        using FisherProjectionFile other = await FisherProjectionFile.CreateAsync();
        using ServiceProvider without = other.Host(daemon: false);
        using IServiceScope noDaemon = without.CreateScope();

        (await ServiceOf(noDaemon).SubscribeToLiveStateAsync(Scope, Token)).Dispose();
        without.GetRequiredService<FisherLiveState>().WatchCount.Should().Be(0);
    }

    // ---- the controls ----

    // ---- gating ----

    // ---- the corrections ----

    // ---- orphans ----

    [Fact]
    public async Task A_row_nothing_registers_is_an_orphan_listed_with_the_call_that_removes_it()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        await file.InsertProgressionAsync("Ghost:All", 2);
        await file.InsertProgressionAsync(FisherProjectionFile.Shard, 1);
        using ServiceProvider host = file.Host(daemon: false, null);
        using IServiceScope scope = host.CreateScope();
        IProjectionDataService service = ServiceOf(scope);

        ProjectionsView view = await service.GetProjectionsAsync(Scope, Token);

        view.Orphans.Count.Should().Be(1);
        view.Orphans.NamesShown.Should().BeTrue();
        OrphanedProgressionRow row = view.Orphans.Rows.Should().ContainSingle().Subject;
        row.Name.Should().Be("Ghost:All");
        row.Sequence.Should().Be(2);
        row.Reason.Should().Be(OrphanReason.NoSuchProjection);
        row.ReadByDaemon.Should().BeFalse();
        row.RemovalCall.Should().Contain("DeleteProjectionProgressByShardNameAsync").And.Contain("Ghost:All");
        row.RemovalSql.Should().BeNull("Fisher's statements are the host's own to write");
        view.Progress.Should().ContainSingle(x => x.ShardName == FisherProjectionFile.Shard, "the orphan is carried apart and is never one of the shards");
    }

    // ---- pause and resume need a hosted daemon ----

    [Fact]
    public async Task A_tenants_visitor_is_told_how_many_orphans_there_are_and_not_their_names()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        string progression = (await file.SchemaAsync()).Progression.Quoted;
        await file.StopStoreAsync();

        await using (Microsoft.Data.Sqlite.SqliteConnection write = new("Data Source=" + file.FilePath + ";Pooling=False"))
        {
            await write.OpenAsync(Token);
            await using Microsoft.Data.Sqlite.SqliteCommand command = write.CreateCommand();
            command.CommandText = "insert into " + progression + " (name, last_seq_id) values ('Ghost:All', 2)";
            await command.ExecuteNonQueryAsync(Token);
        }

        using ServiceProvider host = BuildHost(
            options =>
            {
                Everything(options);
                options.StoreAuthorizationPolicy = "acme-only";
            },
            services =>
            {
                services.AddAuthorizationBuilder().AddPolicy("acme-only", static policy => policy.RequireAssertion(static context => context.Resource is FisherStoreResource { TenantId: "acme" }));
                services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: true));
            });
        using IServiceScope scope = host.CreateScope();
        StudioScope acme = new("default", "store.db", "acme");

        ProjectionsView view = await ServiceOf(scope).GetProjectionsAsync(acme, Token);

        view.Orphans.Count.Should().Be(1);
        view.Orphans.NamesShown.Should().BeFalse();
        view.Orphans.Rows.Should().BeEmpty();
        view.Orphans.Withheld.Should().Be(OrphanWording.NamesWithheld);
    }
}
