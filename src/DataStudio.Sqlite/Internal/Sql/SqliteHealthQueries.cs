using System.Globalization;

using Microsoft.Data.Sqlite;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>One key column of an index, as <c>pragma_index_xinfo</c> says it.</summary>
/// <param name="Table">The indexed table.</param>
/// <param name="Index">The index.</param>
/// <param name="Unique">Whether it is unique.</param>
/// <param name="Origin"><c>c</c> for <c>CREATE INDEX</c>, <c>u</c> for a <c>UNIQUE</c> constraint, <c>pk</c> for a primary key.</param>
/// <param name="Partial">Whether it has a <c>WHERE</c>.</param>
/// <param name="ColumnId">The column's position in the table; <c>-1</c> the row id, <c>-2</c> an expression.</param>
/// <param name="Column">The column's name, or <see langword="null" /> for the row id and for an expression.</param>
/// <param name="Collation">The collation the key is ordered by.</param>
/// <param name="Descending">Whether the key is descending.</param>
internal sealed record SqliteIndexKeyRow(string Table, string Index, bool Unique, string Origin, bool Partial, int ColumnId, string? Column, string Collation, bool Descending);

/// <summary>A new index, as a remedy names it.</summary>
/// <param name="Name">The name it takes.</param>
/// <param name="Statement">The statement that creates it.</param>
internal sealed record SqliteNewIndex(string Name, string Statement);

/// <summary>
/// What the health checks read and the statements their remedies name (AGENTS.md hard rule 4). Every read runs on the runner's guarded connection (D52) and uses
/// only what the authorizer already allows; nothing here writes.
/// </summary>
internal static class SqliteHealthQueries
{
    // Every index of every ordinary table of main, key columns only, in key order. A virtual table's shadow tables are its module's, not the application's.
    private const string IndexKeysSql =
        """
        select t.name, l.name, l."unique", l.origin, l.partial, x.cid, x.name, x.coll, x."desc"
        from pragma_table_list t, pragma_index_list(t.name) l, pragma_index_xinfo(l.name) x
        where t.schema = 'main'
          and t.type = 'table'
          and t.name not like 'sqlite\_%' escape '\'
          and x."key" = 1
        order by t.name, l.name, x.seqno
        """;

    private const string IndexCountSql = "select count(*) from sqlite_master where type = 'index'";

    private const string StatisticsTableSql = "select count(*) from sqlite_master where type = 'table' and name = 'sqlite_stat1'";

    /// <summary>
    /// L03's remedy, for the host to run in this order: <c>ANALYZE</c> writes <c>sqlite_stat1</c> whatever the tables hold, and the limit before it has SQLite read
    /// at most about that many rows of an index, so that it stays quick on a large one.
    /// </summary>
    public const string CollectStatisticsStatements = "PRAGMA analysis_limit = 400;\nANALYZE;";

    /// <summary>Every name the schema holds: what a new index cannot be called.</summary>
    private const string NamesSql = "select name from sqlite_master";

    /// <summary>The names the schema holds, compared as SQLite compares them, ignoring ASCII case.</summary>
    /// <param name="connection">The runner's connection.</param>
    public static HashSet<string> ReadNames(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = NamesSql;

        using SqliteDataReader reader = command.ExecuteReader();
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);

        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    /// <summary>The key columns of every index of every ordinary table, in table, index and key order.</summary>
    /// <param name="connection">The runner's connection.</param>
    public static List<SqliteIndexKeyRow> ReadIndexKeys(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = IndexKeysSql;

        using SqliteDataReader reader = command.ExecuteReader();
        List<SqliteIndexKeyRow> rows = [];

        while (reader.Read())
        {
            rows.Add(new SqliteIndexKeyRow(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt64(2) != 0,
                reader.GetString(3),
                reader.GetInt64(4) != 0,
                (int) reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                reader.GetInt64(8) != 0));
        }

        return rows;
    }

    /// <summary>How many indexes the schema holds, those SQLite made for a key among them.</summary>
    /// <param name="connection">The runner's connection.</param>
    public static long CountIndexes(SqliteConnection connection) => Count(connection, IndexCountSql);

    /// <summary>Whether <c>sqlite_stat1</c>, the table <c>ANALYZE</c> writes, exists.</summary>
    /// <param name="connection">The runner's connection.</param>
    public static bool HasStatisticsTable(SqliteConnection connection) => Count(connection, StatisticsTableSql) > 0;

    /// <summary>Whether this connection, opened with the application's own connection string keywords, enforces foreign keys.</summary>
    /// <param name="connection">The runner's connection.</param>
    public static bool ForeignKeysEnforced(SqliteConnection connection) => SqliteOverviewQueries.Pragma(connection, "foreign_keys") != 0;

    /// <summary>The index that would serve a foreign key's lookups, for the host's own migrations; <see langword="null" /> when a name cannot be quoted.</summary>
    /// <param name="table">The pointing table.</param>
    /// <param name="columns">The pointing columns, in the key's order.</param>
    /// <param name="collations">
    /// Beside each column, the collation its index column must carry because the lookup compares in it and the column's own is another; <see langword="null" />
    /// where the column's own serves.
    /// </param>
    /// <param name="taken">The names the schema holds, and those the statements before this one take.</param>
    public static SqliteNewIndex? CreateIndexStatement(string table, IReadOnlyList<string> columns, IReadOnlyList<string?> collations, IReadOnlySet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(collations);
        ArgumentNullException.ThrowIfNull(taken);

        string stem = "idx_" + table + "_" + string.Join("_", columns);
        string name = stem;

        for (int number = 2; taken.Contains(name); number++)
        {
            name = stem + "_" + number.ToString(CultureInfo.InvariantCulture);
        }

        if (SqliteSqlText.Quote(name) is not { } quotedName || SqliteSqlText.Quote(table) is not { } quotedTable)
        {
            return null;
        }

        List<string> quoted = new(columns.Count);

        for (int i = 0; i < columns.Count; i++)
        {
            if (SqliteSqlText.Quote(columns[i]) is not { } column)
            {
                return null;
            }

            if (collations[i] is { } collation)
            {
                // SQLite's own three are words of the language; a collation the application made is a name.
                if ((BuiltInCollation(collation) ? collation.ToUpperInvariant() : SqliteSqlText.Quote(collation)) is not { } written)
                {
                    return null;
                }

                column += " COLLATE " + written;
            }

            quoted.Add(column);
        }

        return new SqliteNewIndex(name, "CREATE INDEX " + quotedName + " ON " + quotedTable + " (" + string.Join(", ", quoted) + ");");

        static bool BuiltInCollation(string name) =>
            name.Equals("BINARY", StringComparison.OrdinalIgnoreCase)
            || name.Equals("NOCASE", StringComparison.OrdinalIgnoreCase)
            || name.Equals("RTRIM", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The statement that drops an index, for the host's own migrations; <see langword="null" /> when its name cannot be quoted.</summary>
    /// <param name="index">The index.</param>
    public static string? DropIndexStatement(string index) =>
        SqliteSqlText.Quote(index) is { } name ? "DROP INDEX \"main\"." + name + ";" : null;

    private static long Count(SqliteConnection connection, string sql)
    {
        ArgumentNullException.ThrowIfNull(connection);

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;

        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
}
