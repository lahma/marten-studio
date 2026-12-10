using System.Globalization;
using System.Reflection;

using DataStudio.Postgres.Services.Sources;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Aurora;
using DataStudio.Postgres.Services.Replication;
using DataStudio.Postgres.Services.Schema;
using DataStudio.Postgres.Services.Server;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace DataStudio.Postgres.Services.Health.Checks;

/// <summary>What T05 reads: the indexes, the tables' write counters, and how long the counters have counted.</summary>
/// <param name="ReadAt">When they were read.</param>
/// <param name="Indexes">The indexes on the declared tables.</param>
/// <param name="Tables">The declared tables, for their write volume.</param>
/// <param name="Database">The database-wide facts the table read carries.</param>
/// <param name="Elsewhere">
/// Why this server's scan counters may not be every scan there is: a multi-host data source, whose reads may be served by a
/// standby, standbys that stream from this server, or an Aurora cluster's readers - each counts its own index scans, not the
/// primary's the advisor reads.
/// </param>
internal sealed record UnusedIndexFacts(
    DateTimeOffset ReadAt,
    IReadOnlyList<IndexFacts> Indexes,
    IReadOnlyList<TableFacts> Tables,
    DatabaseStatistics Database,
    ScansElsewhere Elsewhere = ScansElsewhere.None)
{
    /// <summary>
    /// How many standbys or readers <see cref="Elsewhere" /> names, or <see langword="null" /> when it could not be counted
    /// (a read that failed gives the cautious answer without a number).
    /// </summary>
    public long? ElsewhereCount { get; init; }

    /// <summary>The foreign keys of the judged tables, for the indexes one of them needs (<see cref="UnusedIndexCheck" />).</summary>
    public IReadOnlyList<HealthForeignKeyRow> Keys { get; init; } = [];

    /// <summary>The tables locked for a schema change, which are not judged this sweep (<see cref="HealthIndexRead.LockedTables" />).</summary>
    public IReadOnlySet<string> LockedTables { get; init; } = HealthIndexRead.Empty.LockedTables;

    /// <summary>
    /// The statistics window's signals and the counters' oldest recorded moment (<see cref="UsageGuard" />), or
    /// <see langword="null" /> in a unit test that judges the window through <see cref="HealthEvaluation.Statistics" /> alone.
    /// </summary>
    public UsageWindowReading? Usage { get; init; }

    /// <summary>
    /// The previous regular sweep's recorded horizon (<see cref="UnusedIndexCheck.HorizonSeries" />: that read's snapshot horizon, raised past the
    /// newest index row it saw), or <see langword="null" /> at the process's first sweep of the database: nothing is then flagged as appearing
    /// (#181). T05's own; <see cref="UnusedIndexCheck.Select" /> never reads it.
    /// </summary>
    public long? PreviousHorizon { get; init; }

    /// <summary>
    /// When the advisor first saw each index it is still watching, by OID (<see cref="UnusedIndexCheck.WatchSeries" />): the sightings the
    /// previous sweep wrote too, which this sweep refreshes while the index stays unscanned. T05's own; empty in a unit test without a history.
    /// </summary>
    public IReadOnlyDictionary<uint, DateTimeOffset> Watched { get; init; } = new Dictionary<uint, DateTimeOffset>();

    /// <summary>
    /// Whether the statistics window this sweep reads says the counters were reset: the sightings are then not refreshed, and lapse
    /// (<see cref="UnusedIndexCheck.Sample" />). T05's own.
    /// </summary>
    public bool CountersReset { get; init; }

    /// <summary>The indexes of the tables locked for a schema change, read but not judged: <see cref="UnusedIndexCheck.Sample" /> still sights a new one. T05's own.</summary>
    public IReadOnlyList<IndexFacts> LockedIndexes { get; init; } = [];

    /// <summary>
    /// The indexes built on a judged partitioned table's partitions that none of the table's own indexes holds
    /// (<see cref="HealthIndexRead.PartitionIndexes" />, #178): each is judged by its own scans against its partition's writes
    /// (<see cref="HealthIndexRow.PartitionWrites" />), and counts, with the table's own, in what a foreign key needs.
    /// </summary>
    public IReadOnlyList<IndexFacts> PartitionIndexes { get; init; } = [];

    /// <summary>
    /// The schemas of the judged tables that sit in the source's own schemas (<see cref="HealthIndexRead.OwnSchemas" />): a partition
    /// in one of them adds nothing to a finding's gate (<see cref="TableText.GatedSchemas" />).
    /// </summary>
    public IReadOnlySet<string> OwnSchemas { get; init; } = HealthIndexRead.Empty.OwnSchemas;
}

/// <summary>An index <see cref="UnusedIndexCheck" /> reports, with what it was judged on.</summary>
/// <param name="Index">The index.</param>
/// <param name="Table">Its table's facts.</param>
/// <param name="Writes">Inserts, updates and deletes the table has taken since the counters began.</param>
/// <param name="LastScan">When it was last scanned, for one not scanned for a month; <see langword="null" /> for one never scanned.</param>
/// <param name="WatchedSince">
/// When the advisor first saw it, for one never scanned that it has watched for 7 days or more (#181): nothing records when an index was
/// created, so it is judged from that sweep; <see langword="null" /> otherwise.
/// </param>
internal sealed record UnusedIndexCandidate(IndexFacts Index, TableFacts Table, long Writes, DateTimeOffset? LastScan, DateTimeOffset? WatchedSince);

