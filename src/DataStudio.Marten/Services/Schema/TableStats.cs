using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Schema;

namespace DataStudio.Marten.Services.Schema;

/// <summary>
/// One table in the store's schemas, with what the database knows about its size and its use, and whose it
/// is.
/// </summary>
/// <param name="Schema">The schema it lives in.</param>
/// <param name="Table">The table name.</param>
/// <param name="TotalBytes">Heap plus indexes plus toast, its partitions' included.</param>
/// <param name="HeapBytes">The main fork alone, its partitions' included.</param>
/// <param name="IndexBytes">Every index on it, its partitions' included.</param>
/// <param name="EstimatedRows">
/// <c>reltuples</c>, which is a planner estimate and is negative until the table has been analyzed.
/// Always rendered with a <c>~</c> (D8). For a partitioned table, the sum over its partitions.
/// </param>
/// <param name="LiveRows"><c>n_live_tup</c>, or <see langword="null" /> when the collector has nothing.</param>
/// <param name="DeadRows"><c>n_dead_tup</c>, or <see langword="null" />.</param>
/// <param name="SequentialScans"><c>seq_scan</c>, or <see langword="null" />.</param>
/// <param name="IndexScans"><c>idx_scan</c>, or <see langword="null" />.</param>
/// <param name="LastVacuum">The later of the two vacuum timestamps, over its partitions too.</param>
/// <param name="LastAnalyze">The later of the two analyze timestamps, over its partitions too.</param>
/// <param name="CollectionAlias">
/// The document collection whose table this is, when it is one of <em>this</em> store's visible document
/// types - the link to Documents. That is the whole reason this screen is better than <c>\dt+</c>: the
/// studio knows which <c>mt_doc_*</c> table belongs to which registered type.
/// </param>
/// <param name="DocumentTypeName">The .NET type behind the alias, when there is one.</param>
/// <param name="Ownership">
/// Whose it is, by the database browser's own rules (<see cref="DatabaseObjectClassifier" />): a document
/// collection, the event store, a Marten-managed projection or extended table, Marten's infrastructure, or
/// not Marten at all - with the "recognised by name" hint for the last. A hidden document type's table is
/// never a <see cref="TableStats" /> at all.
/// </param>
/// <param name="OwnedByThisStore">
/// Whether it is the scope's store that declares it (or nobody), which is what makes a link to that store's
/// Documents or Streams the right link. Another registered store's table in a shared schema is labelled,
/// never linked into this store's screens.
/// </param>
/// <param name="IsPartitioned">Whether it is a partitioned table, whose partitions are rolled into this row.</param>
/// <param name="PartitionCount">
/// How many partitions hang directly off it - or <see langword="null" /> when that is withheld. A
/// per-tenant partition count is the number of tenants, so it is shown only past the database browser's
/// gate (<c>Capabilities.BrowseDatabase</c> and the write policy's yes); <see cref="SchemaTables.PartitionCountsWithheld" />
/// says why when it is not. The partitions' names are never here, whoever asks.
/// </param>
/// <param name="FiguresWithheld">
/// Whether the row figures - the estimate, the live and dead rows, the scan counters - are withheld: set for
/// Marten's tenancy registry tables (<c>mt_tenant_partitions</c>, <c>mt_tenant_databases</c>,
/// <c>mt_tenant_migration_log</c>) exactly when the partition counts are, because each holds a row per tenant
/// and its row count is the number of tenants. <see cref="EstimatedRows" /> is then <c>-1</c> and the counters
/// <see langword="null" />.
/// </param>
internal sealed record TableStats(
    string Schema,
    string Table,
    long TotalBytes,
    long HeapBytes,
    long IndexBytes,
    long EstimatedRows,
    long? LiveRows,
    long? DeadRows,
    long? SequentialScans,
    long? IndexScans,
    DateTimeOffset? LastVacuum,
    DateTimeOffset? LastAnalyze,
    string? CollectionAlias,
    string? DocumentTypeName,
    DatabaseObjectOwnership Ownership,
    bool OwnedByThisStore = true,
    bool IsPartitioned = false,
    int? PartitionCount = null,
    bool FiguresWithheld = false)
{
    /// <summary>The qualified name, which is what a person copies into psql.</summary>
    public string QualifiedName => Schema + "." + Table;

    /// <summary>Whether <c>reltuples</c> has anything to say yet.</summary>
    public bool HasRowEstimate => EstimatedRows >= 0;

    /// <summary>Whether it is one of the event store's own tables.</summary>
    public bool IsEventTable => Ownership.Owner == DatabaseObjectOwner.StoreEventStore;

    /// <summary><c>n_tup_upd</c> since the counters began, or <see langword="null" /> - and when withheld.</summary>
    public long? Updates { get; init; }

    /// <summary><c>n_tup_hot_upd</c> since the counters began, or <see langword="null" /> - and when withheld.</summary>
    public long? HotUpdates { get; init; }

    /// <summary><c>last_autovacuum</c> alone, where <see cref="LastVacuum" /> is the later of either kind.</summary>
    public DateTimeOffset? LastAutovacuum { get; init; }

    /// <summary>The TOAST table and its index, its partitions' TOAST pages included.</summary>
    public long ToastBytes { get; init; }

    /// <summary>
    /// The table's storage parameters (<c>reloptions</c>), each beside what the configuration declares when this
    /// Marten can declare them (F6).
    /// </summary>
    public IReadOnlyList<StorageParameterState> StorageParameters { get; init; } = [];

    /// <summary>
    /// Whether the declared storage parameters could be read - a document table of this store, on Marten 9.47+ -
    /// so a parameter the table has and the configuration does not is known to be undeclared rather than unknown.
    /// </summary>
    public bool DeclaredParametersKnown { get; init; }

    /// <summary>
    /// Its pgvector columns, in column order, each with its type and declared dimensions - from the catalog, never
    /// from a value.
    /// </summary>
    public IReadOnlyList<TableVectorColumn> VectorColumns { get; init; } = [];

    /// <summary>The share of dead rows among live and dead, or <see langword="null" /> when the collector has nothing.</summary>
    public double? DeadShare => LiveRows is { } live && DeadRows is { } dead && live + dead > 0
        ? (double) dead / (live + dead)
        : null;

    /// <summary>The share of updates since the counters began that were HOT, or <see langword="null" /> before the first.</summary>
    public double? HotShare => Updates is { } updates && updates > 0 && HotUpdates is { } hot
        ? (double) hot / updates
        : null;
}

