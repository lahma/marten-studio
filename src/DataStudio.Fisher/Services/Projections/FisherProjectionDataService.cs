using Fisher;


using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Live;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Services;
using DataStudio.StoreKit.Services.Projections;
using DataStudio.StoreKit.Services.Settings;

namespace DataStudio.Fisher.Services.Projections;

/// <summary>
/// What the projections screen reads about a Fisher store and what it can ask of the application's own daemon: the static model, the progress, the daemon card, the rebuild dialog, the controls and
/// the progression corrections.
/// </summary>
/// <remarks>
/// <para>
/// Three sources, in this order. The <b>static model</b> comes from the store's options (<see cref="FisherProjectionModel" />) and is the list: a projection that has never run still has a row.
/// <b>Progress</b> comes from the file - the studio's own reads of <c>fi_event_progression</c> and of the events table's last sequence, through <see cref="FisherProgressionQueries" /> on the SQLite
/// module's guarded read-only connection (D52) - and is true whether or not a daemon is hosted here. <b>Live state</b> comes from the in-process daemon's tracker and only refines the numbers
/// between polls.
/// </para>
/// <para>
/// <b>The file half is never read through Fisher's own calls</b>: the progress API and the high-water preview open a Fisher connection and ensure the event storage, so a page on a timer would
/// create the event tables of a file that never had any (D54). A file with no event tables is <see cref="ProjectionsView.HasEventStore" /> false, which is a value.
/// </para>
/// <para>
/// Every method resolves its scope first, so a store, file or tenant the visitor may not have is refused before anything is touched, and every mutating method is
/// <c>Require</c> → resolve with the capability → do → audit, written on failure as well as on success (<see cref="FisherWriteGate" />, hard rule 5). The daemon is only reached through
/// <see cref="FisherDaemonAccessor" />, and only the calls of <see cref="FisherProjectionControl" /> and <see cref="FisherProgressionService" /> change anything.
/// </para>
/// </remarks>
internal sealed partial class FisherProjectionDataService : IProjectionDataService
{
    /// <summary>The most progression rows one read brings back: a store has a row per projection shard, and the page draws every one.</summary>
    internal const int MaxProgressionRows = 10_000;

    /// <summary>What a failure rehydrated from the progression table calls its exception type: the names were never persisted.</summary>
    private const string UnknownExceptionType = "Unknown";

    /// <summary>The interval the studio judges a shard's quiet by: Fisher has no health advisor, so the one an advisor would sample at by default.</summary>
    private static readonly TimeSpan HealthInterval = TimeSpan.FromSeconds(60);

    private readonly FisherScope scopes;
    private readonly FisherWriteGate gate;
    private readonly FisherReadSession reads;
    private readonly FisherReach reach;
    private readonly FisherDaemonAccessor daemons;
    private readonly FisherLiveState liveState;
    private readonly StudioSnapshotCache cache;
    private readonly IStoreSettings settings;
    private readonly StudioAuthorization authorization;
    private readonly StudioActionLog audit;
    private readonly IServiceProvider services;
    private readonly ILogger<FisherProjectionDataService> logger;

    // The kit's singletons: the detached operations, the pause this process issued and the lag samples.
    private readonly StudioOperationTracker operations;
    private readonly DaemonControlState controlState;
    private readonly ProjectionLagHistory lagHistory;

