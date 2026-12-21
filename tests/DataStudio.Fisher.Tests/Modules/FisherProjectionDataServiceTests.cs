using Fisher;

using JasperFx.Events.Daemon;
using JasperFx.MultiTenancy;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Projections;
using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services;
using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// The projections' service on real Fisher files: what the page reads with and without the application's own daemon (numbers real, the card honest about where the daemon is), the controls
/// - start, stop, pause, resume, rebuild - gated, audited and refused as values where the daemon would make them a no-op, and the progression corrections, which a runtime tenant's file is refused
/// before Fisher is asked. No Docker.
/// </summary>
public class FisherProjectionDataServiceTests
{
    private static readonly StudioScope Scope = new("default", "store.db", null);

    private static IProjectionDataService ServiceOf(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<IProjectionDataService>();

    /// <summary>The ring's entries of one action, oldest first.</summary>
    private static StudioActionLogEntry[] Entries(IServiceScope scope, string action) =>
        [.. scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest().Where(x => x.Action == action).Reverse()];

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
        view.TenantPartitionedEvents.Should().BeFalse("Fisher numbers its events store-wide");
        view.DatabaseAutoCreate.Should().NotBeNullOrEmpty();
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
    public async Task The_rebuild_dialog_counts_what_would_be_replayed_and_names_the_tables_and_the_budget()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync(events: 4);
        using ServiceProvider host = file.Host(daemon: false, o =>
        {
            Everything(o);
            o.RebuildShardTimeout = TimeSpan.FromMinutes(7);
        });
        using IServiceScope scope = host.CreateScope();

        RebuildScope rebuild = await ServiceOf(scope).DescribeRebuildAsync(Scope, "Booking", Token);

        rebuild.ProjectionName.Should().Be("Booking");
        rebuild.EventsToReplay.Should().Be(4);
        rebuild.ShardNames.Should().Equal(FisherProjectionFile.Shard);
        rebuild.TablesAffected.Should().ContainSingle().Which.Should().EndWith("doc_booking");
        rebuild.ShardTimeout.Should().Be(TimeSpan.FromMinutes(7));
        rebuild.Floor.Should().NotBeNull();
        rebuild.Floor!.Stored.Should().BeNull();
        rebuild.ErrorPolicy.Should().NotBeNull();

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
        view.Daemon.CanControlAgents.Should().BeTrue("with no loop, start and stop mean what they say without a pause");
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

    [Fact]
    public async Task Stop_and_start_act_at_once_and_a_control_the_daemon_would_make_a_no_op_is_refused_as_a_value()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: true);
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();
        IProjectionDataService service = ServiceOf(scope);

        (await service.StartAgentAsync(Scope, FisherProjectionFile.Shard, Token)).Should().Match<DaemonControlResult>(x => !x.Applied && x.Reason!.Contains("already running", StringComparison.Ordinal));

        (await service.StopAgentAsync(Scope, FisherProjectionFile.Shard, Token)).Should().Be(DaemonControlResult.Done);
        running.Daemon.CurrentAgents().Should().NotContain(x => x.Name.Identity == FisherProjectionFile.Shard);

        DaemonControlResult secondStop = await service.StopAgentAsync(Scope, FisherProjectionFile.Shard, Token);
        secondStop.Applied.Should().BeFalse();
        secondStop.Reason.Should().Be(DaemonTopologyWording.NothingToStop(FisherProjectionFile.Shard, hotCold: false));

        (await service.StartAgentAsync(Scope, FisherProjectionFile.Shard, Token)).Should().Be(DaemonControlResult.Done);
        running.Daemon.CurrentAgents().Should().ContainSingle(x => x.Name.Identity == FisherProjectionFile.Shard && x.Status == JasperFx.AgentStatus.Running);

        // By the projection's bare name too: every shard of it.
        (await service.StopAgentAsync(Scope, FisherProjectionFile.Shard, Token)).Applied.Should().BeTrue();
        (await service.StartAgentAsync(Scope, "Booking", Token)).Applied.Should().BeTrue();

