namespace DataStudio.Firebird.Internal.Sql;

/// <summary>The highest record format a table has used.</summary>
/// <param name="Table">The table.</param>
/// <param name="Format">Its highest <c>RDB$FORMAT</c>.</param>
internal sealed record FirebirdRecordFormatRow(string Table, int Format);

/// <summary>One index of a table of the application.</summary>
/// <param name="Name">The index.</param>
/// <param name="Table">Its table.</param>
/// <param name="Unique">Whether it is unique.</param>
/// <param name="Inactive">Whether it is inactive.</param>
/// <param name="Descending">Whether it is descending: a Firebird index has one direction.</param>
/// <param name="Selectivity">The selectivity last calculated for it, which is one divided by the number of distinct keys; null or zero where it was never calculated.</param>
/// <param name="Constraint">The kind of constraint it backs (<c>PRIMARY KEY</c>, <c>UNIQUE</c>, <c>FOREIGN KEY</c>), or null for one somebody created.</param>
/// <param name="Expression">The source of an expression index's expression.</param>
/// <param name="Condition">The source of a partial index's condition (5.0).</param>
/// <param name="Columns">Its columns in order; empty for an expression index.</param>
/// <param name="ConstraintName">The name of the constraint it backs, or null.</param>
internal sealed record FirebirdHealthIndexRow(
    string Name,
    string Table,
    bool Unique,
    bool Inactive,
    bool Descending,
    double? Selectivity,
    string? Constraint,
    string? Expression,
    string? Condition,
    IReadOnlyList<string> Columns,
    string? ConstraintName = null);

/// <summary>A persistent table of the application with no primary key and no unique constraint.</summary>
/// <param name="Table">The table.</param>
/// <param name="UniqueIndex">Whether an active unique index is over it, which names a row for replication though it is no constraint.</param>
internal sealed record FirebirdKeylessTableRow(string Table, FirebirdUniqueIndex UniqueIndex);

/// <summary>What the unique indexes of a table with no key hold, as the read numbers it.</summary>
internal enum FirebirdUniqueIndex
{
    /// <summary>It has none.</summary>
    None = 0,

    /// <summary>Only partial ones (5.0), which leave out the rows outside their condition.</summary>
    SomeRows = 1,

    /// <summary>At least one over all of its rows.</summary>
    EveryRow = 2,
}

/// <summary>A trigger of the application that is switched off.</summary>
/// <param name="Name">The trigger.</param>
/// <param name="Table">Its table or view, or null for a trigger of the database.</param>
internal sealed record FirebirdDisabledTriggerRow(string Name, string? Table);

/// <summary>
/// What the Health page's checks read of the catalog, in the read-only transaction of a <see cref="FirebirdReader" /> (D58), and the statements their remedies show a
/// person, which the studio never runs.
/// </summary>
/// <remarks>Values are parameters; what a remedy names is quoted through <see cref="FirebirdSqlText" />. Only what the application made is listed: no system flag.</remarks>
internal static class FirebirdHealthQueries
{
    /// <summary>The tables whose highest record format is at least <paramref name="floor" />, the highest first.</summary>
    /// <param name="session">The read's session.</param>
    /// <param name="floor">The lowest format worth reading.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static Task<List<FirebirdRecordFormatRow>> ReadRecordFormatsAsync(FirebirdReadSession session, int floor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        const string Sql =
            "select r.rdb$relation_name, cast(max(f.rdb$format) as integer) from rdb$relations r join rdb$formats f on f.rdb$relation_id = r.rdb$relation_id "
            + "where coalesce(r.rdb$system_flag, 0) = 0 and r.rdb$view_blr is null "
            + "group by r.rdb$relation_name having max(f.rdb$format) >= @floor order by 2 desc, 1";

