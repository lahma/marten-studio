using DataStudio.Database.Services.Health;
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;

using Marten;
using Marten.Schema;
using Marten.Storage;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Live;
using DataStudio.Marten.Services.Live;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Database.Services.Database;
using DataStudio.Services;

namespace DataStudio.Marten.Services.Projections;

/// <summary>
/// Reads what the store was configured to project and what it has actually projected.
/// </summary>
/// <remarks>
/// <para>
/// Three sources, in this order. The <b>static model</b> comes from
/// <c>store.Options.Events.Projections()</c> and is the list: a projection that has never run still has a
/// row. <b>Progress</b> comes from the database - the studio's own parameterised reads of
/// <c>mt_event_progression</c> and of the event sequence, through
/// <see cref="ProjectionProgressQueries" /> - and is true whether or not a daemon is hosted here.
/// <b>Live state</b> comes from the in-process shard tracker and only refines the numbers between polls.
/// </para>
/// <para>
/// <b>The database half is never read through Marten's own calls.</b>
/// <c>IMartenDatabase.AllProjectionProgress</c> and <c>IMartenDatabase.FetchHighestEventSequenceNumber</c>
/// each open with <c>EnsureStorageExistsAsync(typeof(IEvent), token)</c>, which applies the event store's
/// Weasel migration under the database's own <c>AutoCreate</c> - so a projections page on a timer would
/// create <c>mt_events</c> on a database that never had one and apply any pending event-store change to
/// one that did (AGENTS.md hard rule 14). A database with no event tables is
/// <see cref="ProjectionsView.HasEventStore" /> <see langword="false" /> and no rows, which is a value
/// rather than an error or a migration.
/// </para>
/// <para>
/// Every method resolves its scope first (plan section 4.3), so a store, database or tenant the visitor
/// may not have is refused before Marten is touched.
/// </para>
/// <para>
/// The running daemon is only ever reached through <see cref="DaemonAccessor" />, never through
/// <c>store.BuildProjectionDaemonAsync()</c> (AGENTS.md hard rule 11).
/// </para>
/// </remarks>
internal sealed partial class ProjectionDataService : IProjectionDataService
{
    /// <summary>
    /// The progression row Marten keeps the store-global high-water mark in, which is not a shard and
    /// must not be rendered as one.
    /// </summary>
    /// <remarks>
    /// Tenant-neutral: under per-tenant high water Marten also writes <c>HighWaterMark:{tenant}</c> rows
    /// (<c>ShardName.Identity</c> hard-codes both forms), and those are bookkeeping too.
    /// </remarks>
    private const string HighWaterMarkRowName = "HighWaterMark";

    /// <summary>The prefix of a per-tenant high-water row.</summary>
    private const string TenantHighWaterPrefix = HighWaterMarkRowName + ":";

    /// <summary>
    /// What a failure rehydrated from the progression table calls its exception type, because the type
    /// names were never persisted. The same sentinel <c>Marten.Events.Daemon.Progress.ShardStateSelector</c>
    /// uses, so a row read here and a row read by Marten are indistinguishable.
    /// </summary>
    private const string UnknownExceptionType = "Unknown";

    private readonly StudioScopeResolver resolver;
    private readonly StudioAuthorization authorization;
    private readonly StudioCapabilityGuard capabilities;
    private readonly StudioActionLog audit;
    private readonly DaemonAccessor daemons;
    private readonly StudioSnapshotCache cache;
    private readonly StudioLiveState liveState;
    private readonly HighWaterExplainCache explainCache;
    private readonly ColumnCatalog catalog;
    private readonly IOptions<MartenOptions> options;
    private readonly IStudioSettings settings;
    private readonly StudioLogThrottle throttle;
    private readonly ILogger<ProjectionDataService> logger;
    private readonly DatabaseAccess databaseAccess;
    private readonly HealthHistory healthHistory;
    private readonly ProjectionLagHistory lagHistory;

    public ProjectionDataService(
        StudioScopeResolver resolver,
        StudioAuthorization authorization,
        StudioCapabilityGuard capabilities,
        StudioActionLog audit,
        DaemonAccessor daemons,
        StudioSnapshotCache cache,
        StudioLiveState liveState,
        HighWaterExplainCache explainCache,
        ColumnCatalog catalog,
        IOptions<MartenOptions> options,
        IStudioSettings settings,
        StudioLogThrottle throttle,
        ILogger<ProjectionDataService> logger,
        DatabaseAccess databaseAccess,
        HealthHistory healthHistory,
        ProjectionLagHistory lagHistory)
    {
        this.databaseAccess = databaseAccess;
        this.healthHistory = healthHistory;
        this.lagHistory = lagHistory;
        this.resolver = resolver;
        this.authorization = authorization;
        this.capabilities = capabilities;
        this.audit = audit;
        this.daemons = daemons;
        this.cache = cache;
        this.liveState = liveState;
        this.explainCache = explainCache;
        this.catalog = catalog;
        this.options = options;
        this.settings = settings;
        this.throttle = throttle;
        this.logger = logger;
    }

    /// <summary>The budget every read here runs under - <c>MartenOptions.QueryTimeout</c>.</summary>
    private TimeSpan CommandTimeout => options.Value.QueryTimeout;

