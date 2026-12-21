using DataStudio.Marten.Services;
using JasperFx.Events.Projections;

using DataStudio.Marten.Services.Projections;
using DataStudio.Marten.Tests.Support;
using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// The projections the page is given, said outright by a test.
/// </summary>
/// <remarks>
/// Hand-written rather than mocked (AGENTS.md's package budget has no mocking library, deliberately):
/// the seam is one interface, and a fake that a test reads like a sentence is worth more here than a
/// call-matching DSL.
/// </remarks>
internal sealed class FakeProjectionDataService : IProjectionDataService
{
    private readonly List<ProjectionInfo> projections = [];
    private readonly List<ShardProgress> progress = [];

    /// <summary>The daemon card the page is handed.</summary>
    public DaemonStatus Daemon { get; set; } =
        new(DaemonHostingState.Hosted, true, "Solo", [], false, DateTimeOffset.UtcNow, "The async daemon is hosted in this process.");

    /// <summary>The store's high-water mark.</summary>
    public long HighWaterMark { get; set; } = 1_000;

    /// <summary>What <see cref="GetProjectionsAsync" /> throws, when a test is about the failure frame.</summary>
    public Exception? Failure { get; set; }

    /// <summary>
    /// Whether the database has event tables at all. <see langword="false" /> is the database nothing has
    /// ever appended to, where every projection reads "never started" for a reason the page has to name.
    /// </summary>
    public bool HasEventStore { get; set; } = true;

    /// <summary>Every call a page made that a test asserts on, in order.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>How many live-state leases the page took.</summary>
    public int Subscriptions { get; private set; }

    /// <summary>How many of those it gave back.</summary>
    public int Releases { get; private set; }

    /// <summary>What the Explain answers.</summary>
    public HighWaterExplanation Explanation { get; set; } = HighWaterExplanation.Refused("Not scripted.");

    /// <summary>How many times the Explain was asked.</summary>
    public int Explains { get; private set; }

    /// <summary>The resolved database the view names - what the health advisor's history is keyed by.</summary>
    public string DatabaseId { get; set; } = "localhost.marten";

    /// <summary>Says a shard last progressed <paramref name="ago" /> before the read, in server time.</summary>
    public FakeProjectionDataService WithLastProgress(string shardName, TimeSpan ago)
    {
        int index = progress.FindIndex(x => x.ShardName == shardName);
        progress[index] = progress[index] with { LastProgress = DateTimeOffset.UnixEpoch - ago, SinceLastProgress = ago };
        return this;
    }

    /// <summary>Says a shard's progression row carries thresholds of its own.</summary>
    public FakeProjectionDataService WithThresholds(string shardName, long? warning, long? critical)
    {
        int index = progress.FindIndex(x => x.ShardName == shardName);
        progress[index] = progress[index] with { WarningThreshold = warning, CriticalThreshold = critical };
        return this;
    }

    /// <summary>
    /// Says the shard's thresholds are the host's <c>ProjectionThresholds</c> for its projection, as the real service marks them
    /// (<see cref="LagThresholdResolver" />) - set the numbers with <see cref="WithThresholds" />.
    /// </summary>
    public FakeProjectionDataService WithThresholdsFromOption(string shardName)
    {
        int index = progress.FindIndex(x => x.ShardName == shardName);
        progress[index] = progress[index] with { ThresholdsFromOption = true };
        return this;
    }

    /// <summary>Says the daemon here is rebuilding these projections (JasperFx 2.86+), not Data Studio.</summary>
    public FakeProjectionDataService WithRebuildingHere(params string[] projectionNames)
    {
        Daemon = Daemon with { RebuildingProjections = projectionNames };
        return this;
    }

