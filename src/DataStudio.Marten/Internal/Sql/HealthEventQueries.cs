using System.Globalization;
using System.Text;

using Npgsql;

using NpgsqlTypes;
using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Marten.Internal.Sql;

/// <summary>One of the event store's tables, as the catalog describes it.</summary>
/// <param name="Name">The table's name - one of Marten's own constants.</param>
/// <param name="Kind">
/// <c>pg_class.relkind</c>: <c>r</c> for a table, <c>p</c> for a partitioned one - and <c>S</c> for the event sequence,
/// which <see cref="HealthEventQueries.EventStoreShape" /> lists beside them.
/// </param>
/// <param name="Columns">Its columns, in order.</param>
/// <param name="Partitions">How many partitions hang directly off it; 0 for a plain table.</param>
internal sealed record EventStoreRelation(string Name, string Kind, IReadOnlyList<string> Columns, int Partitions)
{
    /// <summary>Whether the table is partitioned.</summary>
    public bool IsPartitioned => string.Equals(Kind, "p", StringComparison.Ordinal);

    /// <summary>Whether the table has <paramref name="column" />.</summary>
    public bool Has(string column) => Columns.Contains(column, StringComparer.Ordinal);
}

/// <summary>One object <see cref="HealthEventQueries.EventStoreShape" /> listed, and the schema it is in.</summary>
/// <param name="Schema">The schema: the event store's, or the dead-letter table's when that is elsewhere.</param>
/// <param name="Relation">The object. Its <see cref="EventStoreRelation.Kind" /> is <c>S</c> for the event sequence.</param>
internal sealed record EventStoreShapeRow(string Schema, EventStoreRelation Relation);

/// <summary>
/// One relation of the event store's tables and what <c>pg_stats</c> holds for one of its columns.
/// </summary>
/// <param name="Root">Which table this row is about - <c>mt_events</c> or <c>mt_streams</c>.</param>
/// <param name="IsRoot">Whether this is the table itself, rather than one of its partitions.</param>
/// <param name="Relation">The relation's oid - what tells two partitions apart without naming either.</param>
/// <param name="RelationKind"><c>pg_class.relkind</c> of this relation.</param>
/// <param name="EstimatedRows"><c>pg_class.reltuples</c>: <c>-1</c> (PostgreSQL 14+) before the first analyse.</param>
/// <param name="Leaves">How many plain tables the root's tree holds - 1 for an unpartitioned table.</param>
/// <param name="LeafRows">The leaves' <c>reltuples</c>, summed over every leaf rather than only the ones read.</param>
/// <param name="AnalyzedAt">When this relation was last analysed, by hand or by autovacuum.</param>
/// <param name="Readable">Whether the reading role may select from it - <c>pg_stats</c> hides what it may not.</param>
/// <param name="Column">The column, or <see langword="null" /> when <c>pg_stats</c> has nothing for this relation.</param>
/// <param name="Inherited">Whether the statistics cover the relation's partitions too (only a root analysed by hand has these).</param>
/// <param name="NullFraction"><c>null_frac</c>.</param>
/// <param name="DistinctValues"><c>n_distinct</c>: a count, or a negative fraction of the rows.</param>
/// <param name="CommonValues"><c>most_common_vals</c>, as text.</param>
/// <param name="CommonFrequencies"><c>most_common_freqs</c>, one per value.</param>
/// <param name="Histogram"><c>histogram_bounds</c>, as text: equal-population buckets over the rest.</param>
internal sealed record EventStatisticsRow(
    string Root,
    bool IsRoot,
    long Relation,
    string RelationKind,
    double EstimatedRows,
    int Leaves,
    double LeafRows,
    DateTimeOffset? AnalyzedAt,
    bool Readable,
    string? Column,
    bool Inherited,
    double NullFraction,
    double DistinctValues,
    IReadOnlyList<string> CommonValues,
    IReadOnlyList<double> CommonFrequencies,
    IReadOnlyList<string> Histogram);

/// <summary>
/// One row of the recent-traffic profile: the window's totals, one event type, one stream or one tenant.
/// </summary>
/// <param name="Kind"><see cref="HealthEventQueries.TotalRow" />, <c>type</c>, <c>stream</c> or <c>tenant</c>.</param>
/// <param name="Name">The event type, or the stream id as text; <see langword="null" /> for the totals and a tenant.</param>
/// <param name="TenantId">The stream's or the tenant row's tenant; <see langword="null" /> for the totals and a type.</param>
/// <param name="Events">How many events of the window the row counts.</param>
/// <param name="Bytes">Their payloads' stored size, summed.</param>
/// <param name="MedianBytes">The median payload size - totals only.</param>
/// <param name="P95Bytes">The 95th-percentile payload size - totals and types.</param>
/// <param name="MaxBytes">The largest payload.</param>
/// <param name="FirstSequence">The lowest sequence number counted.</param>
/// <param name="LastSequence">The highest sequence number counted.</param>
/// <param name="FirstAt">The earliest append counted - totals and streams.</param>
/// <param name="LastAt">The latest append counted - totals and streams.</param>
/// <param name="Tombstones">How many of them are Marten's tombstones - totals and tenants.</param>
/// <param name="Archived">How many of them belong to archived streams.</param>
/// <param name="Tenants">How many tenants appended in the window - totals only.</param>
/// <param name="Transactions">
/// How many transactions wrote the row's events - streams only: the distinct <c>xmin</c> of its rows in the window.
/// One <c>SaveChanges</c> is one transaction however many events it appends.
/// </param>
internal sealed record TrafficProfileRow(
    string Kind,
    string? Name,
    string? TenantId,
    long Events,
    long Bytes,
    long? MedianBytes,
    long? P95Bytes,
    long? MaxBytes,
    long? FirstSequence,
    long? LastSequence,
    DateTimeOffset? FirstAt,
    DateTimeOffset? LastAt,
    long? Tombstones,
    long? Archived,
    long? Tenants,
    long? Transactions = null);

/// <summary>What the traffic profile's statement has to know about <c>mt_events</c> before it is built.</summary>
/// <param name="EventSchema">The event store's schema.</param>
/// <param name="TombstoneType">The <c>type</c> Marten stamps on a tombstone in this store (a parameter).</param>
/// <param name="HasBinaryData">Whether <c>mt_events</c> has <c>bdata</c>, whose size then counts too.</param>
/// <param name="HasIsArchived">Whether <c>mt_events</c> has <c>is_archived</c>.</param>
/// <param name="ByTenant">Whether to add the per-tenant rows - a conjoined event store only.</param>
internal sealed record TrafficProfileShape(
    string EventSchema,
    string TombstoneType,
    bool HasBinaryData,
    bool HasIsArchived,
    bool ByTenant);

