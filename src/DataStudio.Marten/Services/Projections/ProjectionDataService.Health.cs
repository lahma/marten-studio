using DataStudio.Database.Services.Health;
using JasperFx.Events.Daemon;
using JasperFx.Events.Projections;
using JasperFx.Events.Subscriptions;

using Marten;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Configuration;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Database;
using DataStudio.Marten.Services.Health.Checks;

using Microsoft.Extensions.Logging;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Database.Services.Database;
using DataStudio.Services;

namespace DataStudio.Marten.Services.Projections;

/// <summary>
/// H2's half of the projections service: the high-water Explain, a start that is checked rather than assumed, and
/// rebuild awareness.
/// </summary>
internal sealed partial class ProjectionDataService
{
    /// <summary>
    /// The longest the Explain's statements may run: the health advisor's own bound, because they are the same kind of
    /// read (<c>pg_locks</c> and <c>pg_stat_activity</c>).
    /// </summary>
    private static readonly TimeSpan ExplainStatementTimeout = HealthSweeper.MaxStatementTimeout;

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <b>On demand, never on a poll.</b> The questions are a lock-table and a process-array scan; they are asked when
    /// somebody presses Explain and at no other time.
    /// </para>
    /// <para>
    /// <b>Gated as the advisor gates.</b> The scope is resolved first (the store policy for the scope as selected); the
    /// database as a whole is then asked with <c>TenantId = null</c>, because every number here is every tenant's; and
    /// the sessions are named only with <c>ViewDatabaseActivity</c> on and the write policy passing, against the same
    /// tenant-less resource. A visitor without it gets the counts and ages. Naming them is audited, once per press.
    /// </para>
    /// <para>
    /// <b>Through the health runner.</b> Each statement runs in its own read-only transaction under the advisor's
    /// <c>statement_timeout</c> and <c>lock_timeout</c>, as <c>SqlConsoleRole</c> when one is set, with
    /// <c>search_path</c> pinned - and is recorded for "Show SQL".
    /// </para>
    /// <para>
    /// <b>One read a minute, per database, for everyone.</b> The read is shared through
    /// <see cref="HighWaterExplainCache" /> - single-flight, kept for a minute across circuits (plan §8) - and each
    /// visitor's gate is applied to it afterwards: whether the sessions are named, and every statement masked for that
    /// visitor's withheld schemas (D27) or withheld outright when they cannot be read.
    /// </para>
    /// </remarks>
    public async Task<HighWaterExplanation> ExplainHighWaterAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ResolvedScope resolved = await resolver.ResolveAsync(scope, null, cancellationToken).ConfigureAwait(false);
        StudioScope whole = new(resolved.Registration.Key, resolved.Database.Id.Identity, null);

        if (!await authorization.IsAuthorizedAsync(whole, capability: null, cancellationToken).ConfigureAwait(false))
        {
            return HighWaterExplanation.Refused(
                "The Explain reads the whole database's sessions, so it needs the store policy to allow this database as a whole, "
                + "with no tenant selected in the policy's resource.");
        }

        if (resolved.Store.Options.Events.UseTenantPartitionedEvents)
        {
            return HighWaterExplanation.Refused(DaemonCheckConfiguration.TenantPartitionedReason);
        }

        (bool details, string? withheld) = await ActivityGateAsync(whole, cancellationToken).ConfigureAwait(false);

        HighWaterExplainRead read = await explainCache
            .GetAsync(resolved.Registration.Key + "|" + resolved.Database.Id.Identity, token => ReadExplainAsync(resolved, token), cancellationToken)
            .ConfigureAwait(false);

        if (read.Unavailable is { } unavailable)
        {
            return HighWaterExplanation.Refused(unavailable) with { Statements = read.Statements };
        }

        HighWaterReading reading = read.Reading!;

        if (!reading.IsPinnedBehindGap || reading.StuckSince is not { } pinnedSince)
        {
            return new HighWaterExplanation
            {
                IsPinned = false,
                Mark = reading.Mark,
                AskedAt = reading.ServerNow,
                DetailsShown = details,
                DetailsWithheldReason = withheld,
                Statements = read.Statements,
            };
        }

