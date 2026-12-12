
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;

using Marten;
using Marten.Events.Projections;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Live;
using DataStudio.Marten.Services.Projections;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Services.Health.Checks;

/// <summary>What the store's configuration says about its daemon - configuration only, no connection.</summary>
/// <param name="EventSchema">The event store's schema.</param>
/// <param name="TenantPartitionedEvents"><c>Events.UseTenantPartitionedEvents</c>.</param>
/// <param name="ExtendedProgressionTracking"><c>Events.EnableExtendedProgressionTracking</c>.</param>
/// <param name="AsyncMode">The daemon mode this process was configured with.</param>
/// <param name="SlowPollingTime">How often an idle high-water agent polls.</param>
/// <param name="StaleSequenceThreshold">How long the detector waits on a gap before it asks whether it is dead.</param>
/// <param name="StopAndDrainTimeout">How long a stopping shard may take to finish the page it is processing.</param>
/// <param name="DaemonLockId">The base of every leadership lock id.</param>
/// <param name="SkipStaleGapsCap"><c>Projections.SkipStaleGapsDespiteLiveTransactionsAfter</c>.</param>
/// <param name="UsesTransactionEvidence"><c>Projections.UseTransactionEvidenceForGapSkipping</c>.</param>
/// <param name="HasAsyncWork">Whether the store registers an async projection or a subscription.</param>
/// <param name="AsyncShards">Every async shard the daemon would run, by identity.</param>
/// <param name="LockKeys">Every leadership lock id this store's daemon could hold, whichever distributor runs it.</param>
/// <remarks>
/// <b>No heartbeat.</b> <c>mt_event_progression.heartbeat</c> is written when a shard's status changes, and JasperFx
/// documents it so; it is never read as a sign of life here, as K02 does not read it as one.
/// </remarks>
internal sealed record DaemonCheckConfiguration(
    string EventSchema,
    bool TenantPartitionedEvents,
    bool ExtendedProgressionTracking,
    DaemonMode AsyncMode,
    TimeSpan SlowPollingTime,
    TimeSpan StaleSequenceThreshold,
    TimeSpan StopAndDrainTimeout,
    int DaemonLockId,
    TimeSpan? SkipStaleGapsCap,
    bool UsesTransactionEvidence,
    bool HasAsyncWork,
    IReadOnlyList<string> AsyncShards,
    IReadOnlyList<long> LockKeys)
{
    /// <summary>
    /// What a check says, as its "not checked" reason, about a store that partitions its events by tenant: the
    /// high-water bookkeeping there is per tenant, Marten keeps no durable stuck-gap clock for it, and the store-global
    /// rows these checks read are not maintained.
    /// </summary>
    public const string TenantPartitionedReason =
        "This store partitions its events by tenant (Events.UseTenantPartitionedEvents), where every tenant has a high-water "
        + "mark of its own and Marten keeps no durable record of when one was pinned. The store-global high-water checks do "
        + "not apply to it.";

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<Type>> NoPublishedTypes =
        new Dictionary<string, IReadOnlyList<Type>>(StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlySet<string> NoHiddenProjections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The document types each projection writes, by projection name: what a finding that names a projection carries
    /// as its <see cref="HealthFinding.DocumentTypes" />, so a projection of a hidden type is never named.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Type>> PublishedTypes { get; init; } = NoPublishedTypes;

    /// <summary>
    /// The projections that write a document type <c>IsDocumentTypeVisible</c> hides - read at gather time, so an
    /// evaluator's prose (a note, not a finding) can leave them out too.
    /// </summary>
    public IReadOnlySet<string> HiddenProjections { get; init; } = NoHiddenProjections;

    /// <summary>
    /// The advisor's sampling interval (<c>EffectiveHealthInterval</c>) - how far apart its samples are, and so how long
    /// its history of <see cref="HealthHistory.Capacity" /> samples spans. D03 caps its window by it.
    /// </summary>
    public TimeSpan HealthInterval { get; init; } = TimeSpan.FromMinutes(1);

    private static readonly IReadOnlyDictionary<string, StoreLagThreshold> NoThresholds =
        new Dictionary<string, StoreLagThreshold>(StringComparer.Ordinal);

    /// <summary>
    /// <c>MartenOptions.ProjectionThresholds</c> as read at gather time: the host's lag thresholds by projection name,
    /// which win over a progression row's columns for D03's recorded series and D04's judgement (<see cref="LagThresholdResolver" />).
    /// </summary>
    public IReadOnlyDictionary<string, StoreLagThreshold> ProjectionThresholds { get; init; } = NoThresholds;

    /// <summary>The host's thresholds for the projection behind <paramref name="shard" />, or <see langword="null" /> when it set none.</summary>
    public StoreLagThreshold? ThresholdOptionFor(string shard) =>
        LagThresholdResolver.OptionFor(ProjectionThresholds, ProjectionOf(shard));

    /// <summary>The document types the projection behind <paramref name="shard" /> writes.</summary>
    public IReadOnlyList<Type> PublishedTypesOf(string shard) =>
        PublishedTypes.GetValueOrDefault(ProjectionOf(shard)) ?? [];

    /// <summary>Whether the projection behind <paramref name="shard" /> writes a hidden document type.</summary>
    public bool IsHidden(string shard) => HiddenProjections.Contains(ProjectionOf(shard));

    /// <summary>A shard's projection: <c>DailySales:All</c> and <c>DailySales:All:acme</c> are both <c>DailySales</c>.</summary>
    internal static string ProjectionOf(string shard)
    {
        int separator = shard.IndexOf(':', StringComparison.Ordinal);
        return separator > 0 ? shard[..separator] : shard;
    }

    /// <summary>Reads the configuration off the context's store.</summary>
    public static DaemonCheckConfiguration Read(HealthCheckContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IReadOnlyStoreOptions options = context.StoreOptions;
        IReadOnlyDaemonSettings daemon = options.Events.Daemon;
        string schema = options.Events.DatabaseSchemaName;

        int lockId = DaemonLockIdOf(options);
        ProjectionOptions? projections = daemon as ProjectionOptions;

        IReadOnlyList<ShardName> shards = AsyncShardsOf(context.Store);
        IReadOnlyDictionary<string, IReadOnlyList<Type>> published = PublishedTypesOf(context.Store);

        return new DaemonCheckConfiguration(
            schema,
            options.Events.UseTenantPartitionedEvents,
            options.Events.EnableExtendedProgressionTracking,
            daemon.AsyncMode,
            daemon.SlowPollingTime,
            daemon.StaleSequenceThreshold,
            daemon.StopAndDrainTimeout,
            lockId,
            projections?.SkipStaleGapsDespiteLiveTransactionsAfter,
            projections?.UseTransactionEvidenceForGapSkipping ?? true,
            DaemonAccessor.HasAsyncWork(context.Store),
            [.. shards.Select(static x => x.Identity).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            LockKeysFor(schema, shards, lockId))
        {
            HealthInterval = context.StudioOptions.EffectiveHealthInterval,
            ProjectionThresholds = LagThresholdResolver.From(context.Settings),
            PublishedTypes = published,
            HiddenProjections = new HashSet<string>(
                published.Where(x => x.Value.Any(type => !context.IsDocumentTypeVisible(type))).Select(static x => x.Key),
                StringComparer.OrdinalIgnoreCase),
        };
    }

    /// <summary>
    /// What every registered projection writes (<c>IProjectionSource.PublishedTypes()</c>), by projection name. A
    /// projection that will not describe itself writes nothing as far as this knows - and a subscription writes nothing.
    /// </summary>
    internal static IReadOnlyDictionary<string, IReadOnlyList<Type>> PublishedTypesOf(IDocumentStore store)
    {
        Dictionary<string, IReadOnlyList<Type>> published = new(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (ISubscriptionSource source in store.Options.Events.Projections())
            {
                published[source.Name] = ProjectionDataService.PublishedTypesOf(source);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A store that cannot list its projections names none of them either.
        }

        return published;
    }

    /// <summary>JasperFx's default <c>DaemonLockId</c>, for a settings object of another shape.</summary>
    internal const int DefaultDaemonLockId = 4444;

    /// <summary>The store's <c>Projections.DaemonLockId</c>: the base of every leadership lock id.</summary>
    internal static int DaemonLockIdOf(IReadOnlyStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.Events.Daemon is DaemonSettings settings ? settings.DaemonLockId : DefaultDaemonLockId;
    }

    /// <summary>
    /// The lock ids, read at JasperFx V2.74.0 and V2.87.1 (byte-identical distributors): <c>DaemonLockId</c> itself
    /// (<c>MultiTenantedProjectionDistributor</c>, HotCold over several databases) and
    /// <c>ProjectionLockIds.Compute(EventGraph.DatabaseSchemaName, shard, DaemonLockId)</c> per shard
    /// (<c>SingleTenantProjectionDistributor</c>, HotCold over one). <c>SoloProjectionDistributor</c> takes no lock.
    /// The one definition of the set: D02 and D01's Explain read it here, and so do C04 and the lock labels of
    /// Database › Sessions and C06 (<c>SessionLockLabels</c>).
    /// </summary>
    internal static IReadOnlyList<long> LockKeysFor(string eventSchema, IEnumerable<ShardName> shards, int daemonLockId)
    {
        HashSet<long> keys = [daemonLockId, .. ShardLockIdsFor(eventSchema, shards, daemonLockId).Select(static x => x.Id)];
        return [.. keys.Order()];
    }

    /// <summary>
    /// The advisory lock keys the application registered through <c>Projections.IgnoreAdvisoryLockHoldersForGapDetection</c>
    /// (Marten #5791, read at <c>V10.0.0</c>: Wolverine's transaction-scoped durability pass lock is the case), distinct and
    /// ordered. Marten's gap liveness probe rules out a session that holds one and has written nothing, so the Explain does
    /// too. Deliberately not part of <see cref="LockKeysFor" />: those are the daemon's own leadership locks, which D01, C04,
    /// C06 and the lock labels of Database › Sessions read, and an application's key there would be counted as a running
    /// daemon and labelled as the daemon's. Empty for an options object of another shape.
    /// </summary>
    internal static IReadOnlyList<long> IgnoredGapLockKeysOf(IReadOnlyStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.Events.Daemon is ProjectionOptions projections
            ? [.. projections.IgnoredAdvisoryLockKeysForGapDetection.Distinct().Order()]
            : [];
    }

    /// <summary>
    /// Each shard's own lock id - <c>ProjectionLockIds.Compute(eventSchema, shard, DaemonLockId)</c> - with the shard it
    /// is for, so that a label can say whose lock it is. <see cref="LockKeysFor" /> is these and <c>DaemonLockId</c>.
    /// </summary>
    internal static IReadOnlyList<(long Id, ShardName Shard)> ShardLockIdsFor(string eventSchema, IEnumerable<ShardName> shards, int daemonLockId)
    {
        ArgumentNullException.ThrowIfNull(eventSchema);
        ArgumentNullException.ThrowIfNull(shards);

        List<(long Id, ShardName Shard)> ids = [];

        foreach (ShardName shard in shards)
        {
            try
            {
                ids.Add((ProjectionLockIds.Compute(eventSchema, shard, daemonLockId), shard));
            }
            catch (OverflowException)
            {
                // Math.Abs(int.MinValue): the one hash JasperFx cannot turn into an id, and so a lock nobody holds.
            }
        }

        return ids;
    }

    /// <summary>
    /// Every async shard - projections and subscriptions - from <c>ProjectionOptions.AllShards()</c>, the list the
    /// daemon starts from; for an options object of another shape, the async projections' own shards.
    /// </summary>
    internal static IReadOnlyList<ShardName> AsyncShardsOf(IDocumentStore store)
    {
        try
        {
            if (store.Options is StoreOptions concrete)
            {
                return [.. concrete.Projections.AllShards().Select(static x => x.Name)];
            }

            List<ShardName> shards = [];
            foreach (var source in store.Options.Events.Projections().Where(static x => x.Lifecycle == ProjectionLifecycle.Async))
            {
                shards.AddRange(source.ShardNames());
            }

            return shards;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>Evidence lines every daemon finding can carry about the settings it was judged against.</summary>
    public HealthEvidence SlowPollingEvidence() =>
        new("Projections.SlowPollingTime", Format(SlowPollingTime));

    /// <summary>A time span for a person: "45 s", "12 min", "3 h 5 min".</summary>
    internal static string Format(TimeSpan span) => DaemonFigures.Format(span);

    /// <summary>A count for a person.</summary>
    internal static string Number(long value) => DaemonFigures.Number(value);
}

/// <summary>One progression row, as the daemon checks read it.</summary>
/// <param name="Name">The progression name (<c>ShardName.Identity</c>).</param>
/// <param name="Sequence">Its position.</param>
/// <param name="LastUpdated">When it last advanced (Marten stamps it on every progress write, #4981).</param>
/// <param name="Heartbeat">Extended tracking: the last heartbeat, or the last status change when no periodic beat is written.</param>
/// <param name="AgentStatus">Extended tracking: Running, Paused or Stopped, as the node that ran it last wrote.</param>
/// <param name="PauseReason">Extended tracking: why it was paused or stopped.</param>
/// <param name="FailureCategory">Extended tracking: the classified failure (<c>ShardFailureCategory</c>), when one stopped it.</param>
/// <param name="FailureEventSequence">The event it failed on, when one could be blamed.</param>
/// <param name="FailureEventType">That event's type.</param>
/// <param name="WarningThreshold">A per-row warning threshold, when somebody wrote one (Marten does not, #5173).</param>
/// <param name="CriticalThreshold">A per-row critical threshold, likewise.</param>
internal sealed record DaemonShardRow(
    string Name,
    long Sequence,
    DateTimeOffset? LastUpdated,
    DateTimeOffset? Heartbeat = null,
    string? AgentStatus = null,
    string? PauseReason = null,
    string? FailureCategory = null,
    long? FailureEventSequence = null,
    string? FailureEventType = null,
    long? WarningThreshold = null,
    long? CriticalThreshold = null)
{
    /// <summary>Whether the persisted status says it is not running.</summary>
    public bool IsNotRunning => AgentStatus is { Length: > 0 } status && !string.Equals(status, "Running", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the persisted status says it is paused.</summary>
    public bool IsPaused => string.Equals(AgentStatus, "Paused", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a failure is recorded on it.</summary>
    public bool HasFailure => FailureCategory is { Length: > 0 };

    /// <summary>
    /// The registered shards' rows (<see cref="HealthDaemonQueries.ShardRows" />) - once per sweep for each way of asking,
    /// whichever check asks first, so D03 and D09 judge one snapshot of the shards.
    /// </summary>
    public static Task<IReadOnlyList<DaemonShardRow>> ReadAsync(
        HealthCheckContext context,
        EventStoreRelations shape,
        DaemonCheckConfiguration configuration,
        bool extendedProgressionTracking,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(configuration);
        cancellationToken.ThrowIfCancellationRequested();

        if (configuration.AsyncShards.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<DaemonShardRow>>([]);
        }

        IReadOnlyList<string> selected = HealthDaemonQueries.SelectedShardColumns(shape.ProgressionColumns, extendedProgressionTracking);

        return context.Shared(
            "daemon.shard-rows:" + configuration.EventSchema + (extendedProgressionTracking ? ":extended" : ":plain"),
            token => context.Sql.QueryAsync(
                HealthDaemonQueries.ShardRows(configuration.EventSchema, shape.ProgressionColumns, extendedProgressionTracking, configuration.AsyncShards),
                reader => Read(reader, selected),
                token));
    }

    /// <summary>Every row the extended tracking says is not running or carries a failure (<see cref="HealthDaemonQueries.ProblemShardRows" />).</summary>
    public static Task<IReadOnlyList<DaemonShardRow>> ReadProblemsAsync(
        HealthCheckContext context,
        EventStoreRelations shape,
        string eventSchema,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(shape);

        IReadOnlyList<string> selected = HealthDaemonQueries.SelectedShardColumns(shape.ProgressionColumns, extendedProgressionTracking: true);
        var query = HealthDaemonQueries.ProblemShardRows(eventSchema, shape.ProgressionColumns);

        return context.Sql.QueryAsync(query, reader => Read(reader, selected), cancellationToken);
    }

    private static DaemonShardRow Read(NpgsqlDataReader reader, IReadOnlyList<string> selected)
    {
        DaemonShardRow row = new(
            reader.GetString(0),
            reader.IsDBNull(1) ? 0 : reader.GetInt64(1),
            HighWaterReading.NullableTime(reader, 2));

        for (int i = 0; i < selected.Count; i++)
        {
            int ordinal = i + 3;

            if (reader.IsDBNull(ordinal))
            {
                continue;
            }

            row = selected[i] switch
            {
                "heartbeat" => row with { Heartbeat = reader.GetFieldValue<DateTimeOffset>(ordinal) },
                "agent_status" => row with { AgentStatus = reader.GetString(ordinal) },
                "pause_reason" => row with { PauseReason = reader.GetString(ordinal) },
                "failure_category" => row with { FailureCategory = reader.GetString(ordinal) },
                "failure_event_sequence" => row with { FailureEventSequence = reader.GetInt64(ordinal) },
                "failure_event_type" => row with { FailureEventType = reader.GetString(ordinal) },
                "warning_behind_threshold" => row with { WarningThreshold = reader.GetInt64(ordinal) },
                "critical_behind_threshold" => row with { CriticalThreshold = reader.GetInt64(ordinal) },
                _ => row,
            };
        }

        return row;
    }
}

/// <summary>One agent the in-process daemon runs.</summary>
/// <param name="ShardName">Its shard identity.</param>
/// <param name="Status">Running, Paused or Stopped.</param>
/// <param name="FailureCategory">The failure that paused or stopped it, as JasperFx classifies it.</param>
/// <param name="FailureMessage">That failure's message.</param>
/// <param name="PausedAt">When it was paused.</param>
/// <param name="Position">
/// <c>ISubscriptionAgent.Position</c>: the last sequence it committed. An agent the coordinator has just built reads 0
/// until its start has been processed, and then the floor it resumed from.
/// </param>
/// <param name="FailureEventSequence">The event its failure was attributed to (<c>ShardFailure.Event</c>), when there is one.</param>
/// <param name="FailureEventType">That event's type.</param>
/// <param name="SystemicDatabaseFailure">
/// Whether its failure is a database error in projection code that JasperFx never dead-letters (JasperFx.Events 2.93,
/// Marten 9.52 - <c>DaemonLightUp.IsSystemicDatabaseFailure</c>): <see langword="null" /> when that cannot be told (a permanent
/// failure whose root is not a database exception).
/// </param>
/// <param name="FailureRootExceptionType">The failure's innermost exception type (<c>ShardFailure.RootExceptionType</c>).</param>
internal sealed record DaemonAgentFact(
    string ShardName,
    string Status,
    string? FailureCategory,
    string? FailureMessage,
    DateTimeOffset? PausedAt,
    long? Position = null,
    long? FailureEventSequence = null,
    string? FailureEventType = null,
    bool? SystemicDatabaseFailure = null,
    string? FailureRootExceptionType = null);

/// <summary>What this process knows about the daemon: whether it hosts one, and what that one is doing.</summary>
/// <param name="Hosting">The accessor's answer.</param>
/// <param name="IsRunning">Whether a daemon hosted here says it is running.</param>
/// <param name="Agents">Its agents.</param>
/// <param name="Rebuilding">
/// The shards it says it is rebuilding right now (JasperFx 2.86+, through F1). Only a <see langword="true" /> from
/// <c>IsRebuilding</c> counts: the default interface method answers <see langword="false" /> for a daemon that does
/// not track rebuilds, so an empty list proves nothing.
/// </param>
/// <param name="PausedByStudio">The coordinator pause this studio recorded for the store, if any.</param>
/// <param name="StartRefusals">The start refusals the studio recorded for this database, by shard.</param>
/// <param name="StudioRebuilds">The projections Data Studio is rebuilding in this database right now.</param>
/// <param name="LiveExceptions">
/// What the in-process shard tracker last published as a shard's exception, by shard - present only while some page
/// watches the tracker; used for JasperFx's transient/permanent classification where the feature exists.
/// </param>
internal sealed record DaemonInProcess(
    DaemonHostingState Hosting,
    bool IsRunning,
    IReadOnlyList<DaemonAgentFact> Agents,
    IReadOnlyList<string> Rebuilding,
    StudioDaemonPause? PausedByStudio,
    IReadOnlyDictionary<string, StudioStartRefusal> StartRefusals,
    IReadOnlyList<string>? StudioRebuilds = null,
    IReadOnlyDictionary<string, Exception>? LiveExceptions = null)
{
    /// <summary>Nothing hosted here, and nothing recorded.</summary>
    public static DaemonInProcess NotHosted { get; } = new(
        DaemonHostingState.NotHostedInThisProcess, false, [], [], null, new Dictionary<string, StudioStartRefusal>());

    /// <summary>
    /// When this process started - the latest a daemon hosted in it can have started from - or <see langword="null" />
    /// when the platform will not say. Read off the process, so it is the host's restart that is measured, not the
    /// studio's first look.
    /// </summary>
    public DateTimeOffset? ProcessStartedAt { get; init; }

    /// <summary>A daemon is hosted in this process and says it is running.</summary>
    public bool IsHealthyHere => Hosting == DaemonHostingState.Hosted && IsRunning;

    /// <summary>
    /// A daemon is hosted here and its process started less than <paramref name="window" /> before
    /// <paramref name="now" />: it may not have taken the leadership or written its first progress yet.
    /// </summary>
    public bool IsStartingHere(DateTimeOffset now, TimeSpan window) =>
        Hosting == DaemonHostingState.Hosted && ProcessStartedAt is { } started && now - started < window;

    /// <summary>The agent's status here is something other than Running.</summary>
    public bool IsNotRunningHere(string shard) =>
        Agent(shard) is { } agent && !string.Equals(agent.Status, "Running", StringComparison.OrdinalIgnoreCase);

    /// <summary>This process's start, read once.</summary>
    private static readonly Lazy<DateTimeOffset?> ThisProcessStarted = new(static () =>
    {
        if (OperatingSystem.IsBrowser())
        {
            // The studio is Blazor Server only (D2); a browser has no process to ask.
            return null;
        }

        try
        {
            using System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess();
            return new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    });

    /// <summary>The agent for a shard, when the daemon here runs it.</summary>
    public DaemonAgentFact? Agent(string shard) =>
        Agents.FirstOrDefault(x => string.Equals(x.ShardName, shard, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether a shard's projection is known to be being rebuilt: by the daemon here (JasperFx 2.86+), or by Marten
    /// Studio. Not knowing is not "no".
    /// </summary>
    public bool IsKnownRebuilding(string shard)
    {
        if (Rebuilding.Contains(shard, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        string projection = ShardName.TryParse(shard, out ShardName? name) && name is not null ? name.Name : shard;
        return (StudioRebuilds ?? []).Contains(projection, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads it: the accessor (never a daemon of the studio's own - hard rule 11), the daemon's own answers read
    /// defensively, and the studio's recorded pause and start refusals.
    /// </summary>
    public static Task<DaemonInProcess> ReadAsync(HealthCheckContext context, IReadOnlyList<string> shards, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(shards);
        cancellationToken.ThrowIfCancellationRequested();

        // Once per sweep: D02, D03 and D05 all ask, and every one of them asks with the store's async shards.
        return context.Shared("daemon.in-process", token => ReadOnceAsync(context, shards, token));
    }

    private static async Task<DaemonInProcess> ReadOnceAsync(HealthCheckContext context, IReadOnlyList<string> shards, CancellationToken cancellationToken)
    {
        DaemonControlState? control = context.Services.GetService<DaemonControlState>();
        StudioDaemonPause? pause = control?.Find(context.StoreKey);
        IReadOnlyDictionary<string, StudioStartRefusal> refusals =
            control?.StartRefusals(context.StoreKey, context.DatabaseId) ?? new Dictionary<string, StudioStartRefusal>();

        IReadOnlyList<string> studioRebuilds =
        [
            .. (context.Services.GetService<StudioOperationTracker>()?.RunningFor(context.StoreKey, context.DatabaseId) ?? [])
                .Where(static x => string.Equals(x.Kind, "Rebuild", StringComparison.Ordinal))
                .Select(static x => x.Target),
        ];

        Dictionary<string, Exception> exceptions = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string shard, ShardState state) in context.Services.GetService<StudioLiveState>()?.Latest(context.StoreKey, context.DatabaseId)
            ?? new Dictionary<string, ShardState>())
        {
            if (state.Exception is { } exception)
            {
                exceptions[shard] = exception;
            }
        }

        DaemonAccessor? accessor = context.Services.GetService<DaemonAccessor>();
        if (accessor is null)
        {
            return NotHosted with { PausedByStudio = pause, StartRefusals = refusals, StudioRebuilds = studioRebuilds, LiveExceptions = exceptions };
        }

        DaemonHosting hosting = await SweptDaemon.HostingAsync(context, accessor).ConfigureAwait(false);

        if (!hosting.TryGetDaemon(out IProjectionDaemon daemon))
        {
            return new DaemonInProcess(hosting.State, false, [], [], pause, refusals, studioRebuilds, exceptions)
            {
                ProcessStartedAt = hosting.State == DaemonHostingState.Hosted ? ThisProcessStarted.Value : null,
            };
        }

        bool running = Read(() => daemon.IsRunning, false);

        List<DaemonAgentFact> agents = [];
        foreach (ISubscriptionAgent agent in Read<IReadOnlyList<ISubscriptionAgent>>(daemon.CurrentAgents, []))
        {
            ShardFailure? failure = Read(() => agent.Failure, null);

            agents.Add(new DaemonAgentFact(
                Read(() => agent.Name?.Identity, null) ?? "(unnamed)",
                Read(() => agent.Status.ToString(), "Unknown"),
                failure?.Category.ToString(),
                failure?.Message,
                Read(() => agent.PausedTime, null),
                Read<long?>(() => agent.Position, null),
                failure?.Event?.Sequence,
                failure?.Event?.EventTypeName,
                Read(() => DaemonLightUp.IsSystemicDatabaseFailure(failure), null),
                failure?.RootExceptionType));
        }

        List<string> rebuilding = [];
        foreach (string shard in shards)
        {
            if (ShardName.TryParse(shard, out ShardName? name) && name is not null && DaemonLightUp.IsRebuilding(daemon, name))
            {
                rebuilding.Add(shard);
            }
        }

        return new DaemonInProcess(DaemonHostingState.Hosted, running, agents, rebuilding, pause, refusals, studioRebuilds, exceptions)
        {
            ProcessStartedAt = ThisProcessStarted.Value,
        };
    }

    private static T Read<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return fallback;
        }
    }
}