    /// <inheritdoc />
    public async Task<ProjectionsView> GetProjectionsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        return await ViewAsync(resolved, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The projections view of a scope that has resolved.</summary>
    /// <param name="resolved">The scope as it resolved: its registered store key and database identity key the cache (H1).</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <param name="withLagHistories">
    /// Whether to judge every shard's own samples for the chart - which the projections screen draws and the Overview's
    /// summary does not. The samples are recorded either way, by the snapshot read.
    /// </param>
    private async Task<ProjectionsView> ViewAsync(ResolvedScope resolved, CancellationToken cancellationToken, bool withLagHistories = true)
    {
        // The database read is shared; the daemon and the tracker are in-process and are read fresh, so a
        // start or a stop shows on the next render rather than a second later.
        StoredProjections stored = await cache
            .GetAsync(CacheKey(resolved, "projections"), token => ReadStoredAsync(resolved, token), cancellationToken)
            .ConfigureAwait(false);

        DaemonStatus daemon = await DescribeDaemonAsync(resolved, cancellationToken).ConfigureAwait(false);

        // The host's per-projection thresholds (MartenOptions.ProjectionThresholds) win over the row's columns, which win
        // over the studio's defaults; from here every colour, chart line and summary reads the shard's own numbers.
        List<ShardProgress> merged = LagThresholdResolver.Apply(
            MergeProgress(resolved, stored), options.Value.ProjectionLagThresholdsByName.AsStore());

        // The orphans are not shards: their lag only grows, so they are carried apart and never sort to the top (M4).
        IReadOnlyList<ShardProgress> progress = [.. merged.Where(static x => x.IsRegistered)];

        IReadOnlyDictionary<string, ShardTrend> trends = await TrendsAsync(resolved, daemon, progress, cancellationToken).ConfigureAwait(false);

        OrphanedProgression orphans = await OrphansAsync(resolved, merged, cancellationToken).ConfigureAwait(false);

        return new ProjectionsView(
            stored.Projections, progress, daemon, stored.HighWaterMark, stored.ReadAt, stored.HasEventStore,
            resolved.Database.Id.Identity)
        {
            Trends = trends,
            LagHistories = withLagHistories ? LagHistoriesOf(resolved, daemon, progress) : ProjectionsView.Empty.LagHistories,
            Thresholds = withLagHistories ? ThresholdsOf(resolved.Store) : null,
            Orphans = orphans,
        };
    }

    /// <summary>
    /// The orphaned progression rows among <paramref name="merged" />, counted for everyone the scope admits and named only
    /// for a visitor the store policy allows for the database as a whole (M4).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The database's, not a tenant's.</b> A row is the database's bookkeeping - a projection's history, named by the
    /// projection - so its name is read at the gate the advisor's database-wide numbers are read at
    /// (<see cref="HealthGate.Database" />): the store policy with <c>TenantId = null</c>, which the resolver has already
    /// asked when the scope names no tenant. A visitor short of it is told how many there are and why it is not told more.
    /// Under <c>UseTenantPartitionedEvents</c> a tenant-scoped read sees only that tenant's rows, as every row here.
    /// </para>
    /// <para>
    /// <b>Listing is a read, and the studio removes nothing.</b> Marten removes one row by its exact name - registered or not - with
    /// <c>IEventDatabase.DeleteProjectionProgressByShardNameAsync</c> (marten#4785, public at <c>V9.39.0</c> and
    /// <c>v9.54.2</c>), while <c>IEventStore.DeleteProjectionProgressAsync</c> looks the name up among the registered
    /// projections and throws <see cref="ArgumentOutOfRangeException" /> for any other. Each row it may name carries that call,
    /// for the host's own code, and the statement, for its migrations, built in <c>MigrationSqlText</c> - except a row the daemon
    /// may still read.
    /// </para>
    /// </remarks>
    private async Task<OrphanedProgression> OrphansAsync(
        ResolvedScope resolved,
        IReadOnlyList<ShardProgress> merged,
        CancellationToken cancellationToken)
    {
        List<ShardProgress> orphans = [.. OrphanRowsOf(merged)];

        if (orphans.Count == 0)
        {
            return OrphanedProgression.None;
        }

        bool wholeDatabase = resolved.Scope.TenantId is null
            || await authorization.IsAuthorizedAsync(
                    new StudioScope(resolved.Registration.Key, resolved.Database.Id.Identity, null), capability: null, cancellationToken)
                .ConfigureAwait(false);

        if (!wholeDatabase)
        {
            return new OrphanedProgression(orphans.Count, [], OrphanWording.NamesWithheld);
        }

        string schema = EventSchemaOf(resolved);

        return new OrphanedProgression(
            orphans.Count,
            [
                .. orphans
                    .OrderBy(static x => x.ShardName, StringComparer.Ordinal)
                    .Select(x =>
                    {
                        ProgressionRowClass row = x.Classification
                            ?? new ProgressionRowClass(ProgressionRowKind.Orphan, Reason: OrphanReason.NoSuchProjection);

                        return new OrphanedProgressionRow(
                            x.ShardName,
                            x.Sequence,
                            x.LastProgress,
                            row.Reason ?? OrphanReason.NoSuchProjection,
                            OrphanWording.Explain(MartenStoreText.Instance, x.ShardName, row),
                            row.TenantId,
                            row.ReadByDaemon,
                            row.ReadByDaemon
                                ? null
                                : MigrationSqlText.DeleteRowWhereEquals(schema, ProjectionProgressQueries.ProgressionTable, "name", x.ShardName),
                            row.ReadByDaemon ? null : MartenStoreText.Instance.OrphanRemovalCall(x.ShardName));
                    }),
            ]);
    }

    /// <summary>The progression rows that nothing this store registers advances: the rows <see cref="OrphansAsync" /> lists.</summary>
    private static IEnumerable<ShardProgress> OrphanRowsOf(IReadOnlyList<ShardProgress> merged) =>
        merged.Where(static x => !x.IsRegistered && x.Classification is null or { Kind: ProgressionRowKind.Orphan });

    /// <inheritdoc />
    public async Task<ProjectionSummary> GetSummaryAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ResolvedScope? resolved = null;

        try
        {
            ArgumentNullException.ThrowIfNull(scope);

            resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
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
            // "Cannot report" is a value the Overview draws differently from zero (plan section 4.8).
            LogSummaryFailure(scope, resolved, exception);

            return new ProjectionSummary(
                0, 0, 0, null, 0, 0,
                new DaemonStatus(DaemonHostingState.NotHostedInThisProcess, false, "Unknown", [], false, null, exception.Message),
                exception.Message);
        }
    }

