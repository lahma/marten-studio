namespace DataStudio.Database.Services.Query;

/// <summary>How the SQL console is asked to run a statement: as it is, or explained (X1).</summary>
internal enum SqlExplain
{
    /// <summary>As typed.</summary>
    None,

    /// <summary><c>EXPLAIN (FORMAT JSON)</c> of it: planned, never run.</summary>
    Plan,

    /// <summary>
    /// <c>EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)</c> of it: run, inside the console's read-only transaction and under its
    /// <c>statement_timeout</c>, and measured (K1).
    /// </summary>
    Analyze,
}