        IReadOnlyList<HighWaterSuspect> sessions = read.Sessions;
        IReadOnlyList<PreparedTransactionInfo> prepared = read.Prepared;
        List<HighWaterSuspect> counted = [.. sessions.Where(static x => x.RuledOutBecause is null)];
        DateTimeOffset? oldest = counted.Min(static x => x.TransactionStart);

        IReadOnlyList<HighWaterSuspect> shown = [];
        if (details)
        {
            StatementScreen screen = await StatementScreenAsync(whole, resolved, cancellationToken).ConfigureAwait(false);
            shown = [.. sessions.Select(x => x with { Query = ExplainQueryText.Present(x.Query, x.QueryTruncated, screen) })];
        }

        HighWaterExplanation explanation = new()
        {
            IsPinned = true,
            Mark = reading.Mark,
            PinnedSince = pinnedSince,
            PinnedFor = reading.PinnedFor,
            AskedAt = reading.ServerNow,
            OpenTransactions = counted.Count,
            EventsWriteLockHolders = counted.Count(static x => x.HoldsEventsWriteLock),
            Writers = counted.Count(static x => x.HasTransactionId),
            RuledOut = sessions.Count - counted.Count,
            HiddenWriters = (int) Math.Min(read.HiddenWriters, int.MaxValue),
            PreparedBeforePin = prepared.Count(x => x.Prepared <= pinnedSince),
            PreparedTransactions = prepared.Count,
            OldestOpenTransaction = oldest is { } start ? reading.ServerNow - start : null,
            DetailsShown = details,
            DetailsWithheldReason = withheld,
            Sessions = shown,
            Prepared = details ? prepared : [],
            Statements = read.Statements,
        };

        if (details && (sessions.Count > 0 || prepared.Count > 0))
        {
            audit.Record(
                "ExplainHighWater",
                "high-water mark " + reading.Mark,
                StudioActionOutcome.Succeeded,
                $"Named {sessions.Count} session(s) and {prepared.Count} prepared transaction(s) that could hold the mark.",
                StudioCapability.ViewDatabaseActivity,
                whole);
        }