/// <summary>One gap the high-water detector skipped, with the server's clock when it was read.</summary>
/// <param name="ServerNow">The server's <c>transaction_timestamp()</c>, which every age is measured against.</param>
/// <param name="Ending">The mark the detector moved to, or <see langword="null" /> on the row that only carries the clock.</param>
/// <param name="Starting">The mark it moved from.</param>
/// <param name="At">When, in server time.</param>
/// <param name="TenantId">
/// <c>tenant_id</c>: the empty string for the store-global mark, a tenant's id for its own mark under per-tenant
/// partitioned events; <see langword="null" /> when the table has no such column (a schema before Marten 10's).
/// </param>
/// <param name="Reason">
/// <c>reason</c> (<c>Proven</c>, <c>LiveTransaction</c>, <c>WallClock</c>, <c>Manual</c>); <see langword="null" /> for a skip
/// recorded without one, and when the table has no such column.
/// </param>
/// <param name="ClosedAt">
/// <c>closed_at</c>: when the daemon stopped checking the skipped numbers for late events, or <see langword="null" /> while it
/// still does - and when the table has no such column, which <see cref="HighWaterSkipsShape.HasClosedAt" /> tells apart.
/// </param>
/// <param name="Gaps">
/// <c>gaps</c>: the sequence numbers inside the skipped range (<c>starting_sequence</c>, <c>ending_sequence</c>] that had no committed event, as inclusive bounds in pairs (first1, last1, first2, last2, ...)
/// (<c>HighWaterDetector.GapsSql</c>, verified at <c>V10.0.0-rc.5</c>); <see langword="null" /> for a skip recorded without them and when the table has no such column.
/// </param>
internal sealed record HighWaterSkipRow(
    DateTimeOffset ServerNow,
    long? Ending,
    long? Starting,
    DateTimeOffset? At,
    string? TenantId = null,
    string? Reason = null,
    DateTimeOffset? ClosedAt = null,
    long[]? Gaps = null);

/// <summary>Which of the optional columns of <c>mt_high_water_skips</c> the database has.</summary>
/// <param name="HasTenantId"><c>tenant_id</c>.</param>
/// <param name="HasReason"><c>reason</c>.</param>
/// <param name="HasClosedAt"><c>closed_at</c>.</param>
/// <param name="HasGaps"><c>gaps</c>.</param>
internal sealed record HighWaterSkipsShape(bool HasTenantId, bool HasReason, bool HasClosedAt, bool HasGaps = false)
{
    /// <summary>The shape of a table with every column Marten 10 gives it.</summary>
    public static HighWaterSkipsShape Full { get; } = new(true, true, true, true);

    /// <summary>Reads the shape off the catalog's listing of the table.</summary>
    public static HighWaterSkipsShape Of(EventStoreRelation table)
    {
        ArgumentNullException.ThrowIfNull(table);

        return new HighWaterSkipsShape(table.Has("tenant_id"), table.Has("reason"), table.Has("closed_at"), table.Has("gaps"));
    }
}

/// <summary>Which of the optional columns of <c>mt_high_water_late_events</c> the database has.</summary>
/// <param name="HasSkipReason"><c>skip_reason</c>.</param>
/// <param name="HasRepairedProjections"><c>repaired_projections</c>.</param>
internal sealed record LateEventsShape(bool HasSkipReason, bool HasRepairedProjections)
{
    /// <summary>The shape of a table with every column Marten 10 gives it.</summary>
    public static LateEventsShape Full { get; } = new(true, true);

    /// <summary>Reads the shape off the catalog's listing of the table.</summary>
    public static LateEventsShape Of(EventStoreRelation table)
    {
        ArgumentNullException.ThrowIfNull(table);

        return new LateEventsShape(table.Has("skip_reason"), table.Has("repaired_projections"));
    }

    /// <summary>
    /// Whether the table has the columns every read of it needs - <c>seq_id</c> and <c>tenant_id</c> (its primary key, which the
    /// bounded read walks) and <c>detected_at</c> - so a table without them is read as not there.
    /// </summary>
    public static bool CanBeRead(EventStoreRelation table)
    {
        ArgumentNullException.ThrowIfNull(table);

        return table.Has("seq_id") && table.Has("tenant_id") && table.Has("detected_at");
    }
}

/// <summary>What <c>mt_high_water_late_events</c> holds, summed over the late events with the highest sequence numbers.</summary>
/// <param name="Total">
/// How many late events were counted, at most <see cref="HealthEventQueries.MaxLateEventRows" /> + 1; one more than the cap
/// means "the cap or more", and then every other count here is a count over the capped rows alone.
/// </param>
/// <param name="Recent">Of them, how many were detected within the window the statement was given.</param>
/// <param name="Latest">The latest <c>detected_at</c>, or <see langword="null" /> when there are none.</param>
/// <param name="Proven">Of them, how many were skipped with the reason <c>Proven</c>: a bug in high-water detection.</param>
/// <param name="Repaired">
/// Of them, how many have a non-empty <c>repaired_projections</c>: Marten lists there the async single-stream projections that
/// have settled the event - each rebuilt its stream, or does not handle the event.
/// </param>
internal sealed record LateEventsRow(long Total, long Recent, DateTimeOffset? Latest, long Proven, long Repaired);

/// <summary>One progression row as D08 reads it, with the server's clock.</summary>
/// <param name="ServerNow">The server's <c>transaction_timestamp()</c>.</param>
/// <param name="Name">The row's name, or <see langword="null" /> on the row that only carries the clock.</param>
/// <param name="Sequence"><c>last_seq_id</c>.</param>
/// <param name="LastUpdated"><c>last_updated</c>.</param>
/// <param name="Mode"><c>mode</c>, or <see langword="null" /> when the table has no such column.</param>
internal sealed record ProgressionModeRow(DateTimeOffset ServerNow, string? Name, long? Sequence, DateTimeOffset? LastUpdated, string? Mode);

/// <summary>What the statistics collector says about <c>mt_dcb_tag_version</c>.</summary>
/// <param name="EstimatedRows"><c>pg_class.reltuples</c>.</param>
/// <param name="LiveRows">The collector's live-row count.</param>
/// <param name="Updates">Updates since the statistics were last reset.</param>
/// <param name="HotUpdates">Of them, heap-only (HOT) updates.</param>
/// <param name="StorageOptions"><c>pg_class.reloptions</c> - where a <c>fillfactor</c> shows.</param>
/// <param name="StatsReset">When this database's statistics were last reset, or <see langword="null" /> for never.</param>
internal sealed record DcbTagVersionRow(
    double EstimatedRows,
    long LiveRows,
    long Updates,
    long HotUpdates,
    IReadOnlyList<string> StorageOptions,
    DateTimeOffset? StatsReset);

/// <summary>What <see cref="HealthEventQueries.EmptyCompactedSnapshots" /> has to know about the event store before it is built.</summary>
/// <param name="EventSchema">The event store's schema.</param>
/// <param name="Conjoined">
/// Whether the event store is conjoined-tenanted: the probe then keys on the stream's tenant as well, and names it.
/// </param>
internal sealed record EmptySnapshotShape(string EventSchema, bool Conjoined);

/// <summary>One row of the empty-snapshot probe: its summary, or one damaged stream.</summary>
/// <param name="Kind"><see cref="HealthEventQueries.SummaryRow" /> or <see cref="HealthEventQueries.StreamRow" />.</param>
/// <param name="Stream">The stream's id or key as text; <see langword="null" /> on the summary.</param>
/// <param name="TenantId">The stream's tenant on a conjoined store; <see langword="null" /> elsewhere and on the summary.</param>
/// <param name="First">The summary's candidates (at most one more than the cap); a stream's watermark version.</param>
/// <param name="Second">The summary's damaged streams in all; how many damaged streams the stream's tenant holds.</param>
internal sealed record EmptySnapshotRow(string Kind, string? Stream, string? TenantId, long First, long Second);