/// <summary>
/// Which indexes T05 reports: what <see cref="UnusedIndexCheck.Select" /> decides before a finding is worded, and T04 reads to
/// judge the two checks together (#192).
/// </summary>
/// <param name="Usage">The window the verdict was judged over, or <see langword="null" /> when it was withheld.</param>
/// <param name="Withheld">The status text of a withheld verdict (no window measured, or one too short or reset), or <see langword="null" />.</param>
/// <param name="Reported">The indexes reported, in the order the facts hold them; empty when withheld.</param>
/// <param name="KeptForKeys">How many unused indexes were kept because a foreign key needs them.</param>
/// <param name="Watching">How many never-scanned candidates are not judged yet: the advisor first saw each less than 7 days ago (#181).</param>
internal sealed record UnusedIndexSelection(
    UsageWindow? Usage,
    string? Withheld,
    IReadOnlyList<UnusedIndexCandidate> Reported,
    int KeptForKeys,
    int Watching);

/// <summary>Why a server's index scan counters may not hold every scan an index has had.</summary>
internal enum ScansElsewhere
{
    /// <summary>Nothing says another server serves reads.</summary>
    None,

    /// <summary>The data source names several hosts, one of which may be a standby.</summary>
    MultiHostSource,

    /// <summary>Physical standbys stream from this server (<c>pg_stat_replication</c>).</summary>
    StreamingStandbys,

    /// <summary>The Aurora cluster has reader instances.</summary>
    AuroraReaders,

    /// <summary>The server's own facts could not be read, so nothing says whether another server counts scans: the cautious answer.</summary>
    Undetermined,
}

/// <summary>What a read answered, or that it failed the way evidence is refused (<see cref="UnusedIndexCheck.IsCautiousFailure" />).</summary>
/// <typeparam name="T">The answer.</typeparam>
/// <param name="Value">The answer, when the read did not fail.</param>
/// <param name="Failed">Whether it failed in a way that gives the cautious answer.</param>
internal readonly record struct Observed<T>(T? Value, bool Failed)
{
    /// <summary>A read that answered.</summary>
    public static Observed<T> Answer(T value) => new(value, false);

    /// <summary>A read that failed the cautious way.</summary>
    public static Observed<T> Refused => new(default, true);
}

/// <summary>The two facts of a server that T05 asks about its counters.</summary>
/// <param name="Aurora">Whether it is an Aurora instance.</param>
/// <param name="InRecovery">Whether it is itself a standby.</param>
internal readonly record struct ServerShape(bool Aurora, bool InRecovery);

/// <summary>
/// T05: an index nothing has scanned - since the counters began, or (PostgreSQL 16+) for thirty days - on a table that is
/// written to a lot.
/// </summary>
/// <remarks>
/// <para>
/// The Indexes tab's "never used" flag with the two facts that make it worth acting on: the table's write
/// volume, which is what the index costs, and the index's size. A unique or primary-key index is never
/// reported - it enforces something whether or not anything reads it - and neither is one Marten adds by
/// itself or the event store declares, which no line of the host's removes.
/// </para>
/// <para>
/// <b>Never over a short or reset window</b> (issue #8 G4, <see cref="UsageGuard" />). <c>pg_stat_reset()</c>, a crash, a
/// restore, a pre-18 <c>pg_upgrade</c> and a failover all zero <c>idx_scan</c>, and an index used by a weekly job looks
/// unused for most of the week. So no finding is made until the counters have counted for seven days and do not look reset;
/// until then the status row says why. This replaces 0.4's Info-until-a-day-of-samples rule (<c>MinCounterAge</c>): a finding
/// is a Warning or nothing.
/// </para>
/// <para>
/// <b>Not scanned for thirty days</b> (PostgreSQL 16+). <c>last_idx_scan</c>, set at the statistics flush after a scan and
/// readable by every role (B0 G4), adds the index that was used once and never since: one last scanned more than
/// <see cref="NotScannedFor" /> ago is unused too, with the date in the evidence.
/// </para>
/// <para>
/// <b>A server whose scans may be counted elsewhere is Info always</b> (<see cref="ScansElsewhere" />): a multi-host data
/// source, whose reads may be served by a standby; standbys that stream from this server; an Aurora cluster's readers. Each
/// counts its own index scans, nothing read on this primary proves anything about theirs, and the finding says to check every
/// one before removing the index.
/// </para>
/// <para>
/// <b>Never an index a foreign key needs</b> (#177's neighbour): an index whose only job is a foreign key's lookup keeps
/// <c>idx_scan</c> at 0 until a referenced row is deleted. When removing the index would leave a key less covered
/// (<see cref="ForeignKeyCoverage.Judge" />) it is not reported, at any table size, and the status row counts how many were kept.
/// </para>
/// <para>
/// <b>An index the advisor saw appear is judged from the sweep that first saw it</b> (#181). A created index's counters begin at its
/// creation, but T05 judges on the database's window, so an index created two days ago would read "unused in 30 days". Nothing in the
/// catalog dates an index (its row's <c>xmin</c> is a transaction number; a time needs <c>track_commit_timestamp</c>), so each sweep
/// records its index read's snapshot horizon, raised past the newest index row it saw (<see cref="HorizonSeries" />), and an index whose row
/// was written at or after the previous sweep's horizon is sighted (<see cref="WatchSeries" />) and, never scanned, not judged until it has
/// been watched for 7 days. The sighting is refreshed while the index stays unscanned, so the finding can say since when. An index present
/// at the process's first sweep keeps the counters' whole window: the history is in memory.
/// </para>
/// </remarks>
[HealthCheck("T05", HealthArea.Tables, HealthCostTier.Catalog, "Unused index on a write-heavy table")]
internal sealed class UnusedIndexCheck : HealthCheck<UnusedIndexFacts>
{
    /// <summary>Inserts, updates and deletes on the table since the counters began, before an unused index costs enough.</summary>
    public const long MinWrites = 100_000;