        return explanation;
    }

    /// <summary>
    /// Each shard's lag trend from the health advisor's samples, judged as D04 judges it - read at the gate the samples
    /// were written at.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Behind the database gate.</b> The daemon checks that write these series are <see cref="HealthGate.Database" />
    /// checks - every number is the whole database's - so the history is read with
    /// <see cref="HealthHistoryView.VisibleAt" /> at that gate only for a visitor the store policy passes for the
    /// database as a whole (already asked, when the selected scope has no tenant), and at <see cref="HealthGate.None" />,
    /// which holds none of them, for anyone else. No number crosses a gate on its way to an arrow.
    /// </para>
    /// <para>
    /// <b>Judged where the facts are.</b> Here the daemon's state is in hand - a rebuild the daemon reports, each agent's
    /// status - so the arrow is withheld exactly where D04 would be, and for the
    /// same reasons (<see cref="ProjectionTrend.Judged" />). Samples older than three health intervals (and at least
    /// five minutes) draw no arrow at all.
    /// </para>
    /// </remarks>
    private async Task<IReadOnlyDictionary<string, ShardTrend>> TrendsAsync(
        ResolvedScope resolved,
        DaemonStatus daemon,
        IReadOnlyList<ShardProgress> progress,
        CancellationToken cancellationToken)
    {
        Dictionary<string, ShardTrend> trends = new(StringComparer.OrdinalIgnoreCase);
        HealthHistoryView raw = healthHistory.Read(resolved.Registration.Key, resolved.Database.Id.Identity);

        if (raw.Samples.Count == 0 || progress.Count == 0)
        {
            return trends;
        }

        bool wholeDatabase = resolved.Scope.TenantId is null
            || await authorization.IsAuthorizedAsync(
                    new StudioScope(resolved.Registration.Key, resolved.Database.Id.Identity, null), capability: null, cancellationToken)
                .ConfigureAwait(false);

        HealthHistoryView history = raw.VisibleAt(wholeDatabase ? HealthGate.Database : HealthGate.None);

        TimeSpan freshness = settings.EffectiveHealthInterval * 3;
        if (freshness < TimeSpan.FromMinutes(5))
        {
            freshness = TimeSpan.FromMinutes(5);
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;

        foreach (ShardProgress shard in progress)
        {
            // The host's thresholds for this projection win over what the samples carried from the row (LagThresholdResolver).
            ShardTrend trend = LagThresholdResolver.Apply(
                ProjectionTrend.For(history, shard.ShardName),
                LagThresholdResolver.OptionFor(options.Value.ProjectionLagThresholdsByName.AsStore(), shard.ProjectionName));

            if (trend.MeasuredAt is not { } at || now - at > freshness)
            {
                continue;
            }

            bool rebuilding = daemon.IsRebuildingHere(shard.ProjectionName);

            string? agentHere = daemon.IsHostedHere
                ? daemon.Agents.FirstOrDefault(x => string.Equals(x.ShardName, shard.ShardName, StringComparison.OrdinalIgnoreCase))?.Status
                : null;

            trends[shard.ShardName] = ProjectionTrend.Judged(MartenStoreText.Instance, trend, rebuilding, agentHere);
        }

        return trends;
    }

    /// <summary>
    /// What this visitor's statements are checked against - the same screen Database › Sessions uses, from the database
    /// browser's own gate - or <see cref="StatementScreen.Unchecked" /> when the gate could not be read, which withholds
    /// every statement rather than showing one unmasked.
    /// </summary>
    private async Task<StatementScreen> StatementScreenAsync(StudioScope whole, ResolvedScope resolved, CancellationToken cancellationToken)
    {
        bool hidesDocumentTypes = options.Value.IsDocumentTypeVisible is not null;

        try
        {
            DatabaseGateRead gate = await databaseAccess.GateAsync(whole, resolved, cancellationToken).ConfigureAwait(false);
            return StatementScreen.Of(gate, hidesDocumentTypes);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(exception, "Data Studio could not read the schema gate to mask the Explain's statements for {DatabaseId}", resolved.Database.Id.Identity);
            }

            return StatementScreen.Unchecked(hidesDocumentTypes);
        }
    }

    /// <summary>The Explain's questions, put once - what <see cref="HighWaterExplainCache" /> shares.</summary>
    private async Task<HighWaterExplainRead> ReadExplainAsync(ResolvedScope resolved, CancellationToken cancellationToken)
    {
        IReadOnlyStoreOptions storeOptions = resolved.Store.Options;
        string schema = storeOptions.Events.DatabaseSchemaName;
        int lockId = DaemonCheckConfiguration.DaemonLockIdOf(storeOptions);
        IReadOnlyList<long> lockKeys = DaemonCheckConfiguration.LockKeysFor(schema, DaemonCheckConfiguration.AsyncShardsOf(resolved.Store), lockId);

        // Marten also rules out a session holding a lock the application registered as ignored for gap detection (#5791);
        // a key that is also the daemon's own is the daemon's.
        IReadOnlyList<long> ignoredLockKeys = [.. DaemonCheckConfiguration.IgnoredGapLockKeysOf(storeOptions).Except(lockKeys)];

        MartenOptions studio = options.Value;
        ReadOnlySqlOptions sessionOptions = new()
        {
            StatementTimeout = studio.QueryTimeout < ExplainStatementTimeout ? studio.QueryTimeout : ExplainStatementTimeout,
            Role = studio.SqlConsoleRole,
        };

        await using HealthConnection connection = new(resolved.Target);
        HealthSqlRunner sql = new(connection, sessionOptions, observer: null);
        HealthCheckContext context = new(
            resolved, settings, MartenHealthRuntime.Current, NoServices.Instance, sql, DateTimeOffset.UtcNow,
            new HealthSweepMemo(), cancellationToken);

        EventStoreRelations shape = await EventHealth.ShapeAsync(context, cancellationToken).ConfigureAwait(false);

        if (!shape.HasHighWater)
        {
            return new HighWaterExplainRead(EventStoreRelations.NoEventStoreReason, null, [], [], 0, sql.Statements);
        }

        HighWaterReading reading = await HighWaterReading.ReadAsync(context, schema, cancellationToken).ConfigureAwait(false);

        if (!reading.IsPinnedBehindGap || reading.StuckSince is not { } pinnedSince)
        {
            return new HighWaterExplainRead(null, reading, [], [], 0, sql.Statements);
        }

        DateTimeOffset? fence = reading.FenceUpdated is { } fenced && reading.FenceMark is { } fenceMark && fenceMark <= reading.Mark
            ? fenced
            : null;

        var sessionsQuery = HealthDaemonQueries.ExplainSessions(schema, lockKeys, ignoredLockKeys, pinnedSince, fence);
        IReadOnlyList<HighWaterSuspect> sessions = await sql.QueryAsync(
                sessionsQuery,
                static reader => new HighWaterSuspect(
                    reader.GetInt32(0),
                    Text(reader, 1),
                    Text(reader, 2),
                    Text(reader, 3),
                    HighWaterReading.NullableTime(reader, 4),
                    Text(reader, 5),
                    HighWaterReading.NullableTime(reader, 6),
                    Text(reader, 7) is { } type ? type + (Text(reader, 8) is { } wait ? " / " + wait : string.Empty) : null,
                    Text(reader, 9),
                    reader.GetBoolean(10),
                    reader.GetBoolean(11),
                    reader.GetBoolean(12)
                        ? "idle in transaction since before the gap's numbers were handed out"
                        : reader.GetBoolean(13)
                            ? "holds this daemon's own leadership lock and has written nothing"
                            : reader.GetBoolean(15)
                                ? "holds an advisory lock this store registered as ignored for gap detection and has written nothing"
                                : null,
                    reader.GetBoolean(14)),
                cancellationToken)
            .ConfigureAwait(false);

        var preparedQuery = HealthDaemonQueries.ExplainPreparedTransactions();
        IReadOnlyList<PreparedTransactionInfo> prepared = await sql.QueryAsync(
                preparedQuery,
                static reader => new PreparedTransactionInfo(reader.GetString(0), Text(reader, 1), reader.GetFieldValue<DateTimeOffset>(2)),
                cancellationToken)
            .ConfigureAwait(false);

        var hiddenQuery = HealthDaemonQueries.ExplainHiddenWriters();
        long hidden = await sql.ScalarAsync<long>(hiddenQuery, cancellationToken).ConfigureAwait(false);

        return new HighWaterExplainRead(null, reading, sessions, prepared, hidden, sql.Statements);
    }

    /// <summary>
    /// <c>ViewDatabaseActivity</c>, in the advisor's order: the capability (and <c>ReadOnly</c>), then the write policy
    /// with the capability named, against the database as a whole.
    /// </summary>
    private async Task<(bool Passes, string? Reason)> ActivityGateAsync(StudioScope whole, CancellationToken cancellationToken)
    {
        if (!capabilities.IsEnabled(StudioCapability.ViewDatabaseActivity))
        {
            return (false, capabilities.ReadOnly
                ? "Naming sessions needs ViewDatabaseActivity, and " + capabilities.ReadOnlyOptionName + " is true, which turns " + capabilities.EveryCapabilityOff + " off."
                : "Naming sessions needs " + StudioCapabilityGuard.OptionName(StudioCapability.ViewDatabaseActivity) + ".");
        }

        bool allowed = await authorization.IsAuthorizedAsync(whole, StudioCapability.ViewDatabaseActivity, cancellationToken).ConfigureAwait(false);

        return allowed
            ? (true, null)
            : (false, "Naming sessions needs your account's write policy to allow ViewDatabaseActivity for this database.");
    }

    /// <summary>The registered projections the daemon here says it is rebuilding.</summary>
    private static List<string> RebuildingProjectionsOf(IProjectionDaemon daemon, IDocumentStore store)
    {
        List<string> rebuilding = [];

        foreach (ISubscriptionSource source in store.Options.Events.Projections())
        {
            if (source.Lifecycle == ProjectionLifecycle.Async && IsBeingRebuilt(daemon, source))
            {
                rebuilding.Add(source.Name);
            }
        }

        return rebuilding;
    }

    private static bool IsBeingRebuilt(IProjectionDaemon daemon, ISubscriptionSource source)
    {
        foreach (string identity in ShardIdentities(source))
        {
            if (ShardName.TryParse(identity, out ShardName? shard) && shard is not null && DaemonLightUp.IsRebuilding(daemon, shard))
            {
                return true;
            }
        }

        return false;
    }

    private static string? Text(Npgsql.NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    /// <summary>The services the Explain's health context is given: none - the Explain asks for none.</summary>
    private sealed class NoServices : IServiceProvider
    {
        public static NoServices Instance { get; } = new();

        public object? GetService(Type serviceType) => null;
    }
}