        return session.CreateCommand(Sql).AddParameter("@floor", floor).ListAsync(
            static r => new FirebirdRecordFormatRow(FirebirdCatalogQueries.Name(r, 0), r.GetInt32(1)),
            cancellationToken);
    }

    /// <summary>Every index of every table of the application, with its columns, by table and name.</summary>
    /// <param name="session">The read's session.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async Task<IReadOnlyList<FirebirdHealthIndexRow>> ReadIndexesAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        // A partial index is Firebird 5.0's: the column of its condition is in no older catalog.
        string condition = session.IsAtLeast(5) ? "i.rdb$condition_source" : "cast(null as varchar(1))";

        const string From = " from rdb$indices i join rdb$relations r on r.rdb$relation_name = i.rdb$relation_name";
        const string Own = " where coalesce(r.rdb$system_flag, 0) = 0 and coalesce(i.rdb$system_flag, 0) = 0";

        List<(string Index, string Column)> segments = await session.CreateCommand(
                "select s.rdb$index_name, s.rdb$field_name from rdb$index_segments s join rdb$indices i on i.rdb$index_name = s.rdb$index_name "
                + "join rdb$relations r on r.rdb$relation_name = i.rdb$relation_name" + Own + " order by s.rdb$index_name, s.rdb$field_position").ListAsync(
            static r => (FirebirdCatalogQueries.Name(r, 0), FirebirdCatalogQueries.Name(r, 1)),
            cancellationToken).ConfigureAwait(false);

        ILookup<string, string> columns = segments.ToLookup(static x => x.Index, static x => x.Column, StringComparer.Ordinal);

        string sql =
            "select i.rdb$index_name, i.rdb$relation_name, cast(coalesce(i.rdb$unique_flag, 0) as integer), cast(coalesce(i.rdb$index_inactive, 0) as integer), "
            + "cast(coalesce(i.rdb$index_type, 0) as integer), i.rdb$statistics, "
            + "(select first 1 c.rdb$constraint_type from rdb$relation_constraints c where c.rdb$index_name = i.rdb$index_name), "
            + "i.rdb$expression_source, " + condition + ", "
            + "(select first 1 c.rdb$constraint_name from rdb$relation_constraints c where c.rdb$index_name = i.rdb$index_name)"
            + From + Own + " order by i.rdb$relation_name, i.rdb$index_name";

        List<FirebirdHealthIndexRow> indexes = await session.CreateCommand(sql).ListAsync(
            r =>
            {
                string name = FirebirdCatalogQueries.Name(r, 0);

                return new FirebirdHealthIndexRow(
                    name,
                    FirebirdCatalogQueries.Name(r, 1),
                    r.GetInt32(2) != 0,
                    r.GetInt32(3) == 1,
                    r.GetInt32(4) != 0,
                    r.IsDBNull(5) ? null : r.GetDouble(5),
                    r.IsDBNull(6) ? null : FirebirdCatalogQueries.Name(r, 6),
                    r.IsDBNull(7) ? null : r.GetString(7).Trim(),
                    r.IsDBNull(8) ? null : r.GetString(8).Trim(),
                    [.. columns[name]],
                    r.IsDBNull(9) ? null : FirebirdCatalogQueries.Name(r, 9));
            },
            cancellationToken).ConfigureAwait(false);

        return indexes;
    }

    /// <summary>The persistent tables of the application with no primary key and no unique constraint, by name.</summary>
    /// <param name="session">The read's session.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static Task<List<FirebirdKeylessTableRow>> ReadKeylessTablesAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        // A partial index (5.0) holds not every row, so it names not every row.
        string rows = session.IsAtLeast(5) ? "case when i.rdb$condition_source is null then 2 else 1 end" : "2";

        // Type 0 is a persistent table: a view, an external table and a temporary table have another. A primary key whose index is inactive is still declared,
        // and what is wrong with it is the inactive index's finding.
        string sql =
            "select r.rdb$relation_name, cast(coalesce((select max(" + rows + ") from rdb$indices i where i.rdb$relation_name = r.rdb$relation_name "
            + "and i.rdb$unique_flag = 1 and coalesce(i.rdb$index_inactive, 0) = 0), 0) as integer) "
            + "from rdb$relations r where coalesce(r.rdb$system_flag, 0) = 0 and r.rdb$view_blr is null "
            + "and coalesce(r.rdb$relation_type, 0) = 0 and not exists(select 1 from rdb$relation_constraints c "
            + "where c.rdb$relation_name = r.rdb$relation_name and c.rdb$constraint_type in ('PRIMARY KEY', 'UNIQUE')) order by r.rdb$relation_name";

        return session.CreateCommand(sql).ListAsync(
            static r => new FirebirdKeylessTableRow(FirebirdCatalogQueries.Name(r, 0), (FirebirdUniqueIndex) r.GetInt32(1)),
            cancellationToken);
    }

    /// <summary>The application's triggers that are inactive, by name.</summary>
    /// <param name="session">The read's session.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static Task<List<FirebirdDisabledTriggerRow>> ReadDisabledTriggersAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        const string Sql =
            "select t.rdb$trigger_name, t.rdb$relation_name from rdb$triggers t where coalesce(t.rdb$system_flag, 0) = 0 and t.rdb$trigger_inactive = 1 "
            + "order by t.rdb$trigger_name";

        return session.CreateCommand(Sql).ListAsync(
            static r => new FirebirdDisabledTriggerRow(FirebirdCatalogQueries.Name(r, 0), r.IsDBNull(1) ? null : FirebirdCatalogQueries.Name(r, 1)),
            cancellationToken);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // What a remedy shows. None of it is run by the studio. Each is null where a name can be written in no statement.

    /// <summary>
    /// The open transactions that can hold cleanup back with their connections, the one it waits behind first: <c>CanHoldCleanup</c> and <c>Pin</c> of
    /// <see cref="Services.Firebird.FirebirdActivityTransaction" />, as SQL. One that was committed and retained goes on under a new number, and only the oldest
    /// transaction it was started beside says that it is old.
    /// </summary>
    public const string OldTransactions =
        "select t.mon$transaction_id, t.mon$oldest_active, t.mon$timestamp,\n"
        + "  a.mon$attachment_id, a.mon$user, a.mon$remote_process, a.mon$remote_address\n"
        + "from mon$transactions t join mon$attachments a on a.mon$attachment_id = t.mon$attachment_id\n"
        + "where t.mon$read_only = 0 or t.mon$isolation_mode not in (2, 3)\n"
        + "order by case when t.mon$isolation_mode in (2, 3) then t.mon$transaction_id\n"
        + "  else minvalue(t.mon$transaction_id, t.mon$oldest_active) end, t.mon$timestamp;";

    /// <summary>The statement that switches an inactive index on, which builds it again.</summary>
    /// <param name="index">The index.</param>
    public static string? ActivateIndex(string index) => FirebirdSqlText.Name(index) is { } name ? "ALTER INDEX " + name + " ACTIVE;" : null;

    /// <summary>The statement that drops an index.</summary>
    /// <param name="index">The index.</param>
    public static string? DropIndex(string index) => FirebirdSqlText.Name(index) is { } name ? "DROP INDEX " + name + ";" : null;

    /// <summary>The statement that calculates an index's selectivity again.</summary>
    /// <param name="index">The index.</param>
    public static string? SetStatistics(string index) => FirebirdSqlText.Name(index) is { } name ? "SET STATISTICS INDEX " + name + ";" : null;

    /// <summary>The statement that indexes a column of a table, with what the person names left open.</summary>
    /// <param name="table">The table.</param>
    public static string? CreateIndex(string table) => FirebirdSqlText.Name(table) is { } name ? "CREATE INDEX <index_name> ON " + name + " (<column>);" : null;

    /// <summary>The statement that gives a table a primary key, with what the person names left open.</summary>
    /// <param name="table">The table.</param>
    public static string? AddPrimaryKey(string table) =>
        FirebirdSqlText.Name(table) is { } name ? "ALTER TABLE " + name + " ADD CONSTRAINT <constraint_name> PRIMARY KEY (<column>);" : null;

    /// <summary>The statement that switches a trigger on.</summary>
    /// <param name="trigger">The trigger.</param>
    public static string? ActivateTrigger(string trigger) => FirebirdSqlText.Name(trigger) is { } name ? "ALTER TRIGGER " + name + " ACTIVE;" : null;
}