/// <summary>
/// The statements the event health checks (E02-E09) and the daemon's D07 and D08 read with.
/// </summary>
/// <remarks>
/// <para>
/// <b>Where every name comes from.</b> The event store's schema is <c>StoreOptions.Events.DatabaseSchemaName</c>,
/// quoted through <see cref="SqlIdentifier" />; every table name is one of Marten's own constants; every value -
/// a table name the catalog is asked about, a tombstone's type, a shard identity, a window size - is a
/// parameter. Every statement is built fresh on every call, because an <see cref="NpgsqlParameter" /> belongs to
/// one command.
/// </para>
/// <para>
/// <b>What each one reads, and so what it locks.</b> They run inside the health runner's read-only transaction
/// with <c>search_path</c> pinned to <c>pg_catalog</c>, so everything Marten owns is schema-qualified here.
/// <see cref="EventStoreShape" />, <see cref="EventStatistics" /> and <see cref="DcbTagVersion" /> read the
/// catalog, <c>pg_stats</c> and the statistics collector's own functions, and touch no event table - which is what
/// keeps E05-E08 at tier 1. <see cref="HighWaterSkips" /> reads the newest rows of <c>mt_high_water_skips</c> by
/// its primary key (by time, a full read, under per-tenant partitioning), <see cref="LateEvents" /> sums the thousand rows of
/// <c>mt_high_water_late_events</c> with the highest primary key and <see cref="ProgressionModes" /> reads a few dozen rows of <c>mt_event_progression</c>, each taking
/// the <c>AccessShareLock</c> a plain read takes on what it reads. <see cref="TrafficProfile" /> is the one tier-2
/// statement: one backward scan of <c>mt_events</c>' primary key, cut by a <c>limit</c>. None calls a function that locks what it lists
/// (D27: no <c>pg_partition_*</c>, no size function) - a partition tree is walked through <c>pg_inherits</c>.
/// </para>
/// </remarks>
internal static class HealthEventQueries
{
    /// <summary>The events table.</summary>
    public const string EventsTable = EventTableInfo.EventsTable;

    /// <summary>The streams table.</summary>
    public const string StreamsTable = EventTableInfo.StreamsTable;

    /// <summary>The progression table.</summary>
    public const string ProgressionTable = ProjectionProgressQueries.ProgressionTable;

    /// <summary>The event sequence, which <see cref="EventStoreShape" /> asks the catalog about beside the tables.</summary>
    public const string EventsSequence = ProjectionProgressQueries.EventsSequence;

    /// <summary>
    /// Every gap the high-water detector skipped (<c>EventProgressionSkippingTable.Name</c>, verified at
    /// <c>V10.0.0-rc.5</c>): <c>ending_sequence</c> and <c>tenant_id</c> (primary key; <c>''</c> is the store-global mark),
    /// <c>starting_sequence</c>, a <c>timestamp</c> defaulting to <c>transaction_timestamp()</c>, <c>reason</c>, <c>gaps</c> and
    /// <c>closed_at</c>; the last four and <c>tenant_id</c> arrive with Marten 10's migration. Created only under
    /// <c>Events.EnableAdvancedAsyncTracking</c>.
    /// </summary>
    public const string HighWaterSkipsTable = "mt_high_water_skips";

    /// <summary>
    /// The late events Marten 10 records (<c>LateEventsTable.Name</c>, verified at <c>V10.0.0-rc.5</c>): one row per event that
    /// committed inside a sequence range the high-water mark had already skipped, with the reason for that skip, when it was
    /// detected and the async single-stream projections Marten rebuilt the stream for.
    /// </summary>
    public const string LateEventsTable = "mt_high_water_late_events";

    /// <summary>The <c>reason</c> a late event's skip carries when the detector proved nothing alive could fill the range.</summary>
    public const string ProvenReason = "Proven";

    /// <summary>
    /// The DCB side table (<c>DcbTagVersionTable</c>, #4591): one row per tag value, its <c>version</c> bumped on
    /// every boundary save. Created only when at least one tag type is registered.
    /// </summary>
    public const string DcbTagVersionTable = "mt_dcb_tag_version";

    /// <summary>
    /// Marten 10's parked identities (marten#6003, <c>ParkedIdentitiesTable</c>): created with the event store, always, so a database migrated before Marten 10 has none until Marten migrates it.
    /// </summary>
    public const string ParkedIdentitiesTable = ParkedIdentityQueries.Table;

    /// <summary>The store-global high-water mark's progression row.</summary>
    public const string HighWaterMarkRow = "HighWaterMark";

    /// <summary>The traffic profile's <see cref="TrafficProfileRow.Kind" /> for the window's totals.</summary>
    public const string TotalRow = "total";

    /// <summary>The traffic profile's <see cref="TrafficProfileRow.Kind" /> for one event type.</summary>
    public const string TypeRow = "type";

    /// <summary>The traffic profile's <see cref="TrafficProfileRow.Kind" /> for one stream.</summary>
    public const string StreamRow = "stream";

    /// <summary>The traffic profile's <see cref="TrafficProfileRow.Kind" /> for one tenant.</summary>
    public const string TenantRow = "tenant";

    /// <summary>
    /// How many events the recent-traffic profile reads: the newest this many, as one backward scan of the primary
    /// key cut by a <c>limit</c>. Bounded in rows by this and in time by <c>statement_timeout</c>.
    /// </summary>
    public const long TrafficWindow = 100_000;

    /// <summary>The empty-snapshot probe's <see cref="EmptySnapshotRow.Kind" /> for its totals.</summary>
    public const string SummaryRow = "summary";

    /// <summary>
    /// How many compacted streams (<c>mt_streams.compacted_version &gt; 0</c>) <see cref="EmptyCompactedSnapshots" /> probes. The
    /// read takes one more to know whether there were more, so the cap is a value the finding can state.
    /// </summary>
    public const int MaxCompactedProbes = 10_000;

    /// <summary>How many damaged streams <see cref="EmptyCompactedSnapshots" /> names per tenant (per database when it has none).</summary>
    public const int MaxEmptySnapshotStreams = 5;

    /// <summary>How many tenants <see cref="EmptyCompactedSnapshots" /> names streams for, on a conjoined event store.</summary>
    public const int MaxEmptySnapshotTenants = 10;

    /// <summary>
    /// The <c>mt_dotnet_type</c> pattern of a <c>Compacted&lt;T&gt;</c> event: <c>JasperFx.Events.Compacted`1[[...]]</c>, whatever
    /// <c>T</c> is.
    /// </summary>
    public const string CompactedEventTypePattern = "JasperFx.Events.Compacted%";

    /// <summary>How many event types the profile returns, busiest first.</summary>
    public const int MaxTypeRows = 50;

    /// <summary>How many streams the profile returns, busiest first.</summary>
    public const int MaxStreamRows = 10;

    /// <summary>How many tenants the profile returns, busiest first.</summary>
    public const int MaxTenantRows = 20;

    /// <summary>
    /// How many partitions of one table <see cref="EventStatistics" /> reads the statistics of, largest first, so
    /// a store with a partition per tenant stays one bounded answer. The totals still cover every partition.
    /// </summary>
    public const int MaxStatisticsRelations = 200;

    /// <summary>How many skips <see cref="HighWaterSkips" /> returns, newest first.</summary>
    public const int MaxSkipRows = 100;

    /// <summary>How many late events <see cref="LateEvents" /> counts; it reads one more, so 1,001 says "1,000 or more".</summary>
    public const int MaxLateEventRows = 1_000;

    /// <summary>How many progression rows <see cref="ProgressionModes" /> returns.</summary>
    public const int MaxProgressionRows = 1_000;

    /// <summary>The <c>mt_events</c> columns <see cref="EventStatistics" /> reads <c>pg_stats</c> for.</summary>
    internal static readonly string[] EventStatisticsColumns = ["type", "mt_dotnet_type", "is_archived"];