/// <summary>One pgvector column of a table, as the Tables tab names it.</summary>
/// <param name="Name">The column.</param>
/// <param name="Type">Its pgvector type and declared dimensions.</param>
internal sealed record TableVectorColumn(string Name, PgVectorColumn Type)
{
    /// <summary>The column and its type, as a person reads them: <c>embedding vector(1536)</c>.</summary>
    public string Text => Name + " " + Type.Spelling;
}

/// <summary>The Tables tab's answer for one database.</summary>
/// <param name="Tables">
/// Every ordinary and partitioned table in the store's schemas, largest first - no partition, and no hidden
/// document type's table.
/// </param>
/// <param name="Schemas">The schemas that were asked about.</param>
/// <param name="DatabaseBytes"><c>pg_database_size</c> for the whole database.</param>
/// <param name="Reason">Why nothing could be read, or <see langword="null" />.</param>
/// <param name="PartitionCountsWithheld">
/// Why the partition counts - and the tenancy registry tables' row figures - are not shown, naming the gate
/// that is shut, or <see langword="null" /> when they are.
/// </param>
internal sealed record SchemaTables(
    IReadOnlyList<TableStats> Tables,
    IReadOnlyList<string> Schemas,
    long DatabaseBytes,
    string? Reason,
    string? PartitionCountsWithheld = null)
{
    /// <summary>Nothing read yet.</summary>
    public static SchemaTables Empty { get; } = new([], [], 0, null);

    /// <summary>The read failed, and this is why.</summary>
    public static SchemaTables Unavailable(string reason) => new([], [], 0, reason);

    /// <summary>A table was locked, and the read gave up rather than queue behind the lock (<c>55P03</c>).</summary>
    public static SchemaTables Locked(string reason) => new([], [], 0, reason) { Busy = true };

    /// <summary>
    /// Whether the read gave up on a lock - somebody is changing a table in these schemas right now - rather
    /// than failing. <see cref="Reason" /> says so, and trying again in a moment is the answer.
    /// </summary>
    public bool Busy { get; init; }

    /// <summary>
    /// What the list leaves out, and why, while a registered Marten store cannot be read - or
    /// <see langword="null" /> when every store could be (<see cref="SchemaClassification" />).
    /// </summary>
    public string? ClassificationNotice { get; init; }
}