    /// <summary>
    /// The log line for a summary that could not be read, at the level the failure deserves.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The summary is polled - by the Overview's tiles and by the navigation badges, every
    /// <c>RefreshInterval</c>, in every open circuit - so its failures are sorted rather than all written
    /// at Warning. A refused scope, a store that will not build and a store or database the URL named
    /// that does not exist are values the page already renders, and each has its own record elsewhere
    /// (the audit, or event 9210, which the registry throttles); they are Debug here.
    /// </para>
    /// <para>
    /// Anything else - a connection that failed, a statement that timed out on a read that is normally
    /// instant, an SQLSTATE nobody expected - is an anomaly: event 9216, at Warning once per store,
    /// database and kind of failure per <see cref="StudioLogThrottle.Window" />, and at Debug between.
    /// </para>
    /// <para>
    /// Once the scope has resolved, the store and the database are named - in the line and in the throttle's key - by the
    /// registered key and the database's identity, as every other site names them, and never by the visitor's spelling:
    /// a link that spelled them another way, or named no database, would otherwise be another line and another key. A
    /// failure before that (the Debug cases, or an enumeration that threw) has only the spelling, capped.
    /// </para>
    /// </remarks>
    private void LogSummaryFailure(StudioScope? scope, ResolvedScope? resolved, Exception exception)
    {
        string storeKey = resolved?.Source.Key ?? StudioLogValue.Cap(scope?.StoreKey) ?? string.Empty;
        string databaseId = resolved?.Target.Identity ?? StudioLogValue.Cap(scope?.DatabaseId) ?? string.Empty;

        if (exception is StudioNotAuthorizedException or StudioStoreUnavailableException or KeyNotFoundException)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(
                    exception,
                    "Data Studio has no projection summary for store {StoreKey}, database {DatabaseId}",
                    storeKey,
                    databaseId);
            }