        StudioActionLogEntry[] starts = Entries(scope, FisherWords.StartAgentAction);
        // The first start finds the agent running already: the daemon's state, not a rule of the studio's, so a failure.
        starts.Select(static x => x.Outcome).Should().Equal(StudioActionOutcome.Failed, StudioActionOutcome.Succeeded, StudioActionOutcome.Succeeded);
        starts.Should().OnlyContain(static x => x.Capability == "ControlDaemon");
        Entries(scope, FisherWords.StopAgentAction).Select(static x => x.Outcome).Should().Equal(StudioActionOutcome.Succeeded, StudioActionOutcome.Failed, StudioActionOutcome.Succeeded);
    }

    [Fact]
    public async Task A_start_of_a_shard_the_store_does_not_register_is_refused_and_never_handed_to_the_daemon()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: true);
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();

        DaemonControlResult result = await ServiceOf(scope).StartAgentAsync(Scope, "Ghost:All", Token);

        result.Applied.Should().BeFalse();
        result.Reason.Should().Be(FisherWords.StartNotRegistered("Ghost:All"));
        Entries(scope, FisherWords.StartAgentAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task Pause_stops_the_whole_store_until_resume_and_is_recorded_as_the_studios_own()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: true);
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();
        IProjectionDataService service = ServiceOf(scope);

        await service.PauseDaemonAsync(Scope, Token);

        running.Daemon.IsRunning.Should().BeFalse("the pause stops every agent of every daemon the coordinator holds");
        running.Daemon.CurrentAgents().Should().NotContain(x => x.Status == JasperFx.AgentStatus.Running);
        host.GetRequiredService<DaemonControlState>().Find("default").Should().NotBeNull();
        (await service.GetProjectionsAsync(Scope, Token)).Daemon.IsPausedByStudio.Should().BeTrue();

        await service.ResumeDaemonAsync(Scope, Token);

        host.GetRequiredService<DaemonControlState>().Find("default").Should().BeNull();
        running.Daemon.CurrentAgents().Should().Contain(x => x.Name.Identity == FisherProjectionFile.Shard && x.Status == JasperFx.AgentStatus.Running);

        StudioActionLogEntry pause = Entries(scope, FisherWords.PauseDaemonAction).Should().ContainSingle().Subject;
        pause.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        pause.Target.Should().Be("default", "a pause reaches the store, so its target is the store's key");
        pause.Message.Should().Be(DaemonControlMessages.PauseIsProcessWide);
        Entries(scope, FisherWords.ResumeDaemonAction).Should().ContainSingle().Which.Message.Should().Be(DaemonControlMessages.ResumeIsProcessWide);
    }

    [Fact]
    public async Task The_high_water_agent_is_restarted_through_the_daemon_and_audited()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: true);
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();

        await ServiceOf(scope).RestartHighWaterAgentAsync(Scope, Token);

        running.Daemon.IsRunning.Should().BeTrue();
        Entries(scope, FisherWords.RestartHighWaterAgentAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Succeeded);
    }

    [Fact]
    public async Task A_rebuild_replays_detached_under_the_operation_tracker_is_audited_and_says_where_the_shards_are_left()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync(events: 3);
        using ServiceProvider host = file.Host(daemon: true);
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();
        IProjectionDataService service = ServiceOf(scope);

        OperationStart start = await service.RebuildAsync(Scope, "Booking", Token);

        start.Started.Should().BeTrue();
        StudioOperation finished = await Finished(service, start.Id);

        finished.State.Should().Be(StudioOperationState.Succeeded, finished.Message);
        finished.Message.Should().Be(FisherWords.RebuildCompletedNoLoop("Booking"));

        StudioActionLogEntry entry = Entries(scope, FisherWords.RebuildProjectionAction).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Capability.Should().Be("RebuildProjections");
        entry.Message.Should().StartWith("Started as operation " + start.Id);

        // The rebuild stopped the shard, and Fisher's coordinator has no loop to start it again: the Start button does.
        (await service.StartAgentAsync(Scope, FisherProjectionFile.Shard, Token)).Should().Be(DaemonControlResult.Done);
        (await file.ProgressionAsync()).Should().ContainKey(FisherProjectionFile.Shard).WhoseValue.Should().Be(3);
    }

    [Fact]
    public async Task Cancelling_an_operation_is_gated_scoped_to_the_file_and_audited()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: true);
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();

        (await ServiceOf(scope).CancelOperationAsync(Scope, "nothing", Token)).Should().BeFalse();

        StudioActionLogEntry entry = Entries(scope, FisherWords.CancelOperationAction).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Message.Should().Be(FisherWords.NoSuchOperation);
    }

    [Fact]
    public async Task Without_a_daemon_here_a_control_is_refused_with_the_explanation_and_audited_as_a_failure()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: false);
        using IServiceScope scope = host.CreateScope();

        Func<Task> start = () => ServiceOf(scope).StartAgentAsync(Scope, FisherProjectionFile.Shard, Token);
        Func<Task> rebuild = () => ServiceOf(scope).RebuildAsync(Scope, "Booking", Token);
        Func<Task> pause = () => ServiceOf(scope).PauseDaemonAsync(Scope, Token);

        (await start.Should().ThrowAsync<StudioDaemonNotHostedException>()).Which.Message.Should().Be(FisherWords.DaemonNoCoordinator("default"));
        await rebuild.Should().ThrowAsync<StudioDaemonNotHostedException>();
        await pause.Should().ThrowAsync<StudioDaemonNotHostedException>();

        Entries(scope, FisherWords.StartAgentAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
        Entries(scope, FisherWords.RebuildProjectionAction).Should().ContainSingle().Which.Message.Should().Be(FisherWords.DaemonNoCoordinator("default"));
        host.GetRequiredService<DaemonControlState>().Find("default").Should().BeNull();
    }

    [Fact]
    public async Task A_rebuild_of_a_projection_the_store_does_not_register_is_a_sentence_of_the_studios_and_audited()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: true);
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();

        Func<Task> rebuild = () => ServiceOf(scope).RebuildAsync(Scope, "Nothing", Token);

        await rebuild.Should().ThrowAsync<KeyNotFoundException>();
        StudioActionLogEntry refused = Entries(scope, FisherWords.RebuildProjectionAction).Should().ContainSingle().Subject;
        refused.Message.Should().Be(FisherWords.UnknownProjection("Nothing"));
        refused.Outcome.Should().Be(StudioActionOutcome.Refused, "the studio's own check against the store's projections, before the daemon is called");
    }

    // ---- gating ----

    [Fact]
    public async Task Every_write_is_refused_by_the_service_when_its_capability_is_off_and_each_refusal_is_audited_with_it()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: true, static o => o.Capabilities = new FisherCapabilities());
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();
        IProjectionDataService service = ServiceOf(scope);

        (string Action, string Capability, Func<Task> Call)[] writes =
        [
            (FisherWords.StartAgentAction, "ControlDaemon", () => service.StartAgentAsync(Scope, FisherProjectionFile.Shard, Token)),
            (FisherWords.StopAgentAction, "ControlDaemon", () => service.StopAgentAsync(Scope, FisherProjectionFile.Shard, Token)),
            (FisherWords.PauseDaemonAction, "ControlDaemon", () => service.PauseDaemonAsync(Scope, Token)),
            (FisherWords.ResumeDaemonAction, "ControlDaemon", () => service.ResumeDaemonAsync(Scope, Token)),
            (FisherWords.RestartHighWaterAgentAction, "ControlDaemon", () => service.RestartHighWaterAgentAsync(Scope, Token)),
            (FisherWords.RebuildProjectionAction, "RebuildProjections", () => service.RebuildAsync(Scope, "Booking", Token)),
            (FisherWords.CancelOperationAction, "RebuildProjections", () => service.CancelOperationAsync(Scope, "x", Token)),
            (FisherWords.AdvanceHighWaterMarkAction, "CorrectProgression", () => service.AdvanceHighWaterMarkAsync(Scope, Token)),
            (FisherWords.CorrectProgressionAction, "CorrectProgression", () => service.CorrectProgressionAsync(Scope, Token)),
            (FisherWords.RemoveOrphanAction, "CorrectProgression", () => service.RemoveOrphanedProgressionAsync(Scope, "Ghost:All", Token)),
        ];

        foreach ((string action, string capability, Func<Task> call) in writes)
        {
            await call.Should().ThrowAsync<StudioCapabilityDeniedException>(action);

            StudioActionLogEntry entry = Entries(scope, action).Should().ContainSingle(action).Subject;
            entry.Outcome.Should().Be(StudioActionOutcome.Refused, action);
            entry.Capability.Should().Be(capability, action);
        }

        running.Daemon.IsRunning.Should().BeTrue("nothing was paused");
        host.GetRequiredService<DaemonControlState>().Find("default").Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Each_policy_that_says_no_refuses_a_control_before_the_daemon_is_asked_and_is_audited(bool storePolicy)
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(
            daemon: true,
            options =>
            {
                Everything(options);

                if (storePolicy)
                {
                    options.StoreAuthorizationPolicy = "no";
                }
                else
                {
                    options.WriteAuthorizationPolicy = "no";
                }
            },
            services => services.AddAuthorizationBuilder().AddPolicy("no", static policy => policy.RequireAssertion(static _ => false)));
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();

        Func<Task> stop = () => ServiceOf(scope).StopAgentAsync(Scope, FisherProjectionFile.Shard, Token);

        await stop.Should().ThrowAsync<StudioNotAuthorizedException>();

        running.Daemon.CurrentAgents().Should().ContainSingle(x => x.Name.Identity == FisherProjectionFile.Shard && x.Status == JasperFx.AgentStatus.Running);
        Entries(scope, FisherWords.StopAgentAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task A_pause_asks_the_policies_about_every_file_of_the_store_and_pauses_nothing_when_one_refuses()
    {
        using TempFiles files = new();
        files.Touch("a.db");
        files.Touch("b.db");
        using ServiceProvider host = BuildHost(
            options =>
            {
                Everything(options);
                options.StoreAuthorizationPolicy = "only-a";
            },
            services =>
            {
                services.AddAuthorizationBuilder().AddPolicy("only-a", static policy => policy.RequireAssertion(static context => context.Resource is FisherStoreResource { Database: "a" }));
                services.AddFisher(o =>
                {
                    o.Events.TenancyStyle = TenancyStyle.Conjoined;
                    o.MultiTenantedDatabases(tenants => tenants.AddTenant("a", files.ConnectionStringFor("a.db")).AddTenant("b", files.ConnectionStringFor("b.db")));
                    o.Schema.For<Sighting>();
                }).AddAsyncDaemon();
            });
        using IServiceScope scope = host.CreateScope();

        Func<Task> pause = () => ServiceOf(scope).PauseDaemonAsync(new StudioScope("default", "a", null), Token);

        (await pause.Should().ThrowAsync<StudioNotAuthorizedException>()).Which.Scope.DatabaseId.Should().Be("b", "the entry names the file the visitor could not reach");
        host.GetRequiredService<DaemonControlState>().Find("default").Should().BeNull();
        Entries(scope, FisherWords.PauseDaemonAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    // ---- the corrections ----

    [Fact]
    public async Task The_high_water_mark_is_moved_in_the_one_file_and_the_outcome_is_audited()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync(events: 3);
        using ServiceProvider host = file.Host(daemon: false);
        using IServiceScope scope = host.CreateScope();

        await ServiceOf(scope).AdvanceHighWaterMarkAsync(Scope, Token);

        (await file.ProgressionAsync()).Should().ContainKey("HighWaterMark").WhoseValue.Should().Be(3);

        StudioActionLogEntry entry = Entries(scope, FisherWords.AdvanceHighWaterMarkAction).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Capability.Should().Be("CorrectProgression");
        entry.Message.Should().StartWith("Advanced:");
    }

    [Fact]
    public async Task Progression_pulled_back_to_the_highest_real_sequence_is_audited_with_what_it_reached()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync(events: 3);
        await file.InsertProgressionAsync(FisherProjectionFile.Shard, 99);
        using ServiceProvider host = file.Host(daemon: false);
        using IServiceScope scope = host.CreateScope();

        await ServiceOf(scope).CorrectProgressionAsync(Scope, Token);

        (await file.ProgressionAsync())[FisherProjectionFile.Shard].Should().BeLessThanOrEqualTo(3);
        Entries(scope, FisherWords.CorrectProgressionAction).Should().ContainSingle().Which.Message.Should().Be(FisherWords.CorrectionOutcome(FisherWords.CorrectionOneFile("store.db")));
    }

    [Fact]
    public async Task A_runtime_tenants_file_refuses_every_correction_with_a_sentence_and_registers_no_tenant()
    {
        using TempFiles files = new();
        files.Touch("acme.db");
        using ServiceProvider host = BuildHost(
            Everything,
            services => services.AddFisher(o =>
            {
                o.MultiTenantedDatabasesInDirectory(files.Path);
                o.Schema.For<Sighting>();
            }).AddAsyncDaemon());
        using IServiceScope scope = host.CreateScope();
        IDocumentStore store = host.GetRequiredService<IDocumentStore>();
        StudioScope acme = new("default", "acme", null);
        int registered = store.Tenancy.AllDatabases().Count;
        IProjectionDataService service = ServiceOf(scope);

        Func<Task> advance = () => service.AdvanceHighWaterMarkAsync(acme, Token);
        Func<Task> correct = () => service.CorrectProgressionAsync(acme, Token);

        (await advance.Should().ThrowAsync<FisherControlRefusedException>()).Which.Message.Should().Be(FisherWords.CorrectionNeedsAHeldFile("acme", "default"));
        await correct.Should().ThrowAsync<FisherControlRefusedException>();

        OrphanRemoval removal = await service.RemoveOrphanedProgressionAsync(acme, "Ghost:All", Token);

        removal.Removed.Should().BeFalse();
        removal.Message.Should().Be(FisherWords.OrphanRemovalNeedsAHeldFile("acme", "Ghost:All"));

        store.Tenancy.AllDatabases().Should().HaveCount(registered, "a refusal registers nothing");
        new FileInfo(files.FileNamed("acme.db")).Length.Should().Be(0);
        Entries(scope, FisherWords.AdvanceHighWaterMarkAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        Entries(scope, FisherWords.CorrectProgressionAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        Entries(scope, FisherWords.RemoveOrphanAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task A_correction_with_no_tenant_on_a_store_of_several_files_reaches_every_one_and_is_refused_unless_every_one_is_allowed()
    {
        using TempFiles files = new();
        files.Touch("a.db");
        files.Touch("b.db");
        using ServiceProvider host = BuildHost(
            options =>
            {
                Everything(options);
                options.StoreAuthorizationPolicy = "only-a";
            },
            services =>
            {
                services.AddAuthorizationBuilder().AddPolicy("only-a", static policy => policy.RequireAssertion(static context => context.Resource is FisherStoreResource { Database: "a" }));
                services.AddFisher(o =>
                {
                    o.Events.TenancyStyle = TenancyStyle.Conjoined;
                    o.MultiTenantedDatabases(tenants => tenants.AddTenant("a", files.ConnectionStringFor("a.db")).AddTenant("b", files.ConnectionStringFor("b.db")));
                    o.Schema.For<Sighting>();
                });
            });
        using IServiceScope scope = host.CreateScope();

        Func<Task> correct = () => ServiceOf(scope).CorrectProgressionAsync(new StudioScope("default", "a", null), Token);

        (await correct.Should().ThrowAsync<StudioNotAuthorizedException>()).Which.Scope.DatabaseId.Should().Be("b");
        Entries(scope, FisherWords.CorrectProgressionAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        new FileInfo(files.FileNamed("a.db")).Length.Should().Be(0, "nothing was corrected");
    }

    // ---- orphans ----

    [Fact]
    public async Task A_row_nothing_registers_is_an_orphan_with_the_call_that_removes_it_and_the_button_removes_exactly_that_row()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        await file.InsertProgressionAsync("Ghost:All", 2);
        await file.InsertProgressionAsync(FisherProjectionFile.Shard, 1);
        List<(int Id, string Text)> logged = [];
        using ServiceProvider host = file.Host(daemon: false, null, services => services.AddLogging(builder => builder.AddProvider(new RecordingProvider(logged))));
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

        OrphanRemoval removed = await service.RemoveOrphanedProgressionAsync(Scope, "Ghost:All", Token);

        removed.Removed.Should().BeTrue();
        removed.Message.Should().Be(FisherWords.OrphanRemovedMessage("Ghost:All"));
        (await file.ProgressionAsync()).Should().NotContainKey("Ghost:All").And.ContainKey(FisherProjectionFile.Shard, "a registered shard's row stays");
        (await service.GetProjectionsAsync(Scope, Token)).Orphans.Count.Should().Be(0);

        StudioActionLogEntry entry = Entries(scope, FisherWords.RemoveOrphanAction).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Message.Should().Be(FisherWords.OrphanRemoved);
        string requested = logged.Should().ContainSingle(static x => x.Id == 9805).Subject.Text;
        requested.Should().StartWith("Data Studio user ").And.EndWith(" is removing the orphaned progression row Ghost:All from Fisher store default, database store.db");
    }

    /// <summary>
    /// The delete ran, and its read-back finds the row still there: the store was called, so it is audited as a failure and never as a refusal (Marten's identical case already was).
    /// A trigger that ignores the delete is how a call that did not throw leaves a row in a file.
    /// </summary>
    [Fact]
    public async Task A_removal_that_leaves_the_row_in_the_file_is_audited_as_a_failure_and_never_a_refusal()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        await file.InsertProgressionAsync("Ghost:All", 2);
        await file.ExecuteAsync("create trigger keep_the_ghost before delete on fi_event_progression begin select raise(ignore); end");
        using ServiceProvider host = file.Host(daemon: false);
        using IServiceScope scope = host.CreateScope();

        Func<Task> remove = () => ServiceOf(scope).RemoveOrphanedProgressionAsync(Scope, "Ghost:All", Token);

        (await remove.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(FisherWords.OrphanStillThere);
        (await file.ProgressionAsync()).Should().ContainKey("Ghost:All", "the trigger kept it");

        StudioActionLogEntry entry = Entries(scope, FisherWords.RemoveOrphanAction).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed, "the delete was called; a refusal is only the studio's own guard saying no before anything ran");
        entry.Message.Should().Be(FisherWords.OrphanStillThere);
    }

    [Fact]
    public async Task A_removal_is_asked_again_at_the_call_so_a_row_that_is_gone_or_claimed_is_refused_and_logged()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        await file.InsertProgressionAsync(FisherProjectionFile.Shard, 1);
        List<(int Id, string Text)> logged = [];
        using ServiceProvider host = file.Host(daemon: false, null, services => services.AddLogging(builder => builder.AddProvider(new RecordingProvider(logged))));
        using IServiceScope scope = host.CreateScope();
        IProjectionDataService service = ServiceOf(scope);

        // A row that is no row.
        OrphanRemoval gone = await service.RemoveOrphanedProgressionAsync(Scope, "Ghost:All", Token);
        // A row a registered projection claims.
        OrphanRemoval claimed = await service.RemoveOrphanedProgressionAsync(Scope, FisherProjectionFile.Shard, Token);

        gone.Removed.Should().BeFalse();
        gone.Message.Should().Be(OrphanWording.RemovalNoLongerOrphan);
        claimed.Removed.Should().BeFalse();
        claimed.Message.Should().Be(OrphanWording.RemovalNoLongerOrphan);
        (await file.ProgressionAsync()).Should().ContainKey(FisherProjectionFile.Shard);

        logged.Where(static x => x.Id == 9806).Should().HaveCount(2).And.OnlyContain(static x => x.Text.Contains("refused user", StringComparison.Ordinal) && x.Text.EndsWith(OrphanWording.RemovalNoLongerOrphan, StringComparison.Ordinal));
        logged.Should().NotContain(static x => x.Id == 9805, "nothing was about to be removed");
        Entries(scope, FisherWords.RemoveOrphanAction).Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task An_orphan_that_names_a_registered_projection_at_its_version_is_refused_because_Fishers_removal_would_empty_its_slice_index_and_parked_identities()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync(sliceIndexed: true);

        // What a running Orders projection holds: its slice index and a parked identity, and a tenant's row beside the shard's own.
        await file.ExecuteAsync("insert into fi_slice_index_orders (tenant_id, identity, seq_id) values ('*DEFAULT*', 'a', 1), ('*DEFAULT*', 'a', 2)");
        await file.ExecuteAsync("insert into fi_parked_identities (projection_name, projection_version, shard_key, tenant_id, identity, identity_type, first_failing_seq, resume_after) values ('Orders', 1, 'All', '*DEFAULT*', 'a', 'string', 1, 1)");
        await file.InsertProgressionAsync("Orders:All", 2);
        await file.InsertProgressionAsync("Orders:All:acme", 2);
        await file.InsertProgressionAsync("Orders:Shard3", 2);
        await file.InsertProgressionAsync("Ghost:All", 1);
        List<(int Id, string Text)> logged = [];
        using ServiceProvider host = file.Host(daemon: false, null, services => services.AddLogging(builder => builder.AddProvider(new RecordingProvider(logged))));
        using IServiceScope scope = host.CreateScope();
        IProjectionDataService service = ServiceOf(scope);

        ProjectionsView view = await service.GetProjectionsAsync(Scope, Token);

        // The page: the rows that name Orders at its registered version are listed, and have no Remove and no call; the one nothing registers has both.
        view.Orphans.Rows.Select(static x => x.Name).Should().BeEquivalentTo(["Orders:All:acme", "Orders:Shard3", "Ghost:All"]);
        view.Orphans.Rows.Single(static x => x.Name == "Orders:All:acme").Should().Match<OrphanedProgressionRow>(x => x.RemovalCall == null && x.Explanation.Contains(FisherWords.OrphanNotOfferedLiveProjection("Orders"), StringComparison.Ordinal));
        view.Orphans.Rows.Single(static x => x.Name == "Orders:Shard3").RemovalCall.Should().BeNull();
        view.Orphans.Rows.Single(static x => x.Name == "Ghost:All").RemovalCall.Should().NotBeNull();

        // The service, which asks again whatever was drawn: refused, and what Fisher's call would have deleted is still there.
        foreach (string name in new[] { "Orders:All:acme", "Orders:Shard3" })
        {
            OrphanRemoval refused = await service.RemoveOrphanedProgressionAsync(Scope, name, Token);

            refused.Removed.Should().BeFalse(name);
            refused.Message.Should().Be(FisherWords.OrphanRemovalReachesAProjection(name, "Orders"), name);
        }

        (await file.ProgressionAsync()).Should().ContainKey("Orders:All:acme").And.ContainKey("Orders:Shard3");
        (await file.CountAsync("fi_slice_index_orders")).Should().Be(2, "the live projection's slice index is untouched");
        (await file.CountAsync("fi_parked_identities")).Should().Be(1, "and so are its parked identities");
        logged.Where(static x => x.Id == 9806).Should().HaveCount(2);
        Entries(scope, FisherWords.RemoveOrphanAction).Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused);

        // An orphan of a projection nothing registers is removed, and the Orders projection's index is not its business.
        (await service.RemoveOrphanedProgressionAsync(Scope, "Ghost:All", Token)).Removed.Should().BeTrue();
        (await file.CountAsync("fi_slice_index_orders")).Should().Be(2);
        (await file.CountAsync("fi_parked_identities")).Should().Be(1);
    }

    [Fact]
    public async Task Every_entry_a_removal_leaves_is_filed_under_the_file_as_a_whole_whichever_tenant_the_address_named()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        await file.StopStoreAsync();
        using ServiceProvider host = BuildHost(Everything, services => services.AddFisher(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: true)));
        using IServiceScope scope = host.CreateScope();

        OrphanRemoval refused = await ServiceOf(scope).RemoveOrphanedProgressionAsync(new StudioScope("default", "store.db", "acme"), "Ghost:All", Token);

        refused.Removed.Should().BeFalse();
        StudioActionLogEntry entry = Entries(scope, FisherWords.RemoveOrphanAction).Should().ContainSingle().Subject;
        entry.DatabaseScope().Should().NotBeNull().And.Match<DatabaseAuditScope>(x => x.StoreKey == "default" && x.DatabaseId == "store.db" && x.TenantId == null);
    }

    [Fact]
    public void The_reason_of_a_refused_removal_reaches_the_log_escaped_and_bounded()
    {
        List<(int Id, string Text)> logged = [];
        using ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddProvider(new RecordingProvider(logged)));
        ILogger logger = factory.CreateLogger("test");

        FisherLog.OrphanedProgressionRemovalRefused(logger, "user", "row", "default", "store.db", "a reason\nwith a line break " + new string('x', 5000));

        string text = logged.Should().ContainSingle(static x => x.Id == 9806).Subject.Text;
        text.Should().Contain(@"a reason\nwith a line break").And.NotContain("\n").And.NotContain(new string('x', 4500));
    }

    // ---- pause and resume need a hosted daemon ----

    [Fact]
    public async Task A_coordinator_the_host_has_not_started_fails_a_pause_and_a_resume_as_failures_and_the_studio_starts_none_of_its_daemons()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        using ServiceProvider host = file.Host(daemon: true);
        using IServiceScope scope = host.CreateScope();
        IProjectionDataService service = ServiceOf(scope);
        IProjectionCoordinator coordinator = host.GetRequiredService<IProjectionCoordinator>();

        Func<Task> pause = () => service.PauseDaemonAsync(Scope, Token);
        Func<Task> resume = () => service.ResumeDaemonAsync(Scope, Token);

        (await pause.Should().ThrowAsync<StudioDaemonNotHostedException>()).Which.Message.Should().Be(FisherWords.DaemonNoneForFile("store.db", "default"));
        await resume.Should().ThrowAsync<StudioDaemonNotHostedException>();

        (await coordinator.AllDaemonsAsync()).Should().BeEmpty("Fisher's resume would have built and started every daemon of the store");
        host.GetRequiredService<DaemonControlState>().Find("default").Should().BeNull();
        Entries(scope, FisherWords.PauseDaemonAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
        Entries(scope, FisherWords.ResumeDaemonAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
    }

    [Fact]
    public async Task A_listing_that_is_truncated_is_refused_a_pause_because_the_visitor_cannot_be_asked_about_every_file()
    {
        using TempFiles files = new();

        for (int i = 0; i < FisherTenancyReader.MaxFiles + 1; i++)
        {
            files.Touch("t" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + ".db");
        }

        using ServiceProvider host = BuildHost(
            options =>
            {
                Everything(options);
                options.StoreAuthorizationPolicy = "yes";
            },
            services =>
            {
                services.AddAuthorizationBuilder().AddPolicy("yes", static policy => policy.RequireAssertion(static _ => true));
                services.AddFisher(o =>
                {
                    o.MultiTenantedDatabasesInDirectory(files.Path);
                    o.Schema.For<Sighting>();
                }).AddAsyncDaemon();
            });
        using IServiceScope scope = host.CreateScope();

        Func<Task> pause = () => ServiceOf(scope).PauseDaemonAsync(new StudioScope("default", "t0000", null), Token);

        await pause.Should().ThrowAsync<StudioNotAuthorizedException>();
        Entries(scope, FisherWords.PauseDaemonAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task A_tenants_visitor_is_told_how_many_orphans_there_are_and_not_their_names_and_cannot_remove_one()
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

        Func<Task> remove = () => ServiceOf(scope).RemoveOrphanedProgressionAsync(acme, "Ghost:All", Token);

        await remove.Should().ThrowAsync<StudioNotAuthorizedException>("the row is the file's, and the question is asked of the file as a whole");
        Entries(scope, FisherWords.RemoveOrphanAction).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task A_shard_name_a_visitor_made_up_reaches_the_log_escaped_and_bounded_and_never_raw()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        List<(int Id, string Text)> logged = [];
        using ServiceProvider host = file.Host(daemon: true, null, services => services.AddLogging(builder => builder.AddProvider(new RecordingProvider(logged))));
        await using RunningDaemon running = await RunningDaemon.StartAsync(host, Token);
        using IServiceScope scope = host.CreateScope();

        _ = await ServiceOf(scope).StopAgentAsync(Scope, "evil\nname:" + new string('x', 400), Token);

        string text = logged.Should().ContainSingle(static x => x.Id == 9804).Subject.Text;
        text.Should().Contain("requested daemon control StopAgent on evil\\nname:").And.Contain("in Fisher store default, database store.db");
        text.Should().NotContain("\n").And.NotContain(new string('x', 300));
    }

    private static async Task<StudioOperation> Finished(IProjectionDataService service, string id)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));

        // Wait on the condition: the operation leaves the running state, and the wait gives up at its bound.
        while (service.FindOperation(id) is { IsRunning: true })
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
        }

        return service.FindOperation(id)!;
    }

    private sealed class RecordingProvider(List<(int, string)> logged) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Recorder(logged);

        public void Dispose()
        {
        }

        private sealed class Recorder(List<(int, string)> logged) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (logged)
                {
                    logged.Add((eventId.Id, formatter(state, exception)));
                }
            }
        }
    }
}