    /// <param name="scopes">The typed resolver.</param>
    /// <param name="gate">The write front door.</param>
    /// <param name="reads">The guarded read.</param>
    /// <param name="reach">What a call that changes a whole file reaches.</param>
    /// <param name="daemons">The way to the application's coordinator.</param>
    /// <param name="liveState">The latest shard states the daemon published.</param>
    /// <param name="cache">The single-flight snapshot cache.</param>
    /// <param name="settings">The module's settings.</param>
    /// <param name="authorization">The policies.</param>
    /// <param name="audit">The audit ring and log.</param>
    /// <param name="operations">The kit's detached operations: a rebuild outlives the circuit that started it.</param>
    /// <param name="controlState">The kit's record of which coordinators this process has paused.</param>
    /// <param name="lagHistory">The kit's lag samples.</param>
    /// <param name="services">The container the store's event store is found in.</param>
    /// <param name="logger">The log.</param>
    public FisherProjectionDataService(
        FisherScope scopes,
        FisherWriteGate gate,
        FisherReadSession reads,
        FisherReach reach,
        FisherDaemonAccessor daemons,
        FisherLiveState liveState,
        StudioSnapshotCache cache,
        IStoreSettings settings,
        StudioAuthorization authorization,
        StudioActionLog audit,
        StudioOperationTracker operations,
        DaemonControlState controlState,
        ProjectionLagHistory lagHistory,
        IServiceProvider services,
        ILogger<FisherProjectionDataService> logger)
    {
        this.scopes = scopes;
        this.gate = gate;
        this.reads = reads;
        this.reach = reach;
        this.daemons = daemons;
        this.liveState = liveState;
        this.cache = cache;
        this.settings = settings;
        this.authorization = authorization;
        this.audit = audit;
        this.operations = operations;
        this.controlState = controlState;
        this.lagHistory = lagHistory;
        this.services = services;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task<ProjectionsView> GetProjectionsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        return await ViewAsync(resolved, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The projections view of a scope that has resolved.</summary>
    private async Task<ProjectionsView> ViewAsync(FisherResolvedScope resolved, CancellationToken cancellationToken, bool withLagHistories = true)
    {
        // The file read is shared; the daemon and the tracker are in-process and are read fresh, so a start or a stop shows on the next render rather than a second later.
        StoredProjections stored = await cache
            .GetAsync(CacheKey(resolved, "projections"), token => ReadStoredAsync(resolved, token), cancellationToken)
            .ConfigureAwait(false);

        DaemonStatus daemon = await DescribeDaemonAsync(resolved, stored.Projections, cancellationToken).ConfigureAwait(false);

        List<ShardProgress> merged = MergeProgress(resolved, stored);

        // The orphans are not shards: their lag only grows, so they are carried apart and never sort to the top.
        IReadOnlyList<ShardProgress> progress = [.. merged.Where(static x => x.IsRegistered)];

        OrphanedProgression orphans = await OrphansAsync(resolved, merged, cancellationToken).ConfigureAwait(false);

        return new ProjectionsView(stored.Projections, progress, daemon, stored.HighWaterMark, stored.ReadAt, stored.HasEventStore, resolved.File.Identity)
        {
            LagHistories = withLagHistories ? LagHistoriesOf(resolved, daemon, progress) : ProjectionsView.Empty.LagHistories,
            Thresholds = withLagHistories ? ThresholdsOf(resolved.Store) : null,
            TenantPartitionedEvents = false,
            DatabaseAutoCreate = AutoCreateOf(resolved),
            Orphans = orphans,
        };
    }

    /// <inheritdoc />
    public async Task<ProjectionSummary> GetSummaryAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(scope);

            FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
            ProjectionsView view = await ViewAsync(resolved, cancellationToken, withLagHistories: false).ConfigureAwait(false);

            ShardProgress? worst = view.Progress.Count > 0 ? view.Progress[0] : null;

            return new ProjectionSummary(
                view.Projections.Count,
                view.Projections.Count(static x => x.IsAsync),
                worst?.Lag ?? 0,
                worst is { Lag: > 0 } ? worst.ShardName : null,
                view.Progress.Count(static x => x.IsPaused),
                view.Progress.Count(static x => x.HasFailed),
                view.Daemon,
                null,
                view.HighWaterMark,
                view.Progress);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // "Cannot report" is a value the Overview draws differently from zero, and the sentence is the studio's: never the failure's own words.
            string reason = FisherWords.SummaryUnreadable(exception.GetType().Name);

            return new ProjectionSummary(
                0, 0, 0, null, 0, 0,
                new DaemonStatus(DaemonHostingState.NotHostedInThisProcess, false, "Unknown", [], false, null, reason),
                reason);
        }
    }