            return;
        }

        LogLevel level = throttle.WarningOrDebug(
            "ProjectionDataService.Summary", storeKey, databaseId, StudioLogThrottle.KindOf(exception));
        logger.ProjectionSummaryUnreadable(level, exception, storeKey, databaseId);
    }

    /// <inheritdoc />
    public async Task<RebuildScope> DescribeRebuildAsync(
        StudioScope scope,
        string projectionName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);

        ISubscriptionSource? source = FindSource(resolved.Store, projectionName)
            ?? throw UnknownProjection(projectionName);

        // The same read the page's own numbers come from, and for the same reason: describing a replay
        // must not be the thing that creates an event store (hard rule 14). A database that has none has
        // nothing to replay, which is honestly zero.
        await using NpgsqlConnection connection = await OpenAsync(resolved, cancellationToken).ConfigureAwait(false);

        long highWaterMark = await ReadHighWaterMarkAsync(resolved, connection, cancellationToken)
            .ConfigureAwait(false) ?? 0;

        // A replay from the start begins at the projection's start floor, not at the first event. The stored floors are read
        // with the studio's own SQL, never through IEventDatabase.FetchProjectionFloorAsync, which ensures the event
        // storage first (hard rule 14).
        RebuildFloor floor = RebuildFloor.From(
            await ProjectionProgressQueries
                .ReadProjectionFloorsAsync(connection, catalog, EventSchemaOf(resolved), source.Name, CommandTimeout, cancellationToken)
                .ConfigureAwait(false),
            resolved.Store.Options.Events.UseTenantPartitionedEvents);

        return new RebuildScope(
            source.Name,
            floor.EventsToReplay(highWaterMark),
            [.. ShardIdentities(source)],
            TablesFor(resolved.Store, source),
            source.Lifecycle);
    }

    /// <inheritdoc />
    public async Task<IDisposable> SubscribeToLiveStateAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
        DaemonHosting hosting = await daemons.ForScopeAsync(resolved, cancellationToken).ConfigureAwait(false);

        // No daemon here means no tracker to observe: the page falls back to what the database says, which
        // is what it was reading anyway.
        return hosting.State == DaemonHostingState.Hosted
            ? liveState.Subscribe(resolved.Registration.Key, resolved.Database)
            : NullLease.Instance;
    }

    // ------------------------------------------------------------------------------------------------
    // Reading
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// The projections screen's static model: every projection <c>Projections()</c> lists, with its shards and a composite's
    /// members, and every subscription only the daemon's <c>AllShards()</c> lists - by name. Configuration only.
    /// </summary>
    /// <remarks>
    /// A subscription registered with <c>Events.Subscribe(...)</c> is in <c>AllShards()</c> and not in <c>Projections()</c>
    /// (<c>EventGraph</c> at <c>V9.39.0</c> and <c>v9.54.2</c>): it runs, and its progression rows are its own, so it is
    /// listed too (M4) - never as an orphan, as 0.5's "Unregistered shards" drew it.
    /// </remarks>
    internal static List<ProjectionInfo> RegisteredProjectionsOf(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        List<ProjectionInfo> projections = [];
        foreach (ISubscriptionSource source in store.Options.Events.Projections())
        {
            projections.Add(new ProjectionInfo(
                source.Name,
                source.Lifecycle,
                source.Type.ToString(),
                source.Version,
                source.ImplementationType is { } type ? EventFlowBuilder.ClrName(type) : "(unknown)",
                [.. ShardIdentities(source)])
            {
                MemberShardNames = CompositeMemberIdentities(source),
            });
        }

        HashSet<string> listed = new(projections.Select(static x => x.Name), StringComparer.OrdinalIgnoreCase);
        foreach (string member in projections.SelectMany(static x => x.MemberShardNames))
        {
            if (ShardName.TryParse(member, out ShardName? parsed) && parsed is not null)
            {
                listed.Add(parsed.Name);
            }
        }

        projections.AddRange(MartenProgressionRows.SubscriptionsOf(store, listed));
        projections.Sort(static (left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));

        return projections;
    }

    private async Task<StoredProjections> ReadStoredAsync(ResolvedScope resolved, CancellationToken cancellationToken)
    {
        List<ProjectionInfo> projections = RegisteredProjectionsOf(resolved.Store);

        // One read connection for both numbers, on the database the scope resolved - never
        // IMartenDatabase.AllProjectionProgress or FetchHighestEventSequenceNumber, which migrate before
        // they read (hard rule 14, and ProjectionProgressQueries says where that was verified).
        await using NpgsqlConnection connection = await OpenAsync(resolved, cancellationToken).ConfigureAwait(false);

        long? highWaterMark = await ReadHighWaterMarkAsync(resolved, connection, cancellationToken).ConfigureAwait(false);

        string? tenantId = TenantFilterFor(resolved);

        ProgressionRows rows = await ProjectionProgressQueries
            .ReadProgressionRowsAsync(
                connection,
                catalog,
                EventSchemaOf(resolved),
                // The store's own flag, not the shape of the table: Marten creates the extended columns on
                // every migrated progression table and reads them only when this is on, so a store that
                // has the columns and not the flag has telemetry nothing is maintaining. See
                // ProjectionProgressQueries for the whole of it.
                resolved.Store.Options.Events.EnableExtendedProgressionTracking,
                tenantId,
                CommandTimeout,
                cancellationToken)
            .ConfigureAwait(false);

        IEnumerable<ProgressionRow> kept = tenantId is null
            ? rows.Rows
            : rows.Rows.Where(x => BelongsToTenant(x.Name, tenantId));

        List<ProgressionRow> keptRows = [.. kept];
        List<ShardState> states = [.. keptRows.Select(ToShardState)];

        Dictionary<string, ProgressionRow> byName = new(StringComparer.OrdinalIgnoreCase);
        foreach (ProgressionRow row in keptRows)
        {
            byName.TryAdd(row.Name, row);
        }

        DateTimeOffset readAt = DateTimeOffset.UtcNow;

        // The screen's own samples (ProjectionLagHistory), from this read - which the snapshot cache shares between every
        // circuit and runs once per time-to-live - and from no read of their own: the shards a registered async
        // projection claims, at the position the database records, against the high water this read saw.
        if (highWaterMark is { } mark)
        {
            HashSet<string> charted = new(
                projections.Where(static x => x.IsAsync).SelectMany(static x => x.ShardNames.Concat(x.MemberShardNames)),
                StringComparer.OrdinalIgnoreCase);

            lagHistory.Append(
                resolved.Registration.Key,
                resolved.Database.Id.Identity,
                readAt,
                mark,
                keptRows.Where(x => charted.Contains(x.Name)).Select(static x => (x.Name, x.Sequence)),
                lagHistory.SpacingFor(settings.RefreshInterval));
        }

        return new StoredProjections(
            projections,
            states,
            highWaterMark ?? 0,
            highWaterMark is not null || rows.TableExists,
            readAt,
            byName);
    }

    /// <summary>
    /// Each registered shard's history from the screen's own samples (<see cref="ProjectionLagHistory" />), judged with what
    /// is known here of the daemon: whether its projection is being rebuilt (and since when, if Data Studio started it),
    /// Data Studio's own pause, and its agent's status here. Memory only - never a read.
    /// </summary>
    private Dictionary<string, ShardLagHistory> LagHistoriesOf(ResolvedScope resolved, DaemonStatus daemon, IReadOnlyList<ShardProgress> progress)
    {
        Dictionary<string, ShardLagHistory> histories = new(StringComparer.OrdinalIgnoreCase);

        string storeKey = resolved.Registration.Key;
        string databaseId = resolved.Database.Id.Identity;
        TimeSpan spacing = lagHistory.SpacingFor(settings.RefreshInterval);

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

            ShardLagContext context = new(
                spacing,
                Rebuilding: daemon.IsRebuildingHere(shard.ProjectionName),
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

    /// <summary>The studio's own thresholds that apply to this store's shards, read off its settings.</summary>
    private ProjectionThresholds ThresholdsOf(IDocumentStore store) =>
        new(
            Read(() => store.Options.Events.Daemon.SlowPollingTime, TimeSpan.FromSeconds(1)),
            settings.EffectiveHealthInterval,
            lagHistory.SpacingFor(settings.RefreshInterval));

    /// <summary>The event store's schema, which is where all three of these objects live.</summary>
    private static string EventSchemaOf(ResolvedScope resolved) => resolved.Store.Options.Events.DatabaseSchemaName;

    /// <summary>
    /// The high-water mark for the scope's database, or <see langword="null" /> when there is no event
    /// store in it to have one.
    /// </summary>
    private Task<long?> ReadHighWaterMarkAsync(
        ResolvedScope resolved,
        NpgsqlConnection connection,
        CancellationToken cancellationToken) =>
        ProjectionProgressQueries.ReadHighWaterMarkAsync(
            connection,
            catalog,
            EventSchemaOf(resolved),
            resolved.Store.Options.Events.UseTenantPartitionedEvents,
            CommandTimeout,
            cancellationToken);

    /// <summary>
    /// The tenant whose progression rows this scope may see, or <see langword="null" /> for every row in
    /// the database.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A progression name carries a tenant only under <c>UseTenantPartitionedEvents</c>, where
    /// <c>ShardName.Identity</c> is <c>{Name}:{ShardKey}:{tenantId}</c>. That is the one shape where a
    /// database holds one tenant's progress next to another's, and where a scope pinned to a tenant must
    /// not read the other's rows. Everywhere else - a single-tenanted store, a conjoined store without
    /// per-tenant partitioning, database-per-tenant - every row is store-global or the database *is* the
    /// tenant, and filtering on a <c>:{tenant}</c> suffix would return nothing at all and draw a healthy
    /// store as one whose projections have never run.
    /// </para>
    /// <para>
    /// This is what <c>store.Advanced.AllProjectionProgress(tenantId, ct)</c> did for the studio before
    /// hard rule 14 took it away, and it is not a filter: verified against Marten 9.35's
    /// <c>AdvancedOperations</c>, it resolves the tenant's <em>database</em> and then calls the
    /// <em>untenanted</em> <c>IMartenDatabase.AllProjectionProgress(token)</c> on it. The scope resolver
    /// has already picked that database, so the only thing left to decide is the narrowing above.
    /// </para>
    /// </remarks>
    private static string? TenantFilterFor(ResolvedScope resolved) =>
        resolved.Store.Options.Events.UseTenantPartitionedEvents && resolved.TenantId is { Length: > 0 } tenantId
            ? tenantId
            : null;

    /// <summary>
    /// Whether a progression name really belongs to <paramref name="tenantId" />, rather than merely
    /// ending in it.
    /// </summary>
    /// <remarks>
    /// Marten's own second pass, and it is not redundant with the SQL suffix filter. A trailing
    /// <c>:{tenantId}</c> is the most a string comparison can check, but <c>ShardName.Identity</c> without
    /// a tenant is <c>{Name}:{ShardKey}</c> - so a projection sliced by a shard key that happens to equal
    /// a tenant id ends in the same suffix and would be reported as that tenant's progress. Parsing
    /// settles it: <c>ShardName.TryParse</c> puts <c>Foo:acme</c>'s trailing segment in the shard-key slot
    /// and <c>Orders:All:acme</c>'s in the tenant slot. A name that does not parse at all is not
    /// attributable to a tenant, so it is excluded rather than guessed at.
    /// </remarks>
    internal static bool BelongsToTenant(string progressionName, string tenantId) =>
        ShardName.TryParse(progressionName, out ShardName? shard) && shard?.TenantId == tenantId;

    /// <summary>A read connection on the database the scope resolved, opened or not opened at all.</summary>
    private static async Task<NpgsqlConnection> OpenAsync(ResolvedScope resolved, CancellationToken cancellationToken)
    {
        NpgsqlConnection connection = MartenSourceDatabase.CreateConnection(resolved.Database, ConnectionUsage.Read);

        try
        {
            await connection.OpenStudioAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// One progression row as the rest of the studio - and the live tracker beside it - speaks about
    /// shards.
    /// </summary>
    /// <remarks>
    /// The same mapping <c>Marten.Events.Daemon.Progress.ShardStateSelector</c> performs - <em>given the
    /// same columns</em>, which is why the read that produced <paramref name="row" /> asks for the
    /// extended ones only under <c>EnableExtendedProgressionTracking</c>, exactly as the selector hydrates
    /// them only under that flag. A row read here and a row read by Marten are then the same
    /// <see cref="ShardState" />: with the flag off both leave <c>AgentStatus</c>, <c>PauseReason</c>,
    /// <c>LastHeartbeat</c> and <c>Failure</c> unset rather than reconstructing them from columns nothing
    /// is writing. Since Marten 10.0.0-rc.4 Marten's also carries <c>Mode</c>, <c>RebuildThreshold</c> and <c>AssignedNodeNumber</c>, which
    /// this read leaves unset because nothing the studio draws reads them. <c>Timestamp</c> is set by the constructor to "now" in both cases
    /// and means "when this was read", not when the shard moved.
    /// </remarks>
    private static ShardState ToShardState(ProgressionRow row) =>
        new(row.Name, row.Sequence)
        {
            LastHeartbeat = row.LastHeartbeat,
            AgentStatus = row.AgentStatus,
            PauseReason = row.PauseReason,
            RunningOnNode = row.RunningOnNode,
            Failure = BuildFailure(row),
        };

    /// <summary>
    /// The classified failure a progression row carries, or <see langword="null" /> when it carries none.
    /// </summary>
    /// <remarks>
    /// Marten's own reconstruction, repeated because its selector is internal: <c>failure_category</c> is
    /// the presence flag, <c>pause_reason</c> is both <c>Message</c> and <c>Detail</c> (the exception text
    /// is the only part that was ever persisted), and the exception type names are the same <c>Unknown</c>
    /// sentinel <c>ShardStateSelector</c> uses - both members are <c>required</c> on
    /// <see cref="ShardFailure" />, and inventing a plausible type name would be worse than admitting
    /// there is none. A category the enum does not know is treated as no failure rather than guessed at.
    /// </remarks>
    private static ShardFailure? BuildFailure(ProgressionRow row)
    {
        if (row.FailureCategory is not { Length: > 0 } category
            || !Enum.TryParse(category, out ShardFailureCategory parsed))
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
            OccurredAt = row.LastHeartbeat ?? default,
            Event = row.FailureEventSequence is { } sequence
                ? new EventFailureDetails
                {
                    Sequence = sequence,
                    EventTypeName = row.FailureEventType,
                    TenantId = row.FailureEventTenantId,
                }
                : null,
        };
    }

    private List<ShardProgress> MergeProgress(ResolvedScope resolved, StoredProjections stored) =>
        MergeProgress(
            stored.Projections,
            stored.Progress,
            liveState.Latest(resolved.Registration.Key, resolved.Database.Id.Identity),
            stored.HighWaterMark,
            stored.Rows,
            MartenProgressionRows.For(resolved.Store, stored.Projections));

    /// <summary>
    /// The shard rows the page draws, from three sources - each projection's own shards, a composite's members, and the
    /// rows nothing registered claims - with every shard name exactly once.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Once, because the names are <c>@key</c>s.</b> The projections table and the Overview's health table key each
    /// row by its shard name (<c>Projections.razor</c>, <c>Overview.razor</c>), and two siblings with one key end the
    /// circuit rather than the render - issue #1's failure. So the sources are taken in order of authority and a name
    /// already drawn is never drawn again.
    /// </para>
    /// <para>
    /// <b>Every projection's own shards first, then the members.</b> Neither JasperFx nor Marten refuses a composite
    /// member whose name is also a top-level projection's, and both then write the same <c>X:All</c> row. The top-level
    /// projection is the agent that row belongs to, so its claim is settled before any composite is looked at - which a
    /// single pass in name order would get wrong whenever the composite sorts first.
    /// </para>
    /// <para>
    /// <b>Then each tenant's rows, under <c>UseTenantPartitionedEvents</c></b> (M4, <paramref name="classifier" />): the
    /// daemon runs one agent per shard and tenant there, and each writes <c>{Name}:{ShardKey}:{tenant}</c>. They are the
    /// shard's, drawn under its projection with their tenant - and a shard that has tenant rows and no store-global row of
    /// its own is not drawn a second time as "never started": its agents are the tenants'. Whatever is left is an orphan,
    /// carried with its <see cref="ShardProgress.Classification" /> and <see cref="ShardProgress.IsRegistered" /> off.
    /// </para>
    /// </remarks>
    internal static List<ShardProgress> MergeProgress(
        IReadOnlyList<ProjectionInfo> projections,
        IReadOnlyList<ShardState> stored,
        IReadOnlyDictionary<string, ShardState> live,
        long highWaterMark,
        IReadOnlyDictionary<string, ProgressionRow>? rows,
        ProgressionRowClassifier? classifier = null)
    {
        ArgumentNullException.ThrowIfNull(projections);
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(live);

        Dictionary<string, ShardState> byShard = new(StringComparer.OrdinalIgnoreCase);
        foreach (ShardState row in stored)
        {
            if (row.ShardName is { Length: > 0 } name && !IsBookkeepingRow(name))
            {
                byShard[name] = row;
            }
        }

        // What each row is, by the store's configuration - once, before anything is drawn, so a shard can tell it has
        // tenants of its own.
        Dictionary<string, ProgressionRowClass> classes = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> withTenantRows = new(StringComparer.OrdinalIgnoreCase);

        if (classifier is not null)
        {
            foreach (string name in byShard.Keys)
            {
                ProgressionRowClass row = classifier.Classify(name);
                classes[name] = row;

                if (row.Kind == ProgressionRowKind.TenantShard && ShardName.TryParse(name, out ShardName? parsed) && parsed is not null)
                {
                    withTenantRows.Add(ShardName.Compose(parsed.Name, parsed.ShardKey, null, parsed.Version).Identity);
                }
            }
        }

        List<ShardProgress> progress = [];
        HashSet<string> rendered = new(StringComparer.OrdinalIgnoreCase);

        // Inline and live projections have no daemon shard: the async daemon never runs them, so a progress row for one
        // would be a number about something that does not happen.
        ProjectionInfo[] daemonRun = [.. projections.Where(static x => x.IsAsync)];

        // Pass one: every projection's own shards.
        foreach (ProjectionInfo projection in daemonRun)
        {
            foreach (string shardName in projection.ShardNames)
            {
                // Under per-tenant partitioning a shard whose tenants have rows, and which has none of its own, runs as
                // its tenants' agents: those rows are drawn below, and a "never started" row beside them would say the
                // opposite of what is happening.
                if (!byShard.ContainsKey(shardName) && withTenantRows.Contains(shardName))
                {
                    continue;
                }

                if (!rendered.Add(shardName))
                {
                    continue;
                }

                progress.Add(Build(shardName, projection.Name, byShard.GetValueOrDefault(shardName), live.GetValueOrDefault(shardName), highWaterMark, isRegistered: true, rows?.GetValueOrDefault(shardName)));
            }
        }

        // Pass two: a composite's members, which record rows of their own that its agent advances in its own batch. They
        // are the composite's, drawn under it, and not agents - only once they have a row, because a member that never
        // ran is the composite never having run, which its own shard already says.
        foreach (ProjectionInfo projection in daemonRun)
        {
            foreach (string memberName in projection.MemberShardNames)
            {
                if (byShard.GetValueOrDefault(memberName) is not { } memberRow || !rendered.Add(memberName))
                {
                    continue;
                }

                progress.Add(Build(memberName, projection.Name, memberRow, live.GetValueOrDefault(memberName), highWaterMark, isRegistered: true, rows?.GetValueOrDefault(memberName))
                    with { IsCompositeMember = true });
            }
        }

        // Pass three: each tenant's rows of a registered shard or member, under per-tenant partitioning - the shard's own,
        // drawn under the projection that runs it, with the tenant they are for.
        foreach (KeyValuePair<string, ShardState> row in byShard)
        {
            if (classes.GetValueOrDefault(row.Key) is { Kind: ProgressionRowKind.TenantShard, Projection: { } owner } tenantRow
                && rendered.Add(row.Key))
            {
                ShardProgress built = Build(row.Key, owner, row.Value, live.GetValueOrDefault(row.Key), highWaterMark, isRegistered: true, rows?.GetValueOrDefault(row.Key));

                // A row read from the table carries no tenant (ShardState's string constructor sets none): the name does.
                progress.Add(built with
                {
                    TenantId = built.TenantId ?? tenantRow.TenantId,
                    IsCompositeMember = tenantRow.OfCompositeMember,
                    Classification = tenantRow,
                });
            }
        }

        // Rows the database has that the configuration does not: a projection that was removed from the
        // host's registration still has progress, and hiding it would hide the reason something reads it as
        // stale. They are marked rather than mixed in, so the view can carry them as orphans (M4) instead of
        // inventing a projection row for a projection this store no longer has.
        foreach (KeyValuePair<string, ShardState> orphan in byShard)
        {
            if (rendered.Add(orphan.Key))
            {
                progress.Add(Build(orphan.Key, ProjectionNameOf(orphan.Key), orphan.Value, live.GetValueOrDefault(orphan.Key), highWaterMark, isRegistered: false, rows?.GetValueOrDefault(orphan.Key))
                    with { Classification = classes.GetValueOrDefault(orphan.Key) });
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
        ProgressionRow? row)
    {
        // The tracker is ahead of the database by design: it publishes as the shard advances, and the
        // progression row is written in the same transaction as the projected documents. Take whichever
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
            row is { LastUpdated: { } updated, ReadAt: { } readAt } ? readAt - updated : null,
            row?.WarningBehindThreshold,
            row?.CriticalBehindThreshold);
    }

    private async Task<DaemonStatus> DescribeDaemonAsync(ResolvedScope resolved, CancellationToken cancellationToken)
    {
        string mode = ModeOf(resolved.Store);
        int pollingMilliseconds = LeadershipPollingMillisecondsOf(resolved.Store);

        DaemonHosting hosting = await daemons.ForScopeAsync(resolved, cancellationToken).ConfigureAwait(false);

        if (!hosting.TryGetDaemon(out IProjectionDaemon daemon))
        {
            // Not hosted here, or run by an external system: the state the accessor settled on, carried
            // through as it is, so the card can tell the two apart.
            return new DaemonStatus(
                hosting.State, false, mode, [], false, null, hosting.Explanation,
                LeadershipPollingMilliseconds: pollingMilliseconds);
        }

        // Several IProjectionDaemon members are default interface methods in JasperFx whose default
        // bodies throw, and an implementation is free not to override them. A daemon card is not worth a
        // page-wide failure, so each fact is read defensively and its absence is drawn as "unknown".
        bool isRunning = Read(() => daemon.IsRunning, false);
        bool hasAnyPaused = Read(daemon.HasAnyPaused, false);
        DateTimeOffset? lastPolled = Read<DateTimeOffset?>(() => daemon.HighWaterLastPolledAt, null);

        List<DaemonAgentInfo> agents = [];
        foreach (ISubscriptionAgent agent in Read<IReadOnlyList<ISubscriptionAgent>>(daemon.CurrentAgents, []))
        {
            agents.Add(new DaemonAgentInfo(
                Read(() => agent.Name?.Identity, null) ?? "(unnamed)",
                Read(() => agent.Status.ToString(), "Unknown"),
                Read(() => agent.Position, 0L),
                Read(() => agent.HighWaterMark, 0L)));
        }

        agents.Sort(static (left, right) => string.Compare(left.ShardName, right.ShardName, StringComparison.OrdinalIgnoreCase));

        return new DaemonStatus(
            DaemonHostingState.Hosted,
            isRunning,
            mode,
            agents,
            hasAnyPaused,
            lastPolled,
            hosting.Explanation,
            pollingMilliseconds,
            RebuildingProjectionsOf(daemon, resolved.Store))
        {
            Coordination = hosting.Coordination,
            Distribution = hosting.Leadership?.Distribution ?? DaemonDistribution.Unknown,
            Leadership = LeadershipOf(hosting, resolved.Store),
        };
    }

    /// <summary>
    /// Under HotCold, whether this node holds the leadership lock of each registered async shard, by store-global identity
    /// (M7) - asked of the coordinator's distributor in memory (<see cref="DaemonLeadership" />); empty under any other
    /// coordination, and for a shard it could not tell.
    /// </summary>
    private static Dictionary<string, bool> LeadershipOf(DaemonHosting hosting, IDocumentStore store)
    {
        Dictionary<string, bool> leads = new(StringComparer.OrdinalIgnoreCase);

        if (hosting.Leadership is not { IsHotCold: true } leadership)
        {
            return leads;
        }

        foreach (ShardName shard in DataStudio.Marten.Services.Health.Checks.DaemonCheckConfiguration.AsyncShardsOf(store))
        {
            if (leadership.Leads(shard) is { } led)
            {
                leads[shard.Identity] = led;
            }
        }

        return leads;
    }

    /// <summary>
    /// How often this store's projection coordinator restarts the agents it finds missing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read off the store rather than assumed, because the whole point of quoting it is that the person
    /// reading the hint can go and change it. The route is not obvious and was verified against
    /// Marten 9.35 and JasperFx.Events 2.69.3: <c>LeadershipPollingTime</c> is an <c>int</c> of
    /// milliseconds on <c>DaemonSettings</c>, and <em>neither</em> <c>IReadOnlyStoreOptions</c> (which is
    /// all <c>IDocumentStore.Options</c> hands out - it has no <c>Projections</c> member at all) nor
    /// <c>IReadOnlyDaemonSettings</c> exposes it. What does reach it is the object identity:
    /// <c>EventGraph</c> implements <c>IReadOnlyEventStoreOptions.Daemon</c> as
    /// <c>_store.Options.Projections</c>, and <c>ProjectionOptions : ProjectionGraph&lt;,,&gt; :
    /// DaemonSettings</c> - so the interface the studio is handed <em>is</em> a
    /// <see cref="DaemonSettings" /> at run time.
    /// </para>
    /// <para>
    /// A pattern match and not a cast, with the documented default as the fallback: this is a hint on a
    /// card, and a store whose settings object is some other implementation must not take the page down
    /// for it. <c>MartenApiSurfaceTest</c> pins the identity so the fallback stays theoretical.
    /// </para>
    /// </remarks>
    internal static int LeadershipPollingMillisecondsOf(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        try
        {
            return store.Options.Events.Daemon is DaemonSettings { LeadershipPollingTime: > 0 } settings
                ? settings.LeadershipPollingTime
                : DaemonDefaults.LeadershipPollingMilliseconds;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return DaemonDefaults.LeadershipPollingMilliseconds;
        }
    }

    /// <inheritdoc cref="LeadershipPollingMillisecondsOf" />
    internal static TimeSpan LeadershipPollingTimeOf(IDocumentStore store) =>
        TimeSpan.FromMilliseconds(LeadershipPollingMillisecondsOf(store));

    /// <summary>
    /// The refusal for a projection name this store has none of: the name as it was asked for - a visitor's text, from the
    /// page or a circuit - escaped and bounded, because the message is audited and rendered whole (H1).
    /// </summary>
    /// <param name="projectionName">The name that was asked for.</param>
    internal static KeyNotFoundException UnknownProjection(string projectionName) =>
        new StudioUnknownNameException($"This store has no projection named '{StudioLogValue.Cap(projectionName)}'.");

    // ------------------------------------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Every cached read of one database, every tenant's: the store's registered key and the database's own identity, as
    /// the scope resolved to them (H1) - there is only one spelling.
    /// </summary>
    private static string CachePrefix(ResolvedScope resolved) =>
        StorePrefix(resolved) + resolved.Database.Id.Identity + "|";

    /// <summary>Every cached read of every database of the store: what an operation that reaches them all invalidates.</summary>
    private static string StorePrefix(ResolvedScope resolved) => resolved.Registration.Key + "|";

    /// <summary>
    /// One cached read: the database by its registered key and identity, never the visitor's spelling of either (D29, H1) -
    /// a link with no <c>?db=</c>, or a key in another case, is the same database and the same entry, as every other cache
    /// keys it - and the tenant, which the read is narrowed by and which is matched ordinally, so already spelled as listed.
    /// </summary>
    private static string CacheKey(ResolvedScope resolved, string query) =>
        CachePrefix(resolved) + (resolved.TenantId ?? string.Empty) + "|" + query;

    /// <summary>
    /// Whether a row of <c>mt_event_progression</c> is Marten's own bookkeeping rather than a shard.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Marten writes three kinds of bookkeeping row beside the real shards: <c>HighWaterMark</c> (and
    /// <c>HighWaterMark:{tenant}</c> under per-tenant high water - <c>ShardName.Identity</c> hard-codes
    /// both forms), <c>HighWaterAllocationFence</c> and <c>HighWaterStuckGap</c>
    /// (<c>Marten.Events.Daemon.HighWater.HighWaterStatisticsDetector</c>'s two <c>ProgressionName</c>
    /// constants). None of them is a projection, and only the first was being excluded - so the fence and
    /// the gap were rendered under "Unregistered shards" and, worse, counted towards the worst lag. The
    /// gap row trails the mark by the detection gap <em>by design</em>, which made a permanently
    /// 10 000-events-behind projection that does not exist the top row of an operations screen sorted by
    /// lag.
    /// </para>
    /// <para>
    /// The general rule rather than a list of three names: every real shard identity contains a colon
    /// (<c>Name:ShardKey</c>, <c>Name:ShardKey:Tenant</c>, <c>Name:V2:ShardKey</c>), because
    /// <c>ShardName</c> composes it that way and refuses to parse anything else - the high-water names
    /// are the only ones it documents as "not carrying a shard key". So a progression name without a
    /// colon cannot be a shard, whatever Marten decides to bookkeep next; the per-tenant high-water
    /// prefix is the one colon-carrying exception and is named explicitly.
    /// </para>
    /// </remarks>
    internal static bool IsBookkeepingRow(string progressionName) =>
        string.IsNullOrWhiteSpace(progressionName)
        || !progressionName.Contains(':', StringComparison.Ordinal)
        || progressionName.StartsWith(TenantHighWaterPrefix, StringComparison.OrdinalIgnoreCase);

    private static string ProjectionNameOf(string shardName)
    {
        int separator = shardName.IndexOf(':', StringComparison.Ordinal);
        return separator > 0 ? shardName[..separator] : shardName;
    }

    private static IEnumerable<string> ShardIdentities(ISubscriptionSource source)
    {
        ShardName[] shards;
        try
        {
            shards = source.ShardNames();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A composite projection can refuse to enumerate its stages; the bundle is then one row named
            // after the projection, which is how it is driven anyway.
            return [source.Name + ":All"];
        }

        return shards.Length == 0 ? [source.Name + ":All"] : shards.Select(static x => x.Identity);
    }

    /// <summary>
    /// A composite projection's members, by the shard identity each records its progress under, or none for any other
    /// projection.
    /// </summary>
    /// <remarks>
    /// Floor-safe, and the composite's own rule: <c>ProjectionStage.BuildExecution</c> names each member's shard
    /// <c>ShardName.Compose(member.Name, tenantId: parent.TenantId, version: member.Version)</c> (JasperFx 2.74.0 and
    /// 2.95.1), and the store-global form of that is what is listed here, as <see cref="ShardIdentities" /> lists a
    /// projection's. <c>CompositeProjection.AllProjections()</c> is public at both ends. JasperFx 2.95.1's
    /// <c>IEventStore.RegisteredShardNames(includeCompositeMembers: true)</c> would say the same, but it is a call on the
    /// event store, which the studio makes none of (<c>StorageEnsuringCallTests</c>).
    /// </remarks>
    internal static IReadOnlyList<string> CompositeMemberIdentities(ISubscriptionSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (source is not JasperFx.Events.Projections.Composite.CompositeProjection<IDocumentOperations, IQuerySession> composite)
        {
            return [];
        }

        try
        {
            return
            [
                .. composite.AllProjections()
                    .Select(static member => ShardName.Compose(member.Name, version: member.Version).Identity)
                    .Distinct(StringComparer.OrdinalIgnoreCase),
            ];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A composite that will not enumerate its members still runs; its members' rows then read as unregistered, as
            // they always did, rather than the page failing.
            return [];
        }
    }

    private static ISubscriptionSource? FindSource(IDocumentStore store, string projectionName)
    {
        foreach (ISubscriptionSource source in store.Options.Events.Projections())
        {
            if (string.Equals(source.Name, projectionName, StringComparison.OrdinalIgnoreCase))
            {
                return source;
            }
        }

        return null;
    }

    /// <summary>
    /// The tables a rebuild would rewrite, by matching the projection's published types against the
    /// document types this store knows - leaving out every type <c>IsDocumentTypeVisible</c> hides, whose
    /// table name is never shown.
    /// </summary>
    private List<string> TablesFor(IDocumentStore store, ISubscriptionSource source)
    {
        HashSet<Type> published = [.. PublishedTypesOf(source)];
        Func<Type, bool>? isVisible = options.Value.IsDocumentTypeVisible;

        List<string> tables = [];
        foreach (IDocumentType documentType in store.Options.AllKnownDocumentTypes())
        {
            if (published.Contains(documentType.DocumentType) && isVisible?.Invoke(documentType.DocumentType) != false)
            {
                tables.Add(documentType.TableName.QualifiedName);
            }
        }

        tables.Sort(StringComparer.OrdinalIgnoreCase);
        return tables;
    }

    /// <summary>
    /// The document types a projection writes (<c>IProjectionSource.PublishedTypes()</c>): none for a subscription,
    /// and none for a projection that will not describe itself - which still rebuilds; the dialog just cannot list
    /// its tables, and says so by listing none.
    /// </summary>
    internal static IReadOnlyList<Type> PublishedTypesOf(ISubscriptionSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (source is not IProjectionSource<IDocumentOperations, IQuerySession> projection)
        {
            return [];
        }

        try
        {
            return [.. projection.PublishedTypes().Distinct()];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [];
        }
    }

    private static string ModeOf(IDocumentStore store)
    {
        try
        {
            return store.Options.Events.Daemon.AsyncMode.ToString();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return "Unknown";
        }
    }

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

    /// <summary>
    /// Reads one fact off the daemon, treating a throwing default interface implementation as "unknown".
    /// </summary>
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

    /// <summary>What the database said, before the tracker and the daemon are consulted.</summary>
    /// <param name="Projections">The static model, from the store's own options.</param>
    /// <param name="Progress">The progression rows this database holds.</param>
    /// <param name="HighWaterMark">The event sequence's high-water mark, or zero when there is none.</param>
    /// <param name="HasEventStore">
    /// Whether this database has an event store at all. <see langword="false" /> is not "nothing has
    /// happened yet": it is "there is nothing here to have happened in", and the studio will not create
    /// one to find out (hard rule 14).
    /// </param>
    /// <param name="ReadAt">When this was read.</param>
    /// <param name="Rows">
    /// The rows behind <paramref name="Progress" />, by name, for what a <c>ShardState</c> cannot carry at the floor:
    /// <c>last_updated</c>, the per-row thresholds and the server's read time.
    /// </param>
    private sealed record StoredProjections(
        IReadOnlyList<ProjectionInfo> Projections,
        IReadOnlyList<ShardState> Progress,
        long HighWaterMark,
        bool HasEventStore,
        DateTimeOffset ReadAt,
        IReadOnlyDictionary<string, ProgressionRow>? Rows = null);

    /// <summary>The lease handed out when there is no tracker to watch.</summary>
    private sealed class NullLease : IDisposable
    {
        public static NullLease Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}