    /// <summary>The <c>mt_streams</c> columns <see cref="EventStatistics" /> reads <c>pg_stats</c> for.</summary>
    internal static readonly string[] StreamStatisticsColumns = ["version", "is_archived"];

    /// <summary>The tables <see cref="EventStoreShape" /> asks the catalog about.</summary>
    internal static readonly string[] ShapeTables =
        [EventsTable, StreamsTable, ProgressionTable, HighWaterSkipsTable, LateEventsTable, DcbTagVersionTable, ParkedIdentitiesTable];

    /// <summary>The tables <see cref="EventStatistics" /> reads <c>pg_stats</c> for.</summary>
    internal static readonly string[] StatisticsTables = [EventsTable, StreamsTable];

    /// <summary>
    /// Which of the event store's objects exist - its tables with their kind, their columns and how many partitions
    /// each has, its sequence, and the dead-letter table - as one catalog read, so every daemon and event check can
    /// answer "not here" as a value before it builds a statement against a table or a column that is not there.
    /// </summary>
    /// <param name="eventSchema">The event store's schema.</param>
    /// <param name="deadLetterSchema">
    /// The dead-letter table's schema, as <c>DeadLetterQueries.TableFor</c> finds it - or <see langword="null" />, with
    /// <paramref name="deadLetterTable" />, when the caller may not name the table (the host hides
    /// <c>DeadLetterEvent</c>): then it is not asked about at all.
    /// </param>
    /// <param name="deadLetterTable">The dead-letter table's name, likewise.</param>
    /// <remarks>
    /// <para>
    /// <b>One statement for two areas (CL1 item 6).</b> The daemon checks (D01-D03, D05, D06) and the event checks (E05-E08,
    /// D07, D08) each used to ask the catalog about the event store in a statement of their own, in the same regular
    /// sweep - one by <c>exists</c> per object, one by listing the tables. This is the union of what both read, shared
    /// through the sweep's memo as one fact (<c>EventHealth.ShapeAsync</c>).
    /// </para>
    /// <para>
    /// <b>The dead-letter table is where the store says it is</b> - a host's <c>Schema.For&lt;DeadLetterEvent&gt;()</c>
    /// may give it an alias of its own - so it is asked about by the schema and name <c>DeadLetterQueries.TableFor</c>
    /// returns, which is why every row carries its schema.
    /// </para>
    /// <para>
    /// Columns: <c>nspname</c>, <c>relname</c>, <c>relkind</c> (<c>r</c>, <c>p</c>, or <c>S</c> for the sequence),
    /// <c>columns</c> (<c>text[]</c>, empty for the sequence) and <c>partitions</c>.
    /// </para>
    /// </remarks>
    public static HealthQuery EventStoreShape(string eventSchema, string? deadLetterSchema = null, string? deadLetterTable = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventSchema);