    /// <inheritdoc />
    public async Task<RebuildScope> DescribeRebuildAsync(StudioScope scope, string projectionName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        ISubscriptionSource source = FisherProjectionModel.FindSource(resolved.Store, projectionName)
            ?? throw UnknownProjection(projectionName);

        // The same reads the page's own numbers come from, and for the same reason: describing a rebuild must not be the thing that creates an event store (D54). A file that has none has nothing
        // to replay, which is honestly zero.
        (long highWaterMark, IReadOnlyList<ProjectionFloorRow>? floors) = await reads
            .ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    long mark = ReadHighWaterMark(connection, schema) ?? 0;

                    FisherStatement? statement = FisherProgressionQueries.BuildFloors(schema, source.Name);
                    IReadOnlyList<ProjectionFloorRow>? rows = statement is null
                        ? null
                        : FisherReads.Rows(connection, statement, static record => new ProjectionFloorRow(record.Text("tenant_id") ?? string.Empty, record.Long("floor") ?? 0));

                    return (mark, rows);
                },
                cancellationToken)
            .ConfigureAwait(false);

        RebuildFloor floor = RebuildFloor.From(floors);

        return new RebuildScope(
            source.Name,
            floor.EventsToReplay(highWaterMark),
            [.. FisherProjectionModel.ShardIdentities(source)],
            [.. FisherProjectionModel.TablesFor(resolved.Store, source, settings.IsDocumentTypeVisible)],
            source.Lifecycle,
            settings.RebuildShardTimeout)
        {
            Floor = floor,
            ErrorPolicy = FisherDaemonAccessor.Read(() => ErrorPolicyOf(resolved.Store), null),
        };
    }

    /// <inheritdoc />
    public async Task<IDisposable> SubscribeToLiveStateAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
        FisherDaemonHosting hosting = await daemons.ForScopeAsync(resolved, cancellationToken).ConfigureAwait(false);

        // No daemon here means no tracker to observe: the page falls back to what the file says, which is what it was reading anyway.
        return hosting.TryGetDaemon(out IProjectionDaemon? daemon) && FisherDaemonAccessor.TrackerOf(daemon) is { } tracker
            ? liveState.Subscribe(resolved.StoreKey, resolved.File.Identity, tracker)
            : NullLease.Instance;
    }

    /// <inheritdoc />
    public async Task<HighWaterExplanation> ExplainHighWaterAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        // Resolved like every sibling: the store, file and tenant a visitor may address is decided in one place.
        _ = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        // A refusal is a value: Fisher numbers its events from the table's own key and a SQLite file has no sessions or locks to ask, so there is nothing to put to anybody.
        return new HighWaterExplanation { Unavailable = FisherWords.HighWaterNotExplained };
    }

    /// <inheritdoc />
    public StudioOperation? FindOperation(string? operationId) => operations.Find(operationId);

    /// <inheritdoc />
    public async Task<IReadOnlyList<StudioOperation>> RunningOperationsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        FisherResolvedScope resolved = await scopes.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        return operations.RunningFor(resolved.StoreKey, resolved.File.Identity);
    }

    // ------------------------------------------------------------------------------------------------
    // Reading
    // ------------------------------------------------------------------------------------------------

    private async Task<StoredProjections> ReadStoredAsync(FisherResolvedScope resolved, CancellationToken cancellationToken)
    {
        List<ProjectionInfo> projections = FisherProjectionModel.RegisteredProjectionsOf(resolved.Store);

        // One connection for both numbers, on the file the scope resolved: never the progress API or the high-water preview, which ensure the event storage before they read (D54).
        (List<FisherProgressionRow> rows, long? highWaterMark, bool hasEventStore) = await reads
            .ReadAsync(
                resolved,
                (connection, schema) =>
                {
                    FisherStatement? statement = FisherProgressionQueries.BuildRows(schema, MaxProgressionRows);
                    List<FisherProgressionRow> found = statement is null ? [] : FisherReads.Rows(connection, statement, FisherProgressionQueries.Read);

                    return (found, ReadHighWaterMark(connection, schema), schema.Events.Created || schema.Progression.Created);
                },
                cancellationToken)
            .ConfigureAwait(false);

        List<FisherProgressionRow> kept = [.. rows.Where(static x => !FisherProjectionModel.IsBookkeepingRow(x.Name))];

        DateTimeOffset readAt = DateTimeOffset.UtcNow;

        // The screen's own samples, from this read - which the snapshot cache shares between every circuit and runs once per time-to-live - and from no read of their own.
        if (highWaterMark is { } mark)
        {
            HashSet<string> charted = new(
                projections.Where(static x => x.IsAsync).SelectMany(static x => x.ShardNames.Concat(x.MemberShardNames)),
                StringComparer.OrdinalIgnoreCase);

            lagHistory.Append(
                resolved.StoreKey,
                resolved.File.Identity,
                readAt,
                mark,
                kept.Where(x => charted.Contains(x.Name)).Select(static x => (x.Name, x.LastSeqId)),
                lagHistory.SpacingFor(settings.RefreshInterval));
        }

        Dictionary<string, FisherProgressionRow> byName = new(StringComparer.OrdinalIgnoreCase);

        foreach (FisherProgressionRow row in kept)
        {
            byName.TryAdd(row.Name, row);
        }

        return new StoredProjections(projections, [.. kept.Select(ToShardState)], highWaterMark ?? 0, hasEventStore, readAt, byName);
    }

    /// <summary>The highest sequence of the events table, or <see langword="null" /> when the file has no events table to have one.</summary>
    private static long? ReadHighWaterMark(SqliteConnection connection, FisherSchema schema)
    {
        FisherStatement? statement = FisherEventQueries.BuildLastSequence(schema, null);

        if (statement is null)
        {
            return null;
        }

        return FisherReads.Scalar(connection, statement) switch
        {
            null => 0,
            long value => value,
            { } other => Convert.ToInt64(other, System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    /// <summary>The shard the page draws from one progression row, as the daemon's own selector reads it.</summary>
    private static ShardState ToShardState(FisherProgressionRow row) =>
        new(row.Name, row.LastSeqId)
        {
            LastHeartbeat = row.Heartbeat,
            AgentStatus = row.AgentStatus,
            PauseReason = row.PauseReason,
            RunningOnNode = int.TryParse(row.RunningOnNode, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int node) ? node : null,
            Failure = BuildFailure(row),
        };

    /// <summary>The classified failure a row carries: <c>failure_category</c> is the presence flag and <c>pause_reason</c> is both message and detail.</summary>
    private static ShardFailure? BuildFailure(FisherProgressionRow row)
    {
        if (row.FailureCategory is not { Length: > 0 } category || !Enum.TryParse(category, out ShardFailureCategory parsed))
        {
            return null;
        }

        string detail = row.PauseReason ?? string.Empty;

        return new ShardFailure
        {
            Category = parsed,
            ExceptionType = UnknownExceptionType,
            RootExceptionType = UnknownExceptionType,
            Message = detail,
            Detail = detail,
            OccurredAt = row.Heartbeat ?? default,
            Event = row.FailureEventSequence is { } sequence
                ? new EventFailureDetails { Sequence = sequence, EventTypeName = row.FailureEventType, TenantId = row.FailureEventTenantId }
                : null,
        };
    }

    private List<ShardProgress> MergeProgress(FisherResolvedScope resolved, StoredProjections stored) =>
        LagThresholdResolver.Apply(
            MergeProgress(
                stored.Projections,
                stored.Progress,
                liveState.Latest(resolved.StoreKey, resolved.File.Identity),
                stored.HighWaterMark,
                stored.Rows,
                FisherProjectionModel.ClassifierFor(stored.Projections, FisherProjectionModel.AsyncShardsOf(resolved.Store))),
            settings.ProjectionLagThresholds);

    /// <summary>
    /// The shard rows the page draws, from three sources - each projection's own shards, a composite's members, and the rows nothing registered claims - with every shard name exactly once (the page
    /// keys its rows by the name, and two siblings with one key end the circuit).
    /// </summary>
    internal static List<ShardProgress> MergeProgress(
        IReadOnlyList<ProjectionInfo> projections,
        IReadOnlyList<ShardState> stored,
        IReadOnlyDictionary<string, ShardState> live,
        long highWaterMark,
        IReadOnlyDictionary<string, FisherProgressionRow>? rows,
        ProgressionRowClassifier? classifier = null)
    {
        ArgumentNullException.ThrowIfNull(projections);
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(live);

        Dictionary<string, ShardState> byShard = new(StringComparer.OrdinalIgnoreCase);

        foreach (ShardState row in stored)
        {
            if (row.ShardName is { Length: > 0 } name && !FisherProjectionModel.IsBookkeepingRow(name))
            {
                byShard[name] = row;
            }
        }

        List<ShardProgress> progress = [];
        HashSet<string> rendered = new(StringComparer.OrdinalIgnoreCase);

        // Inline and live projections have no daemon shard: the async daemon never runs them.
        ProjectionInfo[] daemonRun = [.. projections.Where(static x => x.IsAsync)];

        // Pass one: every projection's own shards.
        foreach (ProjectionInfo projection in daemonRun)
        {
            foreach (string shardName in projection.ShardNames)
            {
                if (rendered.Add(shardName))
                {
                    progress.Add(Build(shardName, projection.Name, byShard.GetValueOrDefault(shardName), live.GetValueOrDefault(shardName), highWaterMark, isRegistered: true, rows?.GetValueOrDefault(shardName)));
                }
            }
        }

        // Pass two: a composite's members, which record rows of their own that its agent advances in its own batch: the composite's, drawn under it, and not agents.
        foreach (ProjectionInfo projection in daemonRun)
        {
            foreach (string memberName in projection.MemberShardNames)
            {
                if (byShard.GetValueOrDefault(memberName) is { } memberRow && rendered.Add(memberName))
                {
                    progress.Add(Build(memberName, projection.Name, memberRow, live.GetValueOrDefault(memberName), highWaterMark, isRegistered: true, rows?.GetValueOrDefault(memberName))
                        with { IsCompositeMember = true });
                }
            }
        }

        // Rows the file has that the configuration does not: a projection removed from the host's registration still has progress, and hiding it would hide the reason something reads as stale.
        // They are marked rather than mixed in, so the view carries them as orphans.
        foreach (KeyValuePair<string, ShardState> orphan in byShard)
        {
            if (rendered.Add(orphan.Key))
            {
                progress.Add(Build(orphan.Key, FisherProjectionModel.ProjectionNameOf(orphan.Key), orphan.Value, live.GetValueOrDefault(orphan.Key), highWaterMark, isRegistered: false, rows?.GetValueOrDefault(orphan.Key))
                    with { Classification = classifier?.Classify(orphan.Key) });
            }
        }

        progress.Sort(static (left, right) =>
        {
            int byLag = right.Lag.CompareTo(left.Lag);
            return byLag != 0 ? byLag : string.Compare(left.ShardName, right.ShardName, StringComparison.OrdinalIgnoreCase);
        });

        return progress;
    }

    private static ShardProgress Build(
        string shardName,
        string projectionName,
        ShardState? stored,
        ShardState? live,
        long highWaterMark,
        bool isRegistered,
        FisherProgressionRow? row)
    {
        // The tracker is ahead of the file by design: it publishes as the shard advances, and the progression row is written in the same transaction as the projected documents. Take whichever
        // sequence is higher and say which one it was.
        bool useLive = live is not null && (stored is null || live.Sequence >= stored.Sequence);
        ShardState? state = useLive ? live : stored;

        return new ShardProgress(
            shardName,
            projectionName,
            state?.Sequence ?? 0,
            highWaterMark,
            Blank(state?.AgentStatus),
            Blank(state?.PauseReason),
            Describe(state?.Failure),
            state?.LastAdvanced,
            state?.SkippedEventsCount,
            Blank(state?.TenantId),
            stored is not null,
            useLive && live is not null,
            isRegistered,
            row?.LastUpdated,
            row?.LastUpdated is { } updated ? DateTimeOffset.UtcNow - updated : null,
            row?.WarningBehindThreshold,
            row?.CriticalBehindThreshold);
    }

    /// <summary>
    /// The progression rows nothing this store registers advances, counted for everyone the scope admits and named only for a visitor the store policy allows for the file as a whole: a row is the
    /// file's bookkeeping, named by the projection that wrote it.
    /// </summary>
    private async Task<OrphanedProgression> OrphansAsync(FisherResolvedScope resolved, IReadOnlyList<ShardProgress> merged, CancellationToken cancellationToken)
    {
        List<ShardProgress> orphans = [.. OrphanRowsOf(merged)];

        if (orphans.Count == 0)
        {
            return OrphanedProgression.None;
        }

        bool wholeFile = resolved.TenantId is null
            || await authorization.IsAuthorizedAsync(new StudioScope(resolved.StoreKey, resolved.File.Identity, null), capability: null, cancellationToken).ConfigureAwait(false);

        if (!wholeFile)
        {
            return new OrphanedProgression(orphans.Count, [], OrphanWording.NamesWithheld);
        }

        return new OrphanedProgression(
            orphans.Count,
            [
                .. orphans
                    .OrderBy(static x => x.ShardName, StringComparer.Ordinal)
                    .Select(x =>
                    {
                        ProgressionRowClass row = x.Classification ?? new ProgressionRowClass(ProgressionRowKind.Orphan, Reason: OrphanReason.NoSuchProjection);

                        // Fisher's removal also deletes the slice index and the parked identities of the version the name belongs to: a row of a registered projection at its registered version has no Remove.
                        bool reachesAProjection = FisherProjectionModel.RemovalReachesALiveProjection(row);

                        return new OrphanedProgressionRow(
                            x.ShardName,
                            x.Sequence,
                            x.LastProgress,
                            row.Reason ?? OrphanReason.NoSuchProjection,
                            OrphanWording.Explain(FisherStoreText.Instance, x.ShardName, row)
                                + (reachesAProjection ? " " + FisherWords.OrphanNotOfferedLiveProjection(StudioLogValue.Cap(row.Projection) ?? string.Empty) : string.Empty),
                            row.TenantId,
                            row.ReadByDaemon,
                            // The statements for a migration are the host's own to write; the studio prints the call, which is what its Remove button runs.
                            null,
                            row.ReadByDaemon || reachesAProjection ? null : FisherStoreText.Instance.OrphanRemovalCall(x.ShardName));
                    }),
            ]);
    }

    internal static IEnumerable<ShardProgress> OrphanRowsOf(IReadOnlyList<ShardProgress> merged) =>
        merged.Where(static x => !x.IsRegistered && x.Classification is null or { Kind: ProgressionRowKind.Orphan });

    /// <summary>Each registered shard's history from the screen's own samples, judged with what is known here of the daemon. Memory only - never a read.</summary>
    private Dictionary<string, ShardLagHistory> LagHistoriesOf(FisherResolvedScope resolved, DaemonStatus daemon, IReadOnlyList<ShardProgress> progress)
    {
        Dictionary<string, ShardLagHistory> histories = new(StringComparer.OrdinalIgnoreCase);

        string storeKey = resolved.StoreKey;
        string databaseId = resolved.File.Identity;
        TimeSpan spacing = lagHistory.SpacingFor(settings.RefreshInterval);
        IReadOnlyList<StudioOperation> running = operations.RunningFor(storeKey, databaseId);

        foreach (ShardProgress shard in progress)
        {
            if (!shard.IsRegistered || !shard.HasProgressRow)
            {
                continue;
            }

            IReadOnlyList<LagPoint> points = lagHistory.Read(storeKey, databaseId, shard.ShardName);

            if (points.Count == 0)
            {
                continue;
            }

            StudioOperation? rebuild = running.FirstOrDefault(x =>
                string.Equals(x.Kind, "Rebuild", StringComparison.Ordinal)
                && string.Equals(x.Target, shard.ProjectionName, StringComparison.OrdinalIgnoreCase));

            ShardLagContext context = new(
                spacing,
                Rebuilding: rebuild is not null || daemon.IsRebuildingHere(shard.ProjectionName),
                RebuildStartedAt: rebuild?.StartedAt,
                PausedByStudio: daemon.IsPausedByStudio,
                AgentStatusHere: daemon.IsHostedHere
                    ? daemon.Agents.FirstOrDefault(x => string.Equals(x.ShardName, shard.ShardName, StringComparison.OrdinalIgnoreCase))?.Status
                    : null,
                WarningThreshold: shard.WarningThreshold,
                CriticalThreshold: shard.CriticalThreshold,
                ThresholdsFromOption: shard.ThresholdsFromOption);

            histories[shard.ShardName] = ShardLagHistory.Build(shard.ShardName, points, context);
        }

        return histories;
    }

    private ProjectionThresholds ThresholdsOf(IDocumentStore store) =>
        new(
            FisherDaemonAccessor.Read(() => store.Options.Projections.SlowPollingTime, TimeSpan.FromSeconds(1)),
            HealthInterval >= settings.RefreshInterval ? HealthInterval : settings.RefreshInterval,
            lagHistory.SpacingFor(settings.RefreshInterval));

    /// <summary>The file's <c>AutoCreate</c>, by name - what an advance's or a correction's storage check runs under - or <see langword="null" /> when it was not read.</summary>
    private static string? AutoCreateOf(FisherResolvedScope resolved) =>
        FisherDaemonAccessor.Read<string?>(
            () => (resolved.File.FixedDatabase?.AutoCreate ?? resolved.Store.Options.AutoCreateSchemaObjects).ToString(),
            null);

    /// <summary>What a rebuild and the continuous agents do with an event that fails, from the store's options; memory only.</summary>
    private static RebuildErrorPolicy ErrorPolicyOf(IDocumentStore store)
    {
        ErrorHandlingOptions rebuild = store.Options.Projections.RebuildErrors;
        ErrorHandlingOptions continuous = store.Options.Projections.Errors;

        return new RebuildErrorPolicy(
            new SkippedErrors(rebuild.SkipApplyErrors, rebuild.SkipUnknownEvents, rebuild.SkipSerializationErrors),
            new SkippedErrors(continuous.SkipApplyErrors, continuous.SkipUnknownEvents, continuous.SkipSerializationErrors))
        {
            ContinuousParks = new SkippedErrors(
                FisherErrorParking.ParksApply(continuous),
                false,
                FisherErrorParking.ParksSerialization(continuous)),
        };
    }

    private async Task<DaemonStatus> DescribeDaemonAsync(FisherResolvedScope resolved, IReadOnlyList<ProjectionInfo> projections, CancellationToken cancellationToken)
    {
        FisherDaemonHosting hosting = await daemons.ForScopeAsync(resolved, cancellationToken).ConfigureAwait(false);

        string mode = ModeOf(resolved.Store, hosting);
        int drain = StopAndDrainMillisecondsOf(resolved.Store);
        IReadOnlyList<string> databases = await VisibleDatabasesAsync(resolved, cancellationToken).ConfigureAwait(false);

        // What this process itself paused, which is the only pause anybody can honestly report: the coordinator has PauseAsync and ResumeAsync and no public flag between them.
        StudioDaemonPause? pause = controlState.Find(resolved.StoreKey);

        if (!hosting.TryGetDaemon(out IProjectionDaemon? daemon))
        {
            // Not hosted here, or run by an external system: the state the accessor settled on, carried through as it is, so the card can tell the two apart.
            return new DaemonStatus(hosting.State, false, mode, [], false, null, hosting.Explanation, PausedByStudio: null, CoordinatedDatabases: databases, StopAndDrainMilliseconds: drain);
        }

        (bool isRunning, bool hasAnyPaused, DateTimeOffset? lastPolled, List<DaemonAgentInfo> agents) = FisherDaemonAccessor.CardOf(daemon, out List<string> rebuilding, projections);

        return new DaemonStatus(
            DaemonHostingState.Hosted,
            isRunning,
            mode,
            agents,
            hasAnyPaused,
            lastPolled,
            hosting.Explanation,
            pause,
            CoordinatedDatabases: databases,
            RebuildingProjections: rebuilding,
            StopAndDrainMilliseconds: drain)
        {
            Coordination = hosting.Coordination,
            Distribution = DaemonDistribution.Unknown,
        };
    }

    private static string ModeOf(IDocumentStore store, FisherDaemonHosting hosting) =>
        hosting.Coordinator is not null && FisherDaemonAccessor.IsFisherCoordinator(hosting.Coordinator)
            ? nameof(DaemonMode.Solo)
            : FisherDaemonAccessor.ModeOf(store)?.ToString() ?? "Unknown";

    /// <summary>How long a stopping shard may take to finish its page, in milliseconds; zero when the daemon applies no bound.</summary>
    private static int StopAndDrainMillisecondsOf(IDocumentStore store)
    {
        TimeSpan timeout = FisherDaemonAccessor.Read(() => store.Options.Projections.StopAndDrainTimeout, TimeSpan.FromSeconds(5));

        return timeout > TimeSpan.Zero ? (int) Math.Clamp(Math.Ceiling(timeout.TotalMilliseconds), 1, int.MaxValue) : 0;
    }

    /// <summary>The files of this store the visitor may address, of those a pause would reach: a dialog that named a file the visitor may not address would be telling them it exists.</summary>
    private async Task<IReadOnlyList<string>> VisibleDatabasesAsync(FisherResolvedScope resolved, CancellationToken cancellationToken)
    {
        IReadOnlyList<FisherFile> files;

        try
        {
            files = await reach.FilesOfAsync(resolved, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [resolved.File.Identity];
        }

        if (!authorization.IsEnabled)
        {
            return [.. files.Select(static x => x.Identity)];
        }

        List<string> visible = [];

        foreach (FisherFile file in files)
        {
            if (await authorization.IsAuthorizedAsync(new StudioScope(resolved.StoreKey, file.Identity, null), null, cancellationToken).ConfigureAwait(false))
            {
                visible.Add(file.Identity);
            }
        }

        return visible;
    }

    // ------------------------------------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------------------------------------

    /// <summary>The refusal for a projection name this store has none of: the name as it was asked for, escaped and bounded, because the message is audited and rendered whole.</summary>
    internal static KeyNotFoundException UnknownProjection(string projectionName) =>
        new StudioUnknownNameException(FisherWords.UnknownProjection(StudioLogValue.Cap(projectionName) ?? string.Empty));

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>A shard failure as one sentence, which is all a table cell can hold.</summary>
    private static string? Describe(ShardFailure? failure)
    {
        if (failure is null)
        {
            return null;
        }

        string message = Blank(failure.Message) ?? Blank(failure.ExceptionType) ?? "failed";
        return Blank(failure.ExceptionType) is { } type ? $"{type}: {message}" : message;
    }

    /// <summary>Every cached read of one file, every tenant's: the store's registered key and the file's own identity, as the scope resolved to them.</summary>
    private static string CachePrefix(FisherResolvedScope resolved) => StorePrefix(resolved) + resolved.File.Identity + "|";

    /// <summary>Every cached read of every file of the store: what an operation that reaches them all invalidates.</summary>
    private static string StorePrefix(FisherResolvedScope resolved) => resolved.StoreKey + "|";

    private static string CacheKey(FisherResolvedScope resolved, string query) => CachePrefix(resolved) + (resolved.TenantId ?? string.Empty) + "|" + query;

    /// <summary>What the file said, before the tracker and the daemon are consulted.</summary>
    private sealed record StoredProjections(
        IReadOnlyList<ProjectionInfo> Projections,
        IReadOnlyList<ShardState> Progress,
        long HighWaterMark,
        bool HasEventStore,
        DateTimeOffset ReadAt,
        IReadOnlyDictionary<string, FisherProgressionRow>? Rows = null);

    /// <summary>The lease handed out when there is no tracker to watch.</summary>
    private sealed class NullLease : IDisposable
    {
        public static NullLease Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}