    /// <inheritdoc />
    public Task<HighWaterExplanation> ExplainHighWaterAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Explains++;
        Calls.Add("ExplainHighWater");
        return Task.FromResult(Explanation);
    }

    /// <summary>Adds one projection with a single shard and that shard's progress.</summary>
    public FakeProjectionDataService WithProjection(
        string name,
        ProjectionLifecycle lifecycle = ProjectionLifecycle.Async,
        long sequence = 1_000,
        string? agentStatus = "Running",
        string? pauseReason = null,
        string? failure = null,
        long? skipped = null,
        bool hasProgressRow = true,
        bool isLive = false)
    {
        string shardName = name + ":All";

        projections.Add(new ProjectionInfo(name, lifecycle, "Projection", 1, name + "Projection", [shardName]));

        if (lifecycle == ProjectionLifecycle.Async)
        {
            progress.Add(new ShardProgress(
                shardName, name, sequence, HighWaterMark, agentStatus, pauseReason, failure,
                DateTimeOffset.UnixEpoch, skipped, null, hasProgressRow, isLive));
        }

        return this;
    }

    /// <summary>Adds one subscription (<c>Events.Subscribe(...)</c>): an async shard with no projection behind it, so there is nothing to rebuild.</summary>
    public FakeProjectionDataService WithSubscription(string name, long sequence = 1_000)
    {
        string shardName = name + ":All";

        projections.Add(new ProjectionInfo(name, ProjectionLifecycle.Async, "Subscription", 1, name + "Subscription", [shardName]) { IsSubscription = true });
        progress.Add(new ShardProgress(
            shardName, name, sequence, HighWaterMark, "Running", null, null,
            DateTimeOffset.UnixEpoch, null, null, true, false));

        return this;
    }

    /// <summary>
    /// Adds a projection that runs a shard for each tenant (a store that numbers its events per tenant): the progression rows are <c>Name:All:tenant</c>.
    /// </summary>
    public FakeProjectionDataService WithTenantShards(string name, params string[] tenants)
    {
        projections.Add(new ProjectionInfo(name, ProjectionLifecycle.Async, "Projection", 1, name + "Projection", [.. tenants.Select(x => name + ":All:" + x)]));

        foreach (string tenant in tenants)
        {
            progress.Add(new ShardProgress(
                name + ":All:" + tenant, name, 1_000, HighWaterMark, "Running", null, null, DateTimeOffset.UnixEpoch, null, tenant, true, false));
        }

        return this;
    }

    /// <summary>
    /// Adds a member row of the composite <paramref name="composite" /> (already added with <see cref="WithProjection" />):
    /// a progression row its own agent advances, drawn under it, with no agent of its own.
    /// </summary>
    public FakeProjectionDataService WithCompositeMember(string composite, string memberShardName, long sequence = 900)
    {
        progress.Add(new ShardProgress(
            memberShardName, composite, sequence, HighWaterMark, null, null, null,
            DateTimeOffset.UnixEpoch, null, null, true, false)
        {
            IsCompositeMember = true,
        });

        return this;
    }

    /// <summary>The orphaned progression rows the view carries (M4).</summary>
    public OrphanedProgression Orphans { get; set; } = OrphanedProgression.None;

    /// <summary>
    /// Adds a progression row nothing this store registers advances - a projection that was removed or renamed - with the
    /// statement that removes it, as the service builds one.
    /// </summary>
    public FakeProjectionDataService WithOrphan(
        string name,
        long sequence = 10,
        OrphanReason reason = OrphanReason.NoSuchProjection,
        bool readByDaemon = false,
        string? tenantId = null)
    {
        ProgressionRowClass row = new(ProgressionRowKind.Orphan, Reason: reason, TenantId: tenantId, ReadByDaemon: readByDaemon);

        Orphans = new OrphanedProgression(
            Orphans.Count + 1,
            [
                .. Orphans.Rows,
                new OrphanedProgressionRow(
                    name,
                    sequence,
                    DateTimeOffset.UnixEpoch,
                    reason,
                    OrphanWording.Explain(MartenStoreText.Instance, name, row),
                    tenantId,
                    readByDaemon,
                    readByDaemon ? null : DataStudio.Postgres.Internal.Sql.MigrationSqlText.DeleteRowWhereEquals("events", "mt_event_progression", "name", name),
                    readByDaemon ? null : MartenStoreText.Instance.OrphanRemovalCall(name)),
            ]);

        return this;
    }

    /// <summary>Says the visitor is not shown the orphans' names, only how many there are.</summary>
    public FakeProjectionDataService WithOrphanNamesWithheld()
    {
        Orphans = new OrphanedProgression(Orphans.Count, [], OrphanWording.NamesWithheld);
        return this;
    }

    /// <summary>Says the daemon is not hosted in this process, with the explanation the card shows.</summary>
    public FakeProjectionDataService WithNoDaemonHere(string explanation = DaemonAccessor.NotRegisteredExplanation)
    {
        Daemon = new DaemonStatus(DaemonHostingState.NotHostedInThisProcess, false, "Disabled", [], false, null, explanation);
        return this;
    }

    /// <summary>
    /// Says an external system - Wolverine's managed distribution, say - runs this store's projections.
    /// </summary>
    public FakeProjectionDataService WithExternallyManagedDaemon()
    {
        Daemon = new DaemonStatus(
            DaemonHostingState.ExternallyManaged, false, "ExternallyManaged", [], false, null,
            DaemonAccessor.ExternallyManagedExplanation);
        return this;
    }

    /// <summary>Says the daemon is hosted here but stopped.</summary>
    public FakeProjectionDataService WithStoppedDaemon()
    {
        Daemon = new DaemonStatus(DaemonHostingState.Hosted, false, "Solo", [], false, null, "The async daemon is hosted in this process.");
        return this;
    }

    /// <summary>
    /// Says the daemon here has an agent for <paramref name="shardName" /> in <paramref name="status" /> - one started by
    /// hand during a pause, or one an error paused (M7: what Stop has to stop, and what Start would leave as it is).
    /// </summary>
    public FakeProjectionDataService WithAgentHere(string shardName, string status = "Running")
    {
        Daemon = Daemon with { Agents = [.. Daemon.Agents, new DaemonAgentInfo(shardName, status, 0, HighWaterMark)] };
        return this;
    }

    /// <summary>Says which coordinator runs the daemon here, and how it divides the shards (M7).</summary>
    public FakeProjectionDataService WithCoordination(
        DaemonCoordination coordination,
        DaemonDistribution distribution = DaemonDistribution.Unknown,
        IReadOnlyDictionary<string, bool>? leadership = null)
    {
        Daemon = Daemon with
        {
            Coordination = coordination,
            Distribution = distribution,
            Leadership = leadership ?? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase),
        };

        return this;
    }

    /// <summary>Says how often this store's coordinator restarts the agents it finds missing.</summary>
    /// <param name="milliseconds">The store's <c>LeadershipPollingTime</c>.</param>
    public FakeProjectionDataService WithLeadershipPollingTime(int milliseconds)
    {
        Daemon = Daemon with { LeadershipPollingMilliseconds = milliseconds };
        return this;
    }

    /// <summary>
    /// How many times anything read the projections.
    /// </summary>
    /// <remarks>
    /// <see cref="GetSummaryAsync" /> goes through <see cref="GetProjectionsAsync" />, so this counts
    /// both - which is what lets a test assert that a page did <em>not</em> ask. That matters because
    /// every Marten call behind these answers opens with <c>EnsureStorageExistsAsync</c>, and a page that
    /// asked about a database with no event tables would be applying a migration to draw a tile.
    /// </remarks>
    public int Reads { get; private set; }

    /// <inheritdoc />
    public Task<ProjectionsView> GetProjectionsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Reads++;

        if (Failure is not null)
        {
            return Task.FromException<ProjectionsView>(Failure);
        }

        List<ShardProgress> sorted = [.. progress.OrderByDescending(x => x.Lag).ThenBy(x => x.ShardName, StringComparer.OrdinalIgnoreCase)];

        return Task.FromResult(
            new ProjectionsView(projections, sorted, Daemon, HighWaterMark, DateTimeOffset.UnixEpoch, HasEventStore, DatabaseId)
            {
                Trends = Trends,
                LagHistories = LagHistories,
                Thresholds = Thresholds,
                Orphans = Orphans,
            });
    }

    /// <summary>The page's own histories the view carries - what the real service builds from its own samples (M2).</summary>
    public Dictionary<string, ShardLagHistory> LagHistories { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The thresholds that apply, as the view carries them; <see langword="null" /> draws no list.</summary>
    public ProjectionThresholds? Thresholds { get; set; }

    /// <summary>The start floor <see cref="DescribeRebuildAsync" /> reports - <see langword="null" />, a Marten below 9.52.</summary>
    public RebuildFloor? RebuildFloor { get; set; }

    /// <summary>The trends the view carries - what the real service judges from the advisor's samples behind the database gate.</summary>
    public Dictionary<string, ShardTrend> Trends { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    /// <remarks>
    /// Catches like the real one does. "Could not report" is a value on this record rather than an
    /// exception (plan section 4.8), and a fake that threw instead would let a caller pass a test by
    /// handling something the product never raises.
    /// </remarks>
    public async Task<ProjectionSummary> GetSummaryAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ProjectionsView view;
        try
        {
            view = await GetProjectionsAsync(scope, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new ProjectionSummary(
                0, 0, 0, null, 0, 0,
                new DaemonStatus(DaemonHostingState.NotHostedInThisProcess, false, "Unknown", [], false, null, exception.Message),
                exception.Message);
        }

        ShardProgress? worst = view.Progress.Count > 0 ? view.Progress[0] : null;

        return new ProjectionSummary(
            view.Projections.Count,
            view.Projections.Count(x => x.IsAsync),
            worst?.Lag ?? 0,
            worst is { Lag: > 0 } ? worst.ShardName : null,
            view.Progress.Count(x => x.IsPaused),
            view.Progress.Count(x => x.HasFailed),
            view.Daemon,
            null,
            view.HighWaterMark,
            view.Progress);
    }

    /// <inheritdoc />
    public Task<RebuildScope> DescribeRebuildAsync(StudioScope scope, string projectionName, CancellationToken cancellationToken = default)
    {
        Calls.Add("Describe:" + projectionName);

        ProjectionInfo projection = projections.First(x => x.Name == projectionName);

        return Task.FromResult(new RebuildScope(
            projectionName,
            RebuildFloor?.EventsToReplay(HighWaterMark) ?? HighWaterMark,
            projection.ShardNames,
            ["studio_sample.mt_doc_" + projectionName.ToLowerInvariant()],
            projection.Lifecycle));
    }

    /// <inheritdoc />
    public async Task<IDisposable> SubscribeToLiveStateAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        Subscriptions++;

        if (SubscribeGate is { } gate)
        {
            await gate.Task.Bounded();
        }

        return new Lease(this);
    }

    /// <summary>When set, <see cref="SubscribeToLiveStateAsync" /> waits for it: a test that leaves the page during the subscription.</summary>
    public TaskCompletionSource? SubscribeGate { get; set; }

    private sealed class Lease : IDisposable
    {
        private readonly FakeProjectionDataService owner;

        public Lease(FakeProjectionDataService owner) => this.owner = owner;

        public void Dispose() => owner.Releases++;
    }
}