        bool deadLetters = deadLetterSchema is not null || deadLetterTable is not null;
        if (deadLetters)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(deadLetterSchema);
            ArgumentException.ThrowIfNullOrWhiteSpace(deadLetterTable);
        }

        var sql = new StringBuilder(
            """
            select n.nspname::text as nspname,
                   c.relname::text as relname,
                   c.relkind::text as relkind,
                   case when c.relkind in ('r', 'p') then coalesce(
                     (select pg_catalog.array_agg(a.attname::text order by a.attnum)
                        from pg_catalog.pg_attribute a
                       where a.attrelid = c.oid and a.attnum > 0 and not a.attisdropped),
                     '{}'::text[]) else '{}'::text[] end as columns,
                   (select pg_catalog.count(*) from pg_catalog.pg_inherits i where i.inhparent = c.oid)::integer as partitions
              from pg_catalog.pg_class c
              join pg_catalog.pg_namespace n on n.oid = c.relnamespace
             where (n.nspname = @schema and c.relname = any(@tables) and c.relkind in ('r', 'p'))
                or (n.nspname = @schema and c.relname = @sequence and c.relkind = 'S')

            """);

        List<NpgsqlParameter> parameters =
        [
            Text("schema", eventSchema),
            TextArray("tables", ShapeTables),
            Text("sequence", EventsSequence),
        ];

        if (deadLetters)
        {
            sql.Append("    or (n.nspname = @dead_letter_schema and c.relname = @dead_letter_table and c.relkind in ('r', 'p'))\n");
            parameters.Add(Text("dead_letter_schema", deadLetterSchema!));
            parameters.Add(Text("dead_letter_table", deadLetterTable!));
        }

        sql.Append(" order by n.nspname, c.relname");

        return new HealthQuery(sql.ToString(), parameters);
    }

    /// <summary>Reads one row of <see cref="EventStoreShape" />: the relation, and the schema it is in.</summary>
    public static EventStoreShapeRow ReadShapeRow(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return new EventStoreShapeRow(
            reader.GetString(0),
            new EventStoreRelation(
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? [] : reader.GetFieldValue<string[]>(3),
                reader.GetInt32(4)));
    }

    /// <summary>
    /// What <c>pg_stats</c> holds for <c>mt_events</c> (<see cref="EventStatisticsColumns" />) and
    /// <c>mt_streams</c> (<see cref="StreamStatisticsColumns" />), per relation: the table itself and, for a
    /// partitioned one, its largest <see cref="MaxStatisticsRelations" /> partitions - autovacuum analyses the
    /// partitions and never the partitioned parent.
    /// </summary>
    /// <param name="eventSchema">The event store's schema.</param>
    /// <remarks>
    /// <para>
    /// No scan of either table: <c>pg_stats</c> is the planner's sample from the last <c>ANALYZE</c>, and
    /// <c>pg_class.reltuples</c> its estimate of the row count. It is what lets E05, E06 and E07 run at every
    /// interval for the price of a catalog read. A relation with no statistics at all still answers one row,
    /// with a <see langword="null" /> column, so its row count and when it was analysed are known.
    /// </para>
    /// <para>
    /// A partition's name is never returned: under per-tenant partitioning it spells the tenant. A row says only
    /// which table it belongs to, whether it is that table itself, and its size.
    /// </para>
    /// <para>
    /// Columns in order: <c>root</c>, <c>is_root</c>, <c>relation</c>, <c>relkind</c>, <c>reltuples</c>, <c>leaves</c>,
    /// <c>leaf_rows</c>, <c>analyzed_at</c>, <c>readable</c>, <c>attname</c>, <c>inherited</c>,
    /// <c>null_frac</c>, <c>n_distinct</c>, <c>common_values</c>, <c>common_frequencies</c>, <c>histogram</c>.
    /// </para>
    /// </remarks>
    public static HealthQuery EventStatistics(string eventSchema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventSchema);

        const string Sql =
            """
            with recursive roots as (
              select c.oid, c.relname::text as root
                from pg_catalog.pg_class c
                join pg_catalog.pg_namespace n on n.oid = c.relnamespace
               where n.nspname = @schema
                 and c.relname = any(@tables)
                 and c.relkind in ('r', 'p')
            ),
            tree as (
              select r.oid, r.root, true as is_root from roots r
              union all
              select i.inhrelid, t.root, false from pg_catalog.pg_inherits i join tree t on t.oid = i.inhparent
            ),
            rels as (
              select t.root,
                     t.is_root,
                     c.oid,
                     c.relname,
                     c.relkind,
                     c.reltuples::float8 as reltuples,
                     n.nspname,
                     pg_catalog.count(*) filter (where c.relkind = 'r') over (partition by t.root) as leaves,
                     pg_catalog.sum(case when c.relkind = 'r' and c.reltuples > 0 then c.reltuples::float8 else 0 end)
                       over (partition by t.root) as leaf_rows,
                     pg_catalog.row_number() over (partition by t.root, c.relkind = 'r' order by c.reltuples desc, c.oid) as size_rank
                from tree t
                join pg_catalog.pg_class c on c.oid = t.oid
                join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            ),
            kept as (
              select r.* from rels r where r.is_root or (r.relkind = 'r' and r.size_rank <= @max_relations)
            )
            select k.root,
                   k.is_root,
                   k.oid::bigint as relation,
                   k.relkind::text as relkind,
                   k.reltuples,
                   k.leaves::integer as leaves,
                   k.leaf_rows,
                   greatest(pg_catalog.pg_stat_get_last_analyze_time(k.oid), pg_catalog.pg_stat_get_last_autoanalyze_time(k.oid)) as analyzed_at,
                   pg_catalog.has_table_privilege(k.oid, 'SELECT') as readable,
                   s.attname::text as attname,
                   coalesce(s.inherited, false) as inherited,
                   coalesce(s.null_frac, 0)::float8 as null_frac,
                   coalesce(s.n_distinct, 0)::float8 as n_distinct,
                   s.most_common_vals::text::text[] as common_values,
                   s.most_common_freqs::float8[] as common_frequencies,
                   s.histogram_bounds::text::text[] as histogram
              from kept k
              left join pg_catalog.pg_stats s
                on s.schemaname = k.nspname
               and s.tablename = k.relname
               and s.attname = any(case when k.root = @events then @event_columns else @stream_columns end)
             order by k.root, k.is_root desc, k.reltuples desc, k.oid, s.attname, s.inherited
            """;

        return new HealthQuery(Sql,
        [
            Text("schema", eventSchema),
            TextArray("tables", StatisticsTables),
            Text("events", EventsTable),
            TextArray("event_columns", EventStatisticsColumns),
            TextArray("stream_columns", StreamStatisticsColumns),
            Integer("max_relations", MaxStatisticsRelations),
        ]);
    }

    /// <summary>Reads one row of <see cref="EventStatistics" />.</summary>
    public static EventStatisticsRow ReadStatistics(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return new EventStatisticsRow(
            reader.GetString(0),
            reader.GetBoolean(1),
            reader.GetInt64(2),
            reader.GetString(3),
            reader.GetDouble(4),
            reader.GetInt32(5),
            reader.IsDBNull(6) ? 0 : reader.GetDouble(6),
            NullableTimestamp(reader, 7),
            !reader.IsDBNull(8) && reader.GetBoolean(8),
            reader.IsDBNull(9) ? null : reader.GetString(9),
            reader.GetBoolean(10),
            reader.GetDouble(11),
            reader.GetDouble(12),
            reader.IsDBNull(13) ? [] : reader.GetFieldValue<string[]>(13),
            reader.IsDBNull(14) ? [] : reader.GetFieldValue<double[]>(14),
            reader.IsDBNull(15) ? [] : reader.GetFieldValue<string[]>(15));
    }

    /// <summary>
    /// The recent-traffic profile: the newest <see cref="TrafficWindow" /> events of <c>mt_events</c>, read once,
    /// and folded in the database into the window's totals, its event types, its busiest streams and - on a
    /// conjoined store - its busiest tenants.
    /// </summary>
    /// <param name="shape">What the table has, and the store's tombstone type.</param>
    /// <remarks>
    /// <para>
    /// <b>One bounded read.</b> <c>order by seq_id desc limit @window</c> is an Index Scan Backward of the primary
    /// key on a plain table, and a Merge Append of one per partition on an archive-partitioned one, stopped after
    /// <see cref="TrafficWindow" /> rows: the planner sees the bound. It must not be written as
    /// <c>seq_id &gt; (select max) - window</c>, whose bound is an InitPlan value the planner cannot see - once
    /// archiving in place had lowered the table's correlation, that form was planned as a Seq Scan of the whole of
    /// <c>mt_events</c> (measured by the H6 review on PostgreSQL 17 at 3M rows, and pinned by
    /// <c>EventTrafficPlanLiveTests</c>, which fails on any Seq Scan). The window is a <c>materialized</c> CTE read
    /// by every branch, so the table is read once, and the statement runs under the runner's
    /// <c>statement_timeout</c>. Payload sizes are <c>pg_column_size</c> - the stored, possibly compressed, size -
    /// with the percentiles computed in SQL, so no payload leaves the database.
    /// </para>
    /// <para>
    /// <b>Not for a store that partitions its events by tenant</b>, where every tenant numbers its events from one,
    /// so the newest sequence numbers are not the newest events (and the read would reach every partition); the
    /// checks refuse that shape before building this.
    /// </para>
    /// <para>
    /// Tombstones (<c>@tombstone</c>) are counted in the totals and kept out of the stream ranking: Marten files
    /// every tombstone under one stream of its own, which would otherwise always look like the hottest one.
    /// </para>
    /// <para>
    /// <b>Transactions, not events, for a stream's rate.</b> Each stream row counts the distinct <c>xmin</c> of its
    /// rows - the transaction that wrote each one, kept when a row is frozen - so a bulk import that appends a
    /// thousand events in one <c>SaveChanges</c> is one transaction, not a thousand writers. <c>xid</c> has no
    /// ordering operator for <c>count(distinct)</c> to sort by, so it is counted as its number
    /// (<c>xmin::text::bigint</c>). A row rewritten in place since - archiving does that - carries the rewriting
    /// transaction's id instead, and such a stream is archived, which E03 does not report.
    /// </para>
    /// </remarks>
    public static HealthQuery TrafficProfile(TrafficProfileShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentException.ThrowIfNullOrWhiteSpace(shape.EventSchema);
        ArgumentException.ThrowIfNullOrWhiteSpace(shape.TombstoneType);

        string events = SqlIdentifier.Qualify(shape.EventSchema, EventsTable);

        StringBuilder sql = new();
        sql.Append("with win as materialized (\n");
        sql.Append("  select e.seq_id,\n");
        sql.Append("         e.type::text as type,\n");
        sql.Append("         e.stream_id::text as stream,\n");
        sql.Append("         e.tenant_id::text as tenant_id,\n");
        sql.Append(shape.HasIsArchived ? "         e.is_archived as archived,\n" : "         false as archived,\n");
        sql.Append("         (pg_catalog.pg_column_size(e.data)");
        if (shape.HasBinaryData)
        {
            sql.Append(" + coalesce(pg_catalog.pg_column_size(e.bdata), 0)");
        }

        sql.Append(")::bigint as bytes,\n");
        sql.Append("         e.\"timestamp\" as appended_at,\n");
        sql.Append("         e.xmin::text::bigint as xact\n");
        sql.Append("    from ").Append(events).Append(" e\n");
        sql.Append("   order by e.seq_id desc\n");
        sql.Append("   limit @window\n");
        sql.Append(")\n");

        sql.Append(
            """
            select 'total'::text as kind,
                   null::text as name,
                   null::text as tenant_id,
                   pg_catalog.count(*) as events,
                   coalesce(pg_catalog.sum(w.bytes), 0)::bigint as bytes,
                   (pg_catalog.percentile_disc(0.5::float8) within group (order by w.bytes))::bigint as median_bytes,
                   (pg_catalog.percentile_disc(0.95::float8) within group (order by w.bytes))::bigint as p95_bytes,
                   pg_catalog.max(w.bytes) as max_bytes,
                   pg_catalog.min(w.seq_id) as first_seq,
                   pg_catalog.max(w.seq_id) as last_seq,
                   pg_catalog.min(w.appended_at) as first_at,
                   pg_catalog.max(w.appended_at) as last_at,
                   pg_catalog.count(*) filter (where w.type = @tombstone) as tombstones,
                   pg_catalog.count(*) filter (where w.archived) as archived,
                   pg_catalog.count(distinct w.tenant_id) as tenants,
                   null::bigint as transactions
              from win w
            union all
            (select 'type', w.type, null::text, pg_catalog.count(*), coalesce(pg_catalog.sum(w.bytes), 0)::bigint, null::bigint,
                    (pg_catalog.percentile_disc(0.95::float8) within group (order by w.bytes))::bigint, pg_catalog.max(w.bytes),
                    pg_catalog.min(w.seq_id), pg_catalog.max(w.seq_id), null::timestamptz, null::timestamptz,
                    pg_catalog.count(*) filter (where w.type = @tombstone), pg_catalog.count(*) filter (where w.archived), null::bigint,
                    null::bigint
               from win w
              group by w.type
              order by 4 desc, 2
              limit @max_types)
            union all
            (select 'stream', w.stream,
            """);

        // A stream is one tenant's on a conjoined store, so it is grouped with its tenant there. Elsewhere every row
        // of one stream is one group whatever tenant_id the rows carry, so one stream is never two rows - and never
        // two findings under one key.
        sql.Append(shape.ByTenant ? " w.tenant_id," : " null::text,");

        sql.Append(
            """
             pg_catalog.count(*), coalesce(pg_catalog.sum(w.bytes), 0)::bigint, null::bigint,
                    null::bigint, pg_catalog.max(w.bytes), pg_catalog.min(w.seq_id), pg_catalog.max(w.seq_id),
                    pg_catalog.min(w.appended_at), pg_catalog.max(w.appended_at), null::bigint,
                    pg_catalog.count(*) filter (where w.archived), null::bigint, pg_catalog.count(distinct w.xact)
               from win w
              where w.type <> @tombstone
            """);

        sql.Append(shape.ByTenant
            ? "\n  group by w.tenant_id, w.stream\n  order by 4 desc, 3, 2\n  limit @max_streams)"
            : "\n  group by w.stream\n  order by 4 desc, 2\n  limit @max_streams)");

        if (shape.ByTenant)
        {
            sql.Append(
                """

                union all
                (select 'tenant', null::text, w.tenant_id, pg_catalog.count(*), coalesce(pg_catalog.sum(w.bytes), 0)::bigint, null::bigint,
                        null::bigint, pg_catalog.max(w.bytes), pg_catalog.min(w.seq_id), pg_catalog.max(w.seq_id),
                        null::timestamptz, null::timestamptz, pg_catalog.count(*) filter (where w.type = @tombstone),
                        pg_catalog.count(*) filter (where w.archived), null::bigint, null::bigint
                   from win w
                  group by w.tenant_id
                  order by 4 desc, 3
                  limit @max_tenants)
                """);
        }

        List<NpgsqlParameter> parameters =
        [
            new NpgsqlParameter("window", NpgsqlDbType.Bigint) { Value = TrafficWindow },
            Text("tombstone", shape.TombstoneType),
            Integer("max_types", MaxTypeRows),
            Integer("max_streams", MaxStreamRows),
        ];

        if (shape.ByTenant)
        {
            parameters.Add(Integer("max_tenants", MaxTenantRows));
        }

        return new HealthQuery(sql.ToString(), parameters);
    }

    /// <summary>Reads one row of <see cref="TrafficProfile" />.</summary>
    public static TrafficProfileRow ReadTraffic(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return new TrafficProfileRow(
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetInt64(3),
            reader.IsDBNull(4) ? 0 : reader.GetInt64(4),
            NullableInt64(reader, 5),
            NullableInt64(reader, 6),
            NullableInt64(reader, 7),
            NullableInt64(reader, 8),
            NullableInt64(reader, 9),
            NullableTimestamp(reader, 10),
            NullableTimestamp(reader, 11),
            NullableInt64(reader, 12),
            NullableInt64(reader, 13),
            NullableInt64(reader, 14),
            NullableInt64(reader, 15));
    }

    /// <summary>
    /// E09: the compacted streams whose snapshot is empty - a <c>Compacted&lt;T&gt;</c> event at the stream's compaction
    /// watermark whose <c>Snapshot</c> is JSON <c>null</c>, which Marten before 9.57 wrote for a stream its own aggregate had
    /// deleted (marten#5797).
    /// </summary>
    /// <param name="shape">The event store's schema and whether it is conjoined.</param>
    /// <remarks>
    /// <para>
    /// <b>Bounded by construction.</b> It never scans <c>mt_events</c> by <c>mt_dotnet_type</c>. It reads the streams that have a
    /// watermark (<c>mt_streams.compacted_version &gt; 0</c>, <see cref="MaxCompactedProbes" /> of them, one more to know whether
    /// there were more) and probes <i>one</i> event of each: the one at that version, through the <c>(stream_id, version)</c>
    /// key - with the stream's tenant on a conjoined store, where the key carries it - which is where compaction writes the
    /// snapshot (it keeps the last folded event's version). Only then are the type and the snapshot looked at, with the
    /// release notes' own predicate: <c>'null'::jsonb in (data-&gt;'Snapshot', data-&gt;'snapshot')</c>, both spellings because
    /// the serializer's casing is the host's. It runs inside the health runner's read-only transaction under
    /// <c>statement_timeout</c>; a timeout is a "not checked" row. <c>mt_streams</c> has no index on <c>compacted_version</c>, so
    /// the candidate read is a sequential scan until <see cref="MaxCompactedProbes" /> + 1 rows are found (the whole table when
    /// few streams are compacted); the probe alone is by key.
    /// </para>
    /// <para>
    /// <b>Rows.</b> One <see cref="SummaryRow" /> (columns <c>first</c>: the candidates read, at most
    /// <see cref="MaxCompactedProbes" /> + 1; <c>second</c>: the damaged streams in all), then up to
    /// <see cref="MaxEmptySnapshotStreams" /> <see cref="StreamRow" /> rows per tenant (per database when not conjoined), for up
    /// to <see cref="MaxEmptySnapshotTenants" /> tenants: the stream's id, its tenant on a conjoined store, its watermark
    /// version and how many damaged streams its tenant holds. Every name is a quoted identifier through
    /// <see cref="SqlIdentifier" />; the type pattern and every cap are parameters.
    /// </para>
    /// </remarks>
    public static HealthQuery EmptyCompactedSnapshots(EmptySnapshotShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentException.ThrowIfNullOrWhiteSpace(shape.EventSchema);

        string streams = SqlIdentifier.Qualify(shape.EventSchema, StreamsTable);
        string events = SqlIdentifier.Qualify(shape.EventSchema, EventsTable);

        StringBuilder sql = new();
        sql.Append("with picked as materialized (\n");
        sql.Append("  select s.id, s.tenant_id, s.compacted_version\n");
        sql.Append("    from ").Append(streams).Append(" s\n");
        sql.Append("   where s.compacted_version > 0\n");
        sql.Append("   limit @candidates\n");
        sql.Append("), bounded as materialized (\n");
        sql.Append("  select b.id, b.tenant_id, b.compacted_version\n");
        sql.Append("    from picked b\n");
        sql.Append("   order by b.tenant_id, b.id\n");
        sql.Append("   limit @max_probed\n");
        sql.Append("), damaged as materialized (\n");
        sql.Append("  select b.id::text as stream,\n");
        sql.Append(shape.Conjoined ? "         b.tenant_id::text as tenant_id,\n" : "         null::text as tenant_id,\n");
        sql.Append("         b.compacted_version as version\n");
        sql.Append("    from bounded b\n");
        sql.Append("    join ").Append(events).Append(" e\n");
        sql.Append("      on e.stream_id = b.id\n");
        sql.Append("     and e.version = b.compacted_version\n");

        if (shape.Conjoined)
        {
            sql.Append("     and e.tenant_id = b.tenant_id\n");
        }

        sql.Append("   where e.mt_dotnet_type like @compacted_type\n");
        sql.Append("     and 'null'::pg_catalog.jsonb in (e.data -> 'Snapshot', e.data -> 'snapshot')\n");
        sql.Append("), ranked as (\n");
        sql.Append("  select d.stream, d.tenant_id, d.version,\n");
        sql.Append("         pg_catalog.row_number() over (partition by d.tenant_id order by d.stream) as rn,\n");
        sql.Append("         pg_catalog.count(*) over (partition by d.tenant_id) as in_tenant,\n");
        sql.Append("         pg_catalog.dense_rank() over (order by d.tenant_id) as tenant_rank\n");
        sql.Append("    from damaged d\n");
        sql.Append(")\n");
        sql.Append("select 'summary'::text as kind,\n");
        sql.Append("       null::text as stream,\n");
        sql.Append("       null::text as tenant_id,\n");
        sql.Append("       (select pg_catalog.count(*) from picked) as first,\n");
        sql.Append("       (select pg_catalog.count(*) from damaged) as second\n");
        sql.Append("union all\n");
        sql.Append("(select 'stream', r.stream, r.tenant_id, r.version, r.in_tenant\n");
        sql.Append("   from ranked r\n");
        sql.Append("  where r.rn <= @max_listed\n");
        sql.Append("    and r.tenant_rank <= @max_tenants\n");
        sql.Append("  order by r.tenant_id, r.stream)");

        return new HealthQuery(
            sql.ToString(),
            [
                Integer("candidates", MaxCompactedProbes + 1),
                Integer("max_probed", MaxCompactedProbes),
                Text("compacted_type", CompactedEventTypePattern),
                Integer("max_listed", MaxEmptySnapshotStreams),
                Integer("max_tenants", MaxEmptySnapshotTenants),
            ]);
    }

    /// <summary>Reads one row of <see cref="EmptyCompactedSnapshots" />.</summary>
    public static EmptySnapshotRow ReadEmptySnapshot(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return new EmptySnapshotRow(
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? 0 : reader.GetInt64(3),
            reader.IsDBNull(4) ? 0 : reader.GetInt64(4));
    }

    /// <summary>
    /// The newest <see cref="MaxSkipRows" /> rows of <c>mt_high_water_skips</c> and the server's clock - always at least one
    /// row, so the clock is there when no gap was ever skipped.
    /// </summary>
    /// <param name="eventSchema">The event store's schema. The table must exist.</param>
    /// <param name="shape">
    /// Which of its optional columns exist: one the database does not have yet (a schema before Marten 10's migration) is read as
    /// <c>null</c>, so the statement never names a column that is not there. Required, so a caller cannot forget to probe.
    /// </param>
    /// <param name="tenantPartitioned">Whether the store has <c>Events.UseTenantPartitionedEvents</c> on.</param>
    /// <remarks>
    /// <para>
    /// Without per-tenant partitioning every row is the store-global mark's, <c>ending_sequence</c> only grows (Marten inserts it
    /// with <c>on conflict do nothing</c>) and the newest skips are the last in the primary key: one backward index walk of at
    /// most <see cref="MaxSkipRows" /> entries however long the table has grown, which is also time order.
    /// </para>
    /// <para>
    /// Under per-tenant partitioned events a tenant's own mark has a sequence of its own, so <c>ending_sequence</c> no longer
    /// says which skip is newest across marks: the order is <c>timestamp</c>, then the mark, then the sequence. <c>timestamp</c>
    /// has no index, so <b>there this is a full read of the table</b>, sorted for its top <see cref="MaxSkipRows" />; Marten
    /// never prunes the table, so the cost grows with the skips a store has ever recorded, and a statement timeout reads as
    /// the check being unavailable.
    /// </para>
    /// <para>
    /// Columns: <c>server_now</c>, <c>ending_sequence</c>, <c>starting_sequence</c>, <c>skipped_at</c>, <c>tenant_id</c>,
    /// <c>reason</c>, <c>closed_at</c>.
    /// </para>
    /// </remarks>
    public static HealthQuery HighWaterSkips(string eventSchema, HighWaterSkipsShape shape, bool tenantPartitioned)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventSchema);
        ArgumentNullException.ThrowIfNull(shape);

        string inner = tenantPartitioned
            ? "s.\"timestamp\" desc nulls last, " + (shape.HasTenantId ? "s.tenant_id, " : string.Empty) + "s.ending_sequence desc"
            : "s.ending_sequence desc";
        string outer = tenantPartitioned
            ? "k.skipped_at desc nulls last, k.tenant_id, k.ending_sequence desc nulls last"
            : "k.ending_sequence desc nulls last";

        string sql =
            "select pg_catalog.transaction_timestamp() as server_now, k.ending_sequence, k.starting_sequence, k.skipped_at, "
            + "k.tenant_id, k.reason, k.closed_at, k.gaps\n"
            + "from (values (1)) as one(x)\n"
            + "left join lateral (\n"
            + "  select s.ending_sequence, s.starting_sequence, s.\"timestamp\" as skipped_at,\n"
            + "         " + (shape.HasTenantId ? "s.tenant_id::text" : "null::text") + " as tenant_id,\n"
            + "         " + (shape.HasReason ? "s.reason::text" : "null::text") + " as reason,\n"
            + "         " + (shape.HasClosedAt ? "s.closed_at" : "null::timestamptz") + " as closed_at,\n"
            + "         " + (shape.HasGaps ? "s.gaps" : "null::bigint[]") + " as gaps\n"
            + "    from " + SqlIdentifier.Qualify(eventSchema, HighWaterSkipsTable) + " s\n"
            + "   order by " + inner + "\n"
            + "   limit @limit\n"
            + ") k on true\n"
            + "order by " + outer;

        return new HealthQuery(sql, [Integer("limit", MaxSkipRows)]);
    }

    /// <summary>Reads one row of <see cref="HighWaterSkips" />.</summary>
    public static HighWaterSkipRow ReadSkip(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return new HighWaterSkipRow(
            reader.GetFieldValue<DateTimeOffset>(0),
            NullableInt64(reader, 1),
            NullableInt64(reader, 2),
            NullableTimestamp(reader, 3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            NullableTimestamp(reader, 6),
            reader.IsDBNull(7) ? null : reader.GetFieldValue<long[]>(7));
    }

    /// <summary>
    /// What <c>mt_high_water_late_events</c> holds - how many late events, how many were detected within
    /// <paramref name="windowSeconds" />, the latest time, how many were skipped as <see cref="ProvenReason" /> and how many have a
    /// repaired projection, as one row.
    /// </summary>
    /// <param name="eventSchema">The event store's schema. The table must exist.</param>
    /// <param name="shape">Which of its optional columns exist; one that is not there reads as none.</param>
    /// <param name="windowSeconds">The length of "recent", in seconds, measured back from the server's clock.</param>
    /// <remarks>
    /// <para>
    /// Bounded: the sums run over a subquery of at most <see cref="MaxLateEventRows" /> + 1 rows - the ones with the highest
    /// primary key, <c>(seq_id, tenant_id)</c>, an index walk - so a table that grew large costs the same, and a <c>Total</c> of
    /// <see cref="MaxLateEventRows" /> + 1 means the cap or more, and every other count is over the capped rows alone. Under
    /// per-tenant partitioned events <c>seq_id</c> is a tenant's own sequence, so "highest" then compares sequences of different
    /// tenants: a cost choice, not a time order. Every value is a parameter.
    /// </para>
    /// <para>
    /// Columns: <c>total</c>, <c>recent</c>, <c>latest</c>, <c>proven</c>, <c>repaired</c>.
    /// </para>
    /// </remarks>
    public static HealthQuery LateEvents(string eventSchema, LateEventsShape? shape = null, int windowSeconds = 86_400)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventSchema);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowSeconds);

        shape ??= LateEventsShape.Full;

        string sql =
            "select pg_catalog.count(*) as total,\n"
            + "       pg_catalog.count(*) filter (where l.detected_at >= pg_catalog.transaction_timestamp() - (@window_seconds * interval '1 second')) as recent,\n"
            + "       pg_catalog.max(l.detected_at) as latest,\n"
            + "       pg_catalog.count(*) filter (where l.skip_reason = @proven) as proven,\n"
            + "       pg_catalog.count(*) filter (where coalesce(pg_catalog.cardinality(l.repaired_projections), 0) > 0) as repaired\n"
            + "  from (\n"
            + "    select e.detected_at,\n"
            + "           " + (shape.HasSkipReason ? "e.skip_reason::text" : "null::text") + " as skip_reason,\n"
            + "           " + (shape.HasRepairedProjections ? "e.repaired_projections" : "null::text[]") + " as repaired_projections\n"
            + "      from " + SqlIdentifier.Qualify(eventSchema, LateEventsTable) + " e\n"
            + "     order by e.seq_id desc, e.tenant_id desc\n"
            + "     limit @limit\n"
            + "  ) l";

        return new HealthQuery(
            sql,
            [
                Integer("window_seconds", windowSeconds),
                Text("proven", ProvenReason),
                Integer("limit", MaxLateEventRows + 1),
            ]);
    }

    /// <summary>Reads the one row of <see cref="LateEvents" />.</summary>
    public static LateEventsRow ReadLateEvents(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return new LateEventsRow(
            reader.GetInt64(0),
            reader.GetInt64(1),
            NullableTimestamp(reader, 2),
            reader.GetInt64(3),
            reader.GetInt64(4));
    }

    /// <summary>
    /// The progression rows of the named shards and of the store-global high-water mark - position, last write
    /// and <c>mode</c> where the table has it - with the server's clock; always at least one row.
    /// </summary>
    /// <param name="eventSchema">The event store's schema. The progression table must exist.</param>
    /// <param name="hasModeColumn">Whether the table has <c>mode</c> (every table Marten has created since 9.31, #5309).</param>
    /// <param name="shardIdentities">The shards, by <c>ShardName.Identity</c>.</param>
    /// <remarks>Columns: <c>server_now</c>, <c>name</c>, <c>last_seq_id</c>, <c>last_updated</c>, <c>mode</c>.</remarks>
    public static HealthQuery ProgressionModes(string eventSchema, bool hasModeColumn, IReadOnlyCollection<string> shardIdentities)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventSchema);
        ArgumentNullException.ThrowIfNull(shardIdentities);

        string sql =
            "select pg_catalog.transaction_timestamp() as server_now, p.name::text as name, p.last_seq_id, p.last_updated, "
            + (hasModeColumn ? "p.mode::text as mode" : "null::text as mode") + "\n"
            + "from (values (1)) as one(x)\n"
            + "left join " + SqlIdentifier.Qualify(eventSchema, ProgressionTable) + " p on p.name = any(@names)\n"
            + "order by p.name nulls first\n"
            + "limit " + (MaxProgressionRows + 1).ToString(CultureInfo.InvariantCulture);

        return new HealthQuery(sql, [TextArray("names", [.. shardIdentities, HighWaterMarkRow])]);
    }

    /// <summary>Reads one row of <see cref="ProgressionModes" />.</summary>
    public static ProgressionModeRow ReadProgressionMode(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return new ProgressionModeRow(
            reader.GetFieldValue<DateTimeOffset>(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            NullableInt64(reader, 2),
            NullableTimestamp(reader, 3),
            reader.IsDBNull(4) ? null : reader.GetString(4));
    }

    /// <summary>
    /// What the statistics collector says about <c>mt_dcb_tag_version</c>: its size, its update counters and its
    /// storage parameters, with the database's statistics-reset time - a catalog read.
    /// </summary>
    /// <param name="eventSchema">The event store's schema.</param>
    /// <remarks>
    /// The counters come from the collector's own functions (<c>pg_stat_get_tuples_updated</c>,
    /// <c>pg_stat_get_tuples_hot_updated</c>, <c>pg_stat_get_live_tuples</c>), which read shared memory and lock
    /// nothing. No row when the table does not exist. Columns: <c>reltuples</c>, <c>live_rows</c>,
    /// <c>updates</c>, <c>hot_updates</c>, <c>reloptions</c>, <c>stats_reset</c>.
    /// </remarks>
    public static HealthQuery DcbTagVersion(string eventSchema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventSchema);

        const string Sql =
            """
            select c.reltuples::float8 as reltuples,
                   pg_catalog.pg_stat_get_live_tuples(c.oid) as live_rows,
                   pg_catalog.pg_stat_get_tuples_updated(c.oid) as updates,
                   pg_catalog.pg_stat_get_tuples_hot_updated(c.oid) as hot_updates,
                   coalesce(c.reloptions, '{}'::text[]) as reloptions,
                   (select d.stats_reset from pg_catalog.pg_stat_database d where d.datname = pg_catalog.current_database()) as stats_reset
              from pg_catalog.pg_class c
              join pg_catalog.pg_namespace n on n.oid = c.relnamespace
             where n.nspname = @schema
               and c.relname = @table
               and c.relkind in ('r', 'p')
            """;

        return new HealthQuery(Sql, [Text("schema", eventSchema), Text("table", DcbTagVersionTable)]);
    }

    /// <summary>Reads one row of <see cref="DcbTagVersion" />.</summary>
    public static DcbTagVersionRow ReadDcbTagVersion(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return new DcbTagVersionRow(
            reader.GetDouble(0),
            reader.IsDBNull(1) ? 0 : reader.GetInt64(1),
            reader.IsDBNull(2) ? 0 : reader.GetInt64(2),
            reader.IsDBNull(3) ? 0 : reader.GetInt64(3),
            reader.IsDBNull(4) ? [] : reader.GetFieldValue<string[]>(4),
            NullableTimestamp(reader, 5));
    }

    private static long? NullableInt64(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);

    private static DateTimeOffset? NullableTimestamp(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

    private static NpgsqlParameter Text(string name, string value) => new(name, NpgsqlDbType.Text) { Value = value };

    private static NpgsqlParameter TextArray(string name, string[] values) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values };

    private static NpgsqlParameter Integer(string name, int value) => new(name, NpgsqlDbType.Integer) { Value = value };
}