    /// <summary>The smallest index worth a finding.</summary>
    public const long MinIndexBytes = 1024 * 1024;

    /// <summary>How long ago an index's last scan (<c>last_idx_scan</c>, PostgreSQL 16+) must be for it to count as unused.</summary>
    public static readonly TimeSpan NotScannedFor = TimeSpan.FromDays(30);

    /// <inheritdoc />
    public override async Task<UnusedIndexFacts> GatherAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        UnusedIndexFacts selection = await GatherSelectionAsync(context).ConfigureAwait(false);
        (ScansElsewhere elsewhere, long? count) = await ReadElsewhereAsync(context).ConfigureAwait(false);

        // The index read is the sweep's shared one, so this is no second statement.
        HealthIndexRead read = await HealthTables.IndexReadAsync(context).ConfigureAwait(false);
        HealthHistoryView history = HistoryOf(context);

        return selection with
        {
            Elsewhere = elsewhere,
            ElsewhereCount = count,
            LockedIndexes = read.LockedIndexes,
            PreviousHorizon = history.Trend(HorizonSeries).Latest is { } horizon ? (long) horizon : null,
            Watched = WatchedIn(history),
            CountersReset = selection.Usage is { } usage && StatisticsWindow.Compute(usage.Reading, history).LooksReset,
        };
    }

    /// <summary>
    /// The series of a sweep's horizon: the index read's snapshot horizon (<see cref="HealthIndexRow.SnapshotHorizon" />), raised past the newest
    /// index row the read saw. Every index a later read sees whose row was written at or after it appeared since (#181). It is raised because a
    /// transaction older than an index, still running, holds the snapshot's horizon back, and an index a sweep saw must never read as having
    /// appeared since that sweep.
    /// </summary>
    public const string HorizonSeries = "tables.index-horizon";

    /// <summary>
    /// The family of T05's sightings (<see cref="HealthSamplePart.Remembered" />), followed by an index's OID in invariant decimal: an
    /// index the advisor saw appear, whose first sighting dates it (#181).
    /// </summary>
    public const string WatchSeries = "tables.index-watch:";

    /// <summary>T05's own gate, which the sweep stamps on every series it writes and at which it reads them back.</summary>
    private static readonly HealthGate OwnGate = typeof(UnusedIndexCheck).GetCustomAttribute<HealthCheckAttribute>()!.Gate;

    /// <summary>
    /// This database's regular history as it stands before this sweep's append, read at T05's own gate: memory, not a statement.
    /// Empty without a history (a unit test).
    /// </summary>
    private static HealthHistoryView HistoryOf(HealthCheckContext context)
    {
        HealthHistory? history = context.Services.GetService<HealthHistory>();

        return history is null
            ? HealthHistoryView.Empty
            : history.Read(context.StoreKey, HealthHistory.RingOf(context.DatabaseId, HealthSweepKind.Regular)).VisibleAt(OwnGate);
    }

    /// <summary>
    /// When the history first saw each index T05 is still watching, by OID: the sightings the previous sweep wrote too. One it did not write -
    /// this sweep did not refresh it, because the index had been scanned, the counters reset or <see cref="WatchedCapacity" /> newer sightings
    /// crowded it out - has lapsed, and is never taken up again.
    /// </summary>
    internal static IReadOnlyDictionary<uint, DateTimeOffset> WatchedIn(HealthHistoryView history)
    {
        ArgumentNullException.ThrowIfNull(history);

        Dictionary<uint, DateTimeOffset> watched = [];
        HealthTrend horizons = history.Trend(HorizonSeries);

        if (horizons.Points.Count == 0)
        {
            return watched;
        }

        DateTimeOffset previous = horizons.Points[^1].At;

        foreach ((string series, HealthSighting sighting) in history.Sightings)
        {
            if (sighting.Last >= previous
                && series.StartsWith(WatchSeries, StringComparison.Ordinal)
                && uint.TryParse(series.AsSpan(WatchSeries.Length), NumberStyles.None, CultureInfo.InvariantCulture, out uint oid))
            {
                watched[oid] = sighting.First;
            }
        }

        return watched;
    }

    /// <summary>
    /// How many sightings T05 refreshes in one sweep: the ones with the newest first-seen time. The others lapse, and their findings use the
    /// whole window's words.
    /// </summary>
    public const int WatchedCapacity = 256;

    /// <inheritdoc />
    /// <remarks>
    /// The horizon (<see cref="HorizonSeries" />: the read's snapshot horizon, raised past the newest index row it saw), and a sighting for
    /// each index the advisor has just seen appear (its row was written at or after the previous sweep's horizon) or is still watching: a judged
    /// table's or a locked one's. A sighting outlives the ring and is refreshed at every sweep while its index stays unscanned, so its first
    /// time stays the first sighting; it stops at the first scan or at counters that look reset, and then lapses. At most
    /// <see cref="WatchedCapacity" /> are written: the ones first seen most recently (#181).
    /// </remarks>
    public override IEnumerable<HealthSamplePart> Sample(UnusedIndexFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        IndexFacts[] all = [.. facts.Indexes, .. facts.PartitionIndexes, .. facts.LockedIndexes];

        if (all.Length == 0)
        {
            yield break;
        }

        // Raised past every index row this read saw: a transaction older than an index, still running, holds the snapshot's horizon
        // back, and an index this sweep saw must never read as having appeared since it.
        long next = all[0].Row.SnapshotHorizon;

        foreach (IndexFacts index in all)
        {
            if (index.Row.RowXid is { } seen && seen >= next)
            {
                next = seen + 1;
            }
        }

        yield return new HealthSamplePart(HorizonSeries, next);

        Dictionary<uint, DateTimeOffset> sighted = [];

        foreach (IndexFacts index in all)
        {
            uint oid = index.Row.Oid;

            if (sighted.ContainsKey(oid))
            {
                continue;
            }

            bool appeared = facts.PreviousHorizon is { } horizon && index.Row.RowXid is { } xid && xid >= horizon;

            if (facts.Watched.TryGetValue(oid, out DateTimeOffset first))
            {
                // Refreshed while it is still never scanned (a partitioned index with no partitions yet has no count at all) and the counters
                // have not been reset: the sighting keeps its first time.
                if (index.Row.Scans is null or 0 && !facts.CountersReset)
                {
                    sighted[oid] = first;
                }
            }
            else if (appeared)
            {
                sighted[oid] = facts.ReadAt;
            }
        }

        foreach ((uint oid, _) in sighted.OrderByDescending(static x => x.Value).ThenBy(static x => x.Key).Take(WatchedCapacity))
        {
            yield return new HealthSamplePart(WatchSeries + oid.ToString(CultureInfo.InvariantCulture), 1) { Remembered = true };
        }
    }

    /// <summary>
    /// What <see cref="Select" /> needs, from the sweep's shared reads, and nothing about scans counted elsewhere (that stays
    /// <see cref="ScansElsewhere.None" />): it changes a finding's severity, never which indexes are reported. T04 reads this
    /// to judge with T05, and so never makes the server, Aurora or replication reads (#192).
    /// </summary>
    internal static async Task<UnusedIndexFacts> GatherSelectionAsync(HealthCheckContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        HealthIndexRead read = await HealthTables.IndexReadAsync(context).ConfigureAwait(false);
        IReadOnlyList<TableFacts> tables = await HealthTables.TablesAsync(context).ConfigureAwait(false);
        UsageWindowReading usage = await UsageGuard.ReadAsync(context).ConfigureAwait(false);
        IReadOnlyList<HealthForeignKeyRow> keys = await HealthTables.ForeignKeysAsync(context).ConfigureAwait(false);

        return new UnusedIndexFacts(context.Now, read.Indexes, tables, DatabaseStatistics.Of(tables))
        {
            LockedTables = read.LockedTables,
            Usage = usage,
            Keys = keys,
            PartitionIndexes = read.PartitionIndexes,
            OwnSchemas = read.OwnSchemas,
        };
    }

    /// <summary>
    /// Reads what <see cref="DecideElsewhere" /> needs, only as far as it needs it: the server's shape; then, on Aurora, the
    /// readers, or, on a server that is not itself a standby, the physical replication connections.
    /// </summary>
    private static async Task<(ScansElsewhere Elsewhere, long? Count)> ReadElsewhereAsync(HealthCheckContext context)
    {
        bool multiHost = IsMultiHost(context);

        if (multiHost)
        {
            return DecideElsewhere(true, default, default, default);
        }

        Observed<ServerShape> server = await ObserveAsync(async () =>
        {
            PostgresServerFacts facts = await PostgresServerFacts.SharedAsync(context).ConfigureAwait(false);
            return new ServerShape(facts.Platform.Kind == PostgresPlatformKind.AmazonAurora, facts.InRecovery);
        }).ConfigureAwait(false);

        Observed<int> readers = default;
        Observed<int> streams = default;

        if (!server.Failed && server.Value.Aurora)
        {
            readers = await ObserveAsync(async () => (await AuroraReplicaStatus.SharedAsync(context).ConfigureAwait(false)).Readers.Count).ConfigureAwait(false);
        }
        else if (!server.Failed && !server.Value.InRecovery)
        {
            streams = await ObserveAsync(async () => CountStreams((await StandbySnapshot.SharedAsync(context).ConfigureAwait(false)).Physical)).ConfigureAwait(false);
        }

        return DecideElsewhere(false, server, readers, streams);
    }

    private static async Task<Observed<T>> ObserveAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return Observed<T>.Answer(await read().ConfigureAwait(false));
        }
        catch (Exception exception) when (IsCautiousFailure(exception))
        {
            return Observed<T>.Refused;
        }
    }

    /// <summary>
    /// Whether a failed read gives the cautious answer rather than failing the check: a read the studio's account may not make
    /// or that the server cut short (<see cref="HealthTables.IsEvidenceRefused" />, also as an inner exception), or one that is
    /// unavailable here (<see cref="HealthCheckUnavailableException" />). Anything else propagates.
    /// </summary>
    internal static bool IsCautiousFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is HealthCheckUnavailableException
            || ((exception as PostgresException ?? exception.InnerException as PostgresException) is { } postgres
                && HealthTables.IsEvidenceRefused(postgres));
    }

    /// <summary>
    /// The physical replication connections that may be a standby: every readable one but a <c>pg_basebackup</c>'s
    /// backup connection (state <c>backup</c>; its WAL-streaming connection, <c>-X stream</c>, is still counted), and every one whose state the role may not read (the cautious count).
    /// </summary>
    internal static int CountStreams(IEnumerable<StandbyRow> physical)
    {
        ArgumentNullException.ThrowIfNull(physical);

        return physical.Count(static x => !string.Equals(x.State, "backup", StringComparison.Ordinal));
    }

    /// <summary>
    /// Why this server's counters may not hold every scan, in order: a multi-host data source; the server's own facts failing
    /// (undetermined); on Aurora, any reader (or the replica status failing); on a server that is not itself a standby, any
    /// replication connection that may be a standby (or the read failing). Pure: what was read, or that it failed, in; the
    /// reason and the count out - a count only when the read answered.
    /// </summary>
    /// <param name="multiHost">Whether the data source names several hosts, or could not be read.</param>
    /// <param name="server">The server's shape, when it was read.</param>
    /// <param name="readers">The Aurora readers, read only on Aurora.</param>
    /// <param name="streams">The replication connections that may be standbys, read only on a primary that is not Aurora.</param>
    internal static (ScansElsewhere Elsewhere, long? Count) DecideElsewhere(
        bool multiHost,
        Observed<ServerShape> server,
        Observed<int> readers,
        Observed<int> streams)
    {
        if (multiHost)
        {
            return (ScansElsewhere.MultiHostSource, null);
        }

        if (server.Failed)
        {
            return (ScansElsewhere.Undetermined, null);
        }

        if (server.Value.Aurora)
        {
            return readers.Failed ? (ScansElsewhere.AuroraReaders, null)
                : readers.Value > 0 ? (ScansElsewhere.AuroraReaders, readers.Value)
                : (ScansElsewhere.None, null);
        }

        if (server.Value.InRecovery)
        {
            return (ScansElsewhere.None, null);
        }

        return streams.Failed ? (ScansElsewhere.StreamingStandbys, null)
            : streams.Value > 0 ? (ScansElsewhere.StreamingStandbys, streams.Value)
            : (ScansElsewhere.None, null);
    }

    /// <summary>
    /// Whether the database is reached through more than one host - read off the settings of a connection the data
    /// source hands out, which is never opened.
    /// </summary>
    internal static bool IsMultiHost(HealthCheckContext context)
    {
        try
        {
            using NpgsqlConnection unopened = context.Target.CreateNpgsqlConnection(StudioConnectionUsage.ReadWrite);
            return IsMultiHost(unopened.ConnectionString);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // Unknown is treated as the cautious answer, multi-host: the finding stays Info.
            return true;
        }
    }

    /// <summary>Whether a connection string names more than one host.</summary>
    internal static bool IsMultiHost(string? connectionString) =>
        !string.IsNullOrEmpty(connectionString)
        && new NpgsqlConnectionStringBuilder(connectionString).Host is { } host
        && host.Contains(',', StringComparison.Ordinal);

    /// <summary>
    /// Whether an index is a candidate at all: valid, enforcing nothing, removable, big enough, and on a table whose index
    /// design is its owner's - a library's table is exempt from the index-design rules (issue #8, G1). Never one built on a
    /// partition and attached to a partitioned index of it: it cannot be dropped alone (#178). A table's own index that is not
    /// valid is T03's, and the copies attached to it are partition indexes of this kind, so none is counted twice.
    /// </summary>
    private static bool IsCandidate(IndexFacts index) =>
        index.Row is { IsValid: true, IsUnique: false, IsPrimaryKey: false, IsExclusion: false, AttachedElsewhere: false }
        && index.Row.Bytes >= MinIndexBytes
        && index.Removable
        && !index.Table.ExemptFromIndexDesign;

    /// <summary>
    /// How an index counts as unused, or <see langword="null" /> when it does not: never scanned since the counters began, or
    /// - on PostgreSQL 16 and later - last scanned more than <see cref="NotScannedFor" /> before <paramref name="now" />.
    /// </summary>
    internal static DateTimeOffset? LastScanIfUnused(HealthIndexRow row, DateTimeOffset now, out bool unused)
    {
        ArgumentNullException.ThrowIfNull(row);

        if (row.Scans == 0)
        {
            unused = true;
            return null;
        }

        if (PostgresFeatures.Has(PostgresFeature.LastScanColumns, row.ServerVersion) && row.LastScan is { } last && now - last >= NotScannedFor)
        {
            unused = true;
            return last;
        }

        unused = false;
        return null;
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(UnusedIndexFacts facts, HealthEvaluation evaluation)
    {
        UnusedIndexSelection selection = Select(facts, evaluation);

        if (selection.Usage is not { } usage)
        {
            return HealthVerdict.Quiet(HealthTables.WithLockedNote(selection.Withheld, facts.LockedTables));
        }

        // The indexes another index leads, which T04 would call redundant to a reported one but keeps instead (#192).
        IReadOnlySet<HealthIndexRow> unused = RedundantIndexCheck.RowsOf(selection.Reported);
        ILookup<HealthIndexRow, string> saved = RedundantIndexCheck.KeptForUnused(
                [.. facts.Indexes.Concat(facts.PartitionIndexes).Where(x => !facts.LockedTables.Contains(x.Table.Key))],
                unused)
            .ToLookup<RedundantIndex, HealthIndexRow, string>(static x => x.CoveredBy, static x => x.Index.Name, ReferenceEqualityComparer.Instance);

        List<HealthFinding> findings = [];

        foreach (UnusedIndexCandidate item in selection.Reported)
        {
            findings.Add(Finding(item.Index, item.Table, item.Writes, item.LastScan, item.WatchedSince, usage, facts, evaluation.TableRemedies, [.. saved[item.Index.Row].Order(StringComparer.Ordinal)]));
        }

        string? note = HealthTables.WithLockedNote(JoinNotes(KeptNote(selection.KeptForKeys), WatchingNote(selection.Watching)), facts.LockedTables);

        return findings.Count == 0 ? HealthVerdict.Quiet(note) : new HealthVerdict(findings, note);
    }

    /// <summary>
    /// Which indexes T05 reports, before any finding is worded: nothing while the window is unmeasured, too short or looks reset
    /// (<see cref="UnusedIndexSelection.Withheld" />); otherwise every unused candidate on a table that takes enough writes, but
    /// the ones a foreign key needs - each table's removals judged together. Pure, and shared with T04, which judges with it.
    /// </summary>
    /// <param name="facts">What the gatherer read.</param>
    /// <param name="evaluation">The evaluation, whose statistics window the usage guard judges.</param>
    internal static UnusedIndexSelection Select(UnusedIndexFacts facts, HealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(evaluation);

        // Nothing to say how long the counters have counted: never a verdict over a window nobody measured.
        if (UsageGuard.For(facts.Usage, evaluation) is not { } usage)
        {
            return new UnusedIndexSelection(null, UsageGuard.NotRead, [], 0, 0);
        }

        if (usage.Withheld(UsageGuard.MinimumWindow) is { } withheld)
        {
            return new UnusedIndexSelection(null, withheld, [], 0, 0);
        }

        // Ordinal, as the set keys its tables: "Orders" and orders are two tables, and ignoring case threw on the second.
        Dictionary<string, TableFacts> tables = facts.Tables.ToDictionary(static x => x.Key, StringComparer.Ordinal);
        // The table's own indexes and the ones built on its partitions: what a foreign key's lookup can use, partition by partition (#178).
        IndexFacts[] everyIndex = [.. facts.Indexes, .. facts.PartitionIndexes];
        ILookup<string, IndexFacts> byTable = everyIndex.ToLookup(static x => x.Table.Key, StringComparer.Ordinal);
        ILookup<string, HealthForeignKeyRow> keysByTable = facts.Keys.ToLookup(static x => x.TableKey, StringComparer.Ordinal);
        List<UnusedIndexCandidate> reportable = [];
        int watching = 0;

        foreach (IndexFacts index in everyIndex)
        {
            if (!IsCandidate(index) || facts.LockedTables.Contains(index.Table.Key) || !tables.TryGetValue(index.Table.Key, out TableFacts? table))
            {
                continue;
            }

            DateTimeOffset? lastScan = LastScanIfUnused(index.Row, facts.ReadAt, out bool unused);
            if (!unused)
            {
                continue;
            }

            // An index built on one partition costs that partition's writes, never the table's.
            long writes = index.Row.Partition is not null
                ? index.Row.PartitionWrites ?? 0
                : (table.Row.Inserts ?? 0) + (table.Row.Updates ?? 0) + (table.Row.Deletes ?? 0);
            if (writes < MinWrites)
            {
                continue;
            }

            // An index nothing has scanned that the advisor saw appear is judged from the sweep that first saw it (#181): nothing records
            // when an index was created, and its counters may be older than it. One last scanned long ago proves it was there. It stays in
            // its table's working set below, so the foreign-key pass still counts it as a cover. Only the selection facts and the history
            // are read here: T04 calls this too.
            DateTimeOffset? watchedSince = null;

            // A sighting older than the counters' window is not taken: the counters were reset since, so they say nothing about the index before
            // that, and the whole window's words are the true ones.
            if (lastScan is null
                && evaluation.History.FirstSeen(WatchSeries + index.Row.Oid.ToString(CultureInfo.InvariantCulture)) is { } first
                && first >= usage.Since)
            {
                if (facts.ReadAt - first < UsageGuard.MinimumWindow)
                {
                    watching++;
                    continue;
                }

                watchedSince = first;
            }

            reportable.Add(new UnusedIndexCandidate(index, table, writes, lastScan, watchedSince));
        }

        // Judged together, per table: each removal is judged with the ones already reported gone, so two unscanned indexes that
        // each cover a key are not both advised away (the key would then be uncovered, and T15 would ask for the index back).
        HashSet<HealthIndexRow> kept = new(ReferenceEqualityComparer.Instance);

        foreach (IGrouping<string, UnusedIndexCandidate> group in reportable.GroupBy(static x => x.Index.Table.Key, StringComparer.Ordinal))
        {
            HealthForeignKeyRow[] keys = [.. keysByTable[group.Key]];

            if (keys.Length == 0)
            {
                continue;
            }

            List<IndexFacts> working = [.. byTable[group.Key]];

            foreach (UnusedIndexCandidate item in group
                .OrderBy(static x => x.Index.Row.KeyAttributes.Count)
                .ThenByDescending(static x => x.Index.Row.Bytes)
                .ThenBy(static x => x.Index.Row.Name, StringComparer.Ordinal))
            {
                if (ServesAForeignKey(item.Index, item.Table, byTable[group.Key], working, keys))
                {
                    kept.Add(item.Index.Row);
                }
                else
                {
                    working.Remove(item.Index);
                }
            }
        }

        return new UnusedIndexSelection(
            usage,
            null,
            [.. reportable.Where(x => !kept.Contains(x.Index.Row))],
            kept.Count,
            watching);
    }

    /// <summary>
    /// Whether dropping <paramref name="index" />, with the indexes of <paramref name="working" /> already gone, would leave one
    /// of its table's foreign keys less covered than it is with every index of the table
    /// (<c>Covered</c> to <c>Partly</c> or <c>None</c>, <c>Partly</c> to <c>None</c>): the index whose only job is the key's
    /// lookup, which no scan shows until a referenced row is deleted. At any table size - T15's 8 MiB line decides whether
    /// T15 speaks, not whether the index is needed - and for a key into a table the studio may not name, too.
    /// </summary>
    /// <remarks>
    /// <b>A partitioned table is judged partition by partition</b> (<see cref="ForeignKeyCoverage.JudgeAcrossPartitions" />, #178): one of
    /// the table's own indexes is removable only if no partition's cover gets weaker without it, counting the indexes built on the
    /// partitions; one built on a partition alone is judged against that partition's cover - the table's own indexes and that partition's
    /// others, with and without it.
    /// </remarks>
    private static bool ServesAForeignKey(IndexFacts index, TableFacts table, IEnumerable<IndexFacts> onTable, IReadOnlyList<IndexFacts> working, IEnumerable<HealthForeignKeyRow> keys)
    {
        bool onPartition = index.Row.Partition is not null;

        // For an index built on a partition, the partition's cover: the table's own indexes and that partition's.
        bool Relevant(IndexFacts other) =>
            !onPartition
            || other.Row.Partition is null
            || (string.Equals(other.Row.Partition, index.Row.Partition, StringComparison.Ordinal)
                && string.Equals(other.Row.PartitionSchema, index.Row.PartitionSchema, StringComparison.Ordinal));

        CoveringIndexCandidate[] all = [.. onTable.Where(Relevant).Select(static x => ForeignKeyCoverage.Candidate(x.Row))];
        CoveringIndexCandidate[] without = [.. working.Where(x => Relevant(x) && !ReferenceEquals(x.Row, index.Row)).Select(static x => ForeignKeyCoverage.Candidate(x.Row))];

        foreach (HealthForeignKeyRow key in keys)
        {
            short[] trailing = UnindexedForeignKeyCheck.Trailing(key, index.Table);
            ForeignKeyCover before;
            ForeignKeyCover after;

            if (onPartition)
            {
                before = ForeignKeyCoverage.Judge(key.Attributes, key.PartitionKey, all, trailing, key.CastAttributes);
                after = ForeignKeyCoverage.Judge(key.Attributes, key.PartitionKey, without, trailing, key.CastAttributes);
            }
            else
            {
                before = ForeignKeyCoverage.JudgeAcrossPartitions(key.Attributes, key.PartitionKey, all, table.Row.PartitionLeaves, trailing, key.CastAttributes).Cover;
                after = ForeignKeyCoverage.JudgeAcrossPartitions(key.Attributes, key.PartitionKey, without, table.Row.PartitionLeaves, trailing, key.CastAttributes).Cover;
            }

            if (after < before)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What the status row says of the indexes kept for a foreign key: a count, never a name.</summary>
    internal static string? KeptNote(int count) => count switch
    {
        0 => null,
        1 => "1 index nothing has scanned is not reported: a foreign key's lookup reads it when a referenced row is deleted or its key changes.",
        _ => TableText.Count(count) + " indexes nothing has scanned are not reported: a foreign key's lookup reads each when a referenced row is deleted or its key changes.",
    };

    /// <summary>What the status row says of the never-scanned indexes the advisor first saw less than 7 days ago: a count, never a name.</summary>
    internal static string? WatchingNote(int count) => count switch
    {
        0 => null,
        1 => "1 index nothing has scanned is not judged yet: the advisor first saw it less than 7 days ago, and nothing records when an index was created, so it is judged once it has been watched for 7 days.",
        _ => TableText.Count(count) + " indexes nothing has scanned are not judged yet: the advisor first saw each less than 7 days ago, and nothing records when an index was created, so each is judged once it has been watched for 7 days.",
    };

    private static string? JoinNotes(string? first, string? second) =>
        first is null ? second : second is null ? first : first + " " + second;

    /// <summary>
    /// What the caveat says of scans counted elsewhere, which no length of this primary's counters lifts, or
    /// <see langword="null" /> when nothing says they are.
    /// </summary>
    internal static string? ElsewhereCaveat(ScansElsewhere elsewhere, long? count)
    {
        string number = count is { } known ? TableText.Count(known) : string.Empty;
        bool one = count == 1;

        return elsewhere switch
        {
            ScansElsewhere.MultiHostSource => MultiHostCaveat,
            ScansElsewhere.StreamingStandbys when one =>
                "1 physical replication connection streams from this server (pg_stat_replication), and if it is a standby, it counts its own "
                + "index scans: a query a standby serves does not show here, however long these counters have counted. "
                + "Check pg_stat_user_indexes on that standby before removing the index. So this is Info, and stays Info.",
            ScansElsewhere.StreamingStandbys =>
                (count is null
                    ? "Physical replication connections may stream from this server (pg_stat_replication could not be read)"
                    : number + (one ? " physical replication connection streams" : " physical replication connections stream") + " from this server (pg_stat_replication)")
                + ", and a standby among them counts its own index scans: a query a standby serves does not show here, however long these counters have counted. "
                + "Check pg_stat_user_indexes on every standby before removing it. So this is Info, and stays Info.",
            ScansElsewhere.Undetermined =>
                "Whether another server counts this index's scans could not be read, so this is Info, and stays Info. "
                + "Check pg_stat_user_indexes on every standby or reader before removing it.",
            ScansElsewhere.AuroraReaders =>
                (count is null ? "This Aurora cluster may have reader instances (the cluster's replica status could not be read)" : "This Aurora cluster has " + number + (one ? " reader instance" : " reader instances"))
                + (one ? ", and it counts" : ", and each counts") + " its own index scans: a query a reader serves does not show here, however long these counters have counted. "
                + "Check pg_stat_user_indexes on " + (one ? "the reader" : "every reader") + " before removing it. So this is Info, and stays Info.",
            _ => null,
        };
    }

    /// <summary>What the caveat says of a multi-host data source, which no length of this primary's counters lifts.</summary>
    internal const string MultiHostCaveat =
        "The database is reached through a multi-host data source, so reads may be served by a standby, which counts its own "
        + "index scans: this primary's counters prove nothing about them, however long they have counted. Check "
        + "pg_stat_user_indexes on every standby before removing it. So this is Info, and stays Info.";

    /// <summary>
    /// What the finding says of the narrower indexes it saves: T04 would call each redundant to this one, and does not while this
    /// one is reported here (#192). <paramref name="saved" /> is in name order; empty says nothing.
    /// </summary>
    internal static string KeepInstead(IReadOnlyList<string> saved)
    {
        ArgumentNullException.ThrowIfNull(saved);

        if (saved.Count == 0)
        {
            return string.Empty;
        }

        if (saved.Count == 1)
        {
            return " Drop this index rather than " + saved[0] + ", whose keys lead this one's: T04 would call " + saved[0]
                + " redundant to this index, so it does not report it while this one is reported here - dropping both would leave "
                + "neither for the lookups they share.";
        }

        string list = string.Join(", ", saved.Take(saved.Count - 1)) + " and " + saved[^1];

        return " Drop this index rather than " + list + ", whose keys lead this one's: T04 would call each of them redundant to this "
            + "index, so it does not report them while this one is reported here - dropping all of them would leave none for the "
            + "lookups they share.";
    }

    private static HealthFinding Finding(
        IndexFacts index,
        TableFacts table,
        long writes,
        DateTimeOffset? lastScan,
        DateTimeOffset? watchedSince,
        UsageWindow usage,
        UnusedIndexFacts facts,
        IHealthTableRemedies? remedies,
        IReadOnlyList<string> saved)
    {
        long hot = table.Row.HotUpdates ?? 0;
        long maintained = (table.Row.Inserts ?? 0) + Math.Max(0, (table.Row.Updates ?? 0) - hot);
        bool lastScanColumn = PostgresFeatures.Has(PostgresFeature.LastScanColumns, index.Row.ServerVersion);

        string unused = lastScan is { } last
            ? "has not been scanned for " + TableText.Span(facts.ReadAt - last)
            : "has never been scanned";

        List<HealthEvidence> evidence =
        [
            new HealthEvidence("Index", index.Row.Name),
            new HealthEvidence("Table", index.Table.Describe()),
            .. TableText.PartitionEvidence(index),
            new HealthEvidence("Size", TableText.Bytes(index.Row.Bytes)),
            new HealthEvidence("Index scans", index.Row.Scans is { } scans ? TableText.Count(scans) : "0"),
        ];

        if (lastScanColumn)
        {
            evidence.Add(new HealthEvidence("Last scan", lastScan is { } at ? TableText.When(at) : "never, since the counters began"));
        }

        evidence.Add(index.Row.Partition is not null
            ? new HealthEvidence("Writes to the partition", TableText.Count(writes) + " (inserts, updates and deletes)")
            : new HealthEvidence("Writes to the table", TableText.Count(writes)
                + " (" + TableText.Count(table.Row.Inserts ?? 0) + " inserts, " + TableText.Count(table.Row.Updates ?? 0)
                + " updates, " + TableText.Count(table.Row.Deletes ?? 0) + " deletes)"));
        evidence.Add(new HealthEvidence("Counters since", usage.SinceText));

        if (watchedSince is { } watched)
        {
            evidence.Add(new HealthEvidence("Watched since", TableText.When(watched) + " (the first sweep that saw it)"));
        }

        return new HealthFinding
        {
            Code = "T05",
            Severity = facts.Elsewhere != ScansElsewhere.None ? HealthSeverity.Info : HealthSeverity.Warning,
            Subject = index.Key,
            DocumentTypes = index.Table.DocumentTypes,
            GatedSchemas = TableText.GatedSchemas(index, facts.OwnSchemas),
            Title = "Index " + index.Row.Name + " on " + TableText.Place(index) + " " + unused + ", while the "
                + (index.Row.Partition is not null ? "partition" : "table") + " took " + TableText.Count(writes) + " writes",
            WhyItMatters =
                "Every insert, and every update that is not a HOT update, writes an entry into every index on the "
                + (index.Row.Partition is not null ? "partition - at most " : "table - about ")
                + TableText.Count(index.Row.Partition is not null ? writes : maintained) + " entries into this one since the counters began - and the index holds "
                + TableText.Bytes(index.Row.Bytes) + " of disk and buffer cache. "
                + (lastScan is { } since
                    ? "No query has used it since " + TableText.When(since) + "."
                    : watchedSince is { } seen
                        ? "No query has used it since " + TableText.When(seen) + ", when the advisor first saw it - nothing records when an index was created."
                        : "No query has used it in " + UsageWindow.Age(usage.Length) + " of statistics.")
                + KeepInstead(saved)
                + (index.Origin == IndexOrigin.Undeclared
                    ? " Nothing declares it, so the next apply drops it anyway (AutoCreate.CreateOrUpdate is not additive)."
                    : string.Empty),
            Evidence = evidence,
            Caveat =
                "Judged over " + UsageWindow.Age(usage.Length) + " of statistics, " + usage.SinceText + ": a usage verdict is never "
                + "given over less than 7 days or over counters that look reset."
                + " Nothing records when an index was created: one the advisor saw appear is judged from the sweep that first saw it, "
                + "but one created before this process first swept the database - an index a deploy added as the application restarted - "
                + "is judged on the counters' whole window."
                + (ElsewhereCaveat(facts.Elsewhere, facts.ElsewhereCount) is { } elsewhere ? " " + elsewhere : string.Empty)
                + " An index used by a monthly job, a failover's replica or a query that has not run yet looks unused too: "
                + "check before removing it.",
            Remedy = remedies?.RemoveUnusedIndex(index.Table, index.Row, index.Origin),
        };
    }
}
