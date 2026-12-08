namespace DataStudio.Postgres;

/// <summary>
/// The indexes on the tables the studio judges: which exist, on which columns, how large they are and whether they are used -
/// what a statement's plan depends on, which the findings alone (only the problem indexes) cannot say.
/// </summary>
/// <remarks>
/// It is the regular health sweep's own read, shared with every check that judges tables by their indexes: asking for it
/// costs the database no statement. The tables are the sweep's judged set (<see cref="Coverage" /> says what it leaves out), the
/// table whose indexes are largest by their estimated size together first, and each table's indexes largest first.
/// </remarks>
public sealed record PostgresIndexesSection
{
    /// <summary>Whether it was read; when not, the other properties keep their defaults.</summary>
    public PostgresReadOutcome Outcome { get; init; }

    /// <summary>
    /// Why it was not read, or - when it was - what is missing from it: the tables whose indexes were listed without their
    /// definitions, and what the sweep's table set leaves out.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>When the regular sweep read it.</summary>
    public DateTimeOffset MeasuredAt { get; init; }

    /// <summary>Whether sizes come from the catalog's page counts rather than from the files. A sweep locks nothing it lists, so this is true.</summary>
    public bool SizesAreEstimates { get; init; }

    /// <summary>Since when the scan counts have counted (the statistics' last reset); <see langword="null" /> when it is not known.</summary>
    public DateTimeOffset? StatisticsSince { get; init; }

    /// <summary>
    /// What the judged set of tables leaves out - "the 2,000 largest of 3,412 tables by estimated size" - or <see langword="null" />
    /// when every table is judged. An index on a table outside it is not listed.
    /// </summary>
    public string? Coverage { get; init; }

    /// <summary>How many indexes are not listed because the list holds at most 1,000: the smallest tables' indexes.</summary>
    public int IndexesLeftOut { get; init; }

    /// <summary>
    /// How many tables were locked for a schema change when the sweep read their indexes. Their indexes are listed without a
    /// definition or columns (<see cref="PostgresIndex.Definition" />).
    /// </summary>
    public int UndeparsedTables { get; init; }

    /// <summary>
    /// The indexes: by table, largest first by its indexes' estimated size together (ties by schema, then table name), and within a
    /// table largest first, then by name; at most 1,000.
    /// </summary>
    public IReadOnlyList<PostgresIndex> Indexes { get; init; } = [];
}
