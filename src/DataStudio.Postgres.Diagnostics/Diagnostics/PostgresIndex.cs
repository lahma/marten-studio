namespace DataStudio.Postgres;

/// <summary>One index on a table the studio judges: what it is, what it covers, how large it is and whether it is used.</summary>
/// <remarks>
/// Read from the catalog by the regular health sweep. The size is the catalog's estimate and the scans are cumulative counts
/// since <see cref="PostgresIndexesSection.StatisticsSince" />.
/// </remarks>
public sealed record PostgresIndex
{
    /// <summary>The schema of the table.</summary>
    public string Schema { get; init; } = "";

    /// <summary>The table the index is on.</summary>
    public string Table { get; init; } = "";

    /// <summary>The index.</summary>
    public string Name { get; init; } = "";

    /// <summary>The access method: <c>btree</c>, <c>gin</c>, <c>gist</c>, <c>hash</c>, <c>brin</c>.</summary>
    public string AccessMethod { get; init; } = "";

    /// <summary>
    /// The statement that would create it, as Postgres reconstructs it (<c>pg_get_indexdef</c>); <see langword="null" /> for an
    /// index on a table that was locked for a schema change when the sweep read it, whose definition was not deparsed.
    /// </summary>
    public string? Definition { get; init; }

    /// <summary>
    /// Its key columns, in order - a column name, or an expression. Empty for an index whose definition was not deparsed
    /// (<see cref="Definition" />).
    /// </summary>
    public IReadOnlyList<string> KeyColumns { get; init; } = [];

    /// <summary>
    /// Its <c>INCLUDE</c> columns, in order. Empty when it has none, and for an index whose definition was not deparsed
    /// (<see cref="Definition" />).
    /// </summary>
    public IReadOnlyList<string> IncludeColumns { get; init; } = [];

    /// <summary>Whether it enforces uniqueness.</summary>
    public bool IsUnique { get; init; }

    /// <summary>Whether it backs the primary key.</summary>
    public bool IsPrimaryKey { get; init; }

    /// <summary>Whether it is a partial index: it has a <c>WHERE</c> predicate, so it covers only the rows that admits. Read from the catalog, so it is known for an index whose definition was not deparsed too.</summary>
    public bool IsPartial { get; init; }

    /// <summary>
    /// Whether the planner may use it (<c>indisvalid</c>): false after a failed concurrent build, or for a partitioned index some
    /// partition has no attached index for.
    /// </summary>
    public bool IsValid { get; init; } = true;

    /// <summary>The phase of an index build that is running right now and building this index (<c>pg_stat_progress_create_index</c>), or <see langword="null" />.</summary>
    public string? BuildPhase { get; init; }

    /// <summary>
    /// Its size in bytes, estimated from the catalog's page count (<c>relpages</c>, as of the last <c>VACUUM</c>, <c>ANALYZE</c> or
    /// build) and not measured; a partitioned table's index counts its partitions' indexes.
    /// </summary>
    public long Bytes { get; init; }

    /// <summary>
    /// How many scans have used it since <see cref="PostgresIndexesSection.StatisticsSince" /> (<c>idx_scan</c>, its partitions'
    /// included); <see langword="null" /> when the statistics collector has nothing.
    /// </summary>
    public long? Scans { get; init; }

    /// <summary>When it was last scanned (<c>last_idx_scan</c>, PostgreSQL 16 and later); <see langword="null" /> before 16, and when it has not been.</summary>
    public DateTimeOffset? LastScan { get; init; }

    /// <summary>Where it comes from, and so who may change it.</summary>
    public PostgresIndexOrigin Origin { get; init; }
}
