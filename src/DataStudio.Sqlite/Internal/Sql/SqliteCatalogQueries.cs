using System.Globalization;

using Microsoft.Data.Sqlite;

using SQLitePCL;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>One relation row of <c>pragma_table_list</c>, joined to its <c>sqlite_master</c> text.</summary>
/// <param name="Name">The name.</param>
/// <param name="Type"><c>table</c>, <c>view</c>, <c>virtual</c> or <c>shadow</c>.</param>
/// <param name="WithoutRowId">Whether it is declared <c>WITHOUT ROWID</c>.</param>
/// <param name="Strict">Whether it is declared <c>STRICT</c>.</param>
/// <param name="Sql">The text SQLite kept of its <c>CREATE</c> statement.</param>
/// <param name="HasPrimaryKey">Whether one of its columns is part of a primary key.</param>
/// <param name="RowIdShadowed">Whether a column is named <c>rowid</c>, which hides the table's row id from a read that says <c>rowid</c>.</param>
/// <param name="StatRows"><c>sqlite_stat1</c>'s row count for it, or <see langword="null" /> when <c>ANALYZE</c> never wrote one.</param>
internal sealed record SqliteTableRow(string Name, string Type, bool WithoutRowId, bool Strict, string? Sql, bool HasPrimaryKey, bool RowIdShadowed, long? StatRows);

/// <summary>One trigger of <c>sqlite_master</c>.</summary>
/// <param name="Name">The trigger's name.</param>
/// <param name="Table">The table or view it is on (<c>tbl_name</c>).</param>
/// <param name="Sql">The text of its <c>CREATE TRIGGER</c> statement.</param>
internal sealed record SqliteTriggerRow(string Name, string Table, string? Sql);

/// <summary>One column of <c>pragma_table_xinfo</c>.</summary>
/// <param name="Cid">Its position, from zero, counting the hidden ones.</param>
/// <param name="Name">Its name.</param>
/// <param name="Type">Its declared type, empty when it declares none.</param>
/// <param name="NotNull">Whether it is declared <c>NOT NULL</c>.</param>
/// <param name="Default">Its default expression, as written.</param>
/// <param name="PrimaryKeyPosition">Its one-based position in the primary key, or zero.</param>
/// <param name="Hidden"><c>0</c> an ordinary column, <c>1</c> a virtual table's hidden one, <c>2</c> a virtual generated column, <c>3</c> a stored generated column.</param>
internal sealed record SqliteColumnRow(int Cid, string Name, string Type, bool NotNull, string? Default, int PrimaryKeyPosition, int Hidden);

/// <summary>One index of <c>pragma_index_list</c>, with its key columns.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Unique">Whether it is unique.</param>
/// <param name="Origin"><c>c</c> for <c>CREATE INDEX</c>, <c>u</c> for a <c>UNIQUE</c> constraint, <c>pk</c> for a primary key.</param>
/// <param name="Partial">Whether it has a <c>WHERE</c>.</param>
/// <param name="KeyColumns">Its key columns in order, <see langword="null" /> for an expression.</param>
/// <param name="Sql">The text of its <c>CREATE INDEX</c> statement; <see langword="null" /> for one SQLite made, and when the text was not asked for.</param>
/// <param name="NotNullColumns">
/// For a partial index a person wrote (origin <c>c</c>), the columns its <c>WHERE</c> tests and nothing else does, each only for <c>IS NOT NULL</c>
/// (<c>SqliteDdl.NotNullPredicateColumns</c>); <see langword="null" /> otherwise.
/// </param>
internal sealed record SqliteIndexRow(
    string Name,
    bool Unique,
    string Origin,
    bool Partial,
    IReadOnlyList<string?> KeyColumns,
    string? Sql,
    IReadOnlyList<string>? NotNullColumns = null)
{
    /// <summary>
    /// Each key column's collation (<c>coll</c> of <c>pragma_index_xinfo</c>), aligned with <see cref="KeyColumns" />: SQLite's child lookup compares in the
    /// referenced key's collation and seeks an index column only when its collation is that one (#179).
    /// </summary>
    public IReadOnlyList<string> KeyCollations { get; init; } = [];
}

/// <summary>One column of one foreign key of <c>pragma_foreign_key_list</c>.</summary>
/// <param name="Table">The pointing table.</param>
/// <param name="Id">The key's number in that table.</param>
/// <param name="Seq">The column's position in the key.</param>
/// <param name="Parent">The referenced table, as written.</param>
/// <param name="From">The pointing column.</param>
/// <param name="To">The referenced column, <see langword="null" /> when the key names the parent's primary key.</param>
/// <param name="OnUpdate">The update action as SQLite says it (<c>NO ACTION</c>, <c>CASCADE</c>...).</param>
/// <param name="OnDelete">The delete action.</param>
internal sealed record SqliteForeignKeyRow(string Table, int Id, int Seq, string Parent, string? From, string? To, string OnUpdate, string OnDelete);

/// <summary>
/// The database browser's catalog reads for SQLite (AGENTS.md hard rule 4): the facts of <c>main</c> from <c>pragma_table_list</c>, <c>sqlite_master</c> and the table-valued
/// pragmas, every statement run on the runner's guarded connection (D52) and materialized before it returns.
/// </summary>
/// <remarks>
/// <para>
/// <b>The library's floor is 3.37.</b> <c>pragma_table_list</c> and its <c>strict</c> and <c>shadow</c> columns arrive there, and the browser's list of tables is built on it. A
/// library below it fails every catalog read with one sentence (<c>SqliteWords.CatalogLibraryTooOld</c>) while the Overview, Connection and Storage pages, which read none of this, keep
/// working. The master table is <c>sqlite_master</c>, the name every SQLite has; <c>sqlite_schema</c> is its alias from 3.33 (REVIEW-2A F7).
/// </para>
/// <para>
/// <b>Nothing here reads a row of the host's tables</b> and nothing writes, locks or migrates: the allowlist of <see cref="SqliteAuthorizer" /> (the catalog pragmas, with or
/// without an argument) is not widened. A pragma the authorizer refused is a failure to report, never a statement to work around.
/// </para>
/// </remarks>
internal static class SqliteCatalogQueries
{
    /// <summary>The first release the browser's catalog reads work on.</summary>
    internal static readonly Version Floor = new(3, 37, 0);

    /// <summary>The library's version.</summary>
    internal const string VersionSql = "select sqlite_version()";

    private const string StatRowsSql =
        "(select max(cast(substr(s.stat, 1, instr(s.stat || ' ', ' ') - 1) as integer)) from sqlite_stat1 s where s.tbl = l.name)";

    // A virtual table's columns are asked of its module, and a view's of the tables it reads: either can fail for a reason that is not the browser's, and one such failure must
    // not fail the list. Their key facts are read when the relation itself is opened.
    private const string TablesSql =
        """
        select l.name, l.type, l.wr, l.strict, m.sql,
               case when l.type in ('virtual', 'view') then 0
                    else (select count(*) from pragma_table_info(l.name) where pk > 0) end,
               case when l.type in ('virtual', 'view') then 0
                    else (select count(*) from pragma_table_info(l.name) where lower(name) = 'rowid') end,
               {stat}
        from pragma_table_list l
        join sqlite_master m on m.name = l.name and m.type = case when l.type = 'view' then 'view' else 'table' end
        where l.schema = 'main'
          and ($q = '' or instr(lower(l.name), lower($q)) > 0)
          and ($exact = '' or l.name = $exact)
        order by l.name collate nocase, l.name
        limit $limit
        """;

    private const string CountsSql =
        """
        select 'tables', count(*)
        from pragma_table_list l
        join sqlite_master m on m.name = l.name and m.type = 'table'
        where l.schema = 'main' and l.type in ('table', 'shadow', 'virtual')
        union all
        select 'views', count(*)
        from pragma_table_list l
        join sqlite_master m on m.name = l.name and m.type = 'view'
        where l.schema = 'main' and l.type = 'view'
        union all
        select 'triggers', count(*) from sqlite_master where type = 'trigger'
        """;

    private const string TriggersSql =
        """
        select name, tbl_name, sql
        from sqlite_master
        where type = 'trigger'
          and ($q = '' or instr(lower(name), lower($q)) > 0)
          and ($table = '' or tbl_name = $table)
          and ($exact = '' or name = $exact)
        order by name collate nocase, name
        limit $limit
        """;

    private const string ColumnsSql =
        """
        select cid, name, type, "notnull", dflt_value, pk, hidden
        from pragma_table_xinfo($table)
        order by cid
        """;

    private const string IndexListSql =
        """
        select name, "unique", origin, partial
        from pragma_index_list($table)
        order by seq
        """;

    private const string IndexKeysSql =
        """
        select name, coll
        from pragma_index_xinfo($index)
        where "key" = 1
        order by seqno
        """;

    private const string SchemaSqlSql = "select sql from sqlite_master where type = $type and name = $name";

    private const string TriggerSqlSql = "select sql from sqlite_master where type = 'trigger' and name = $name and tbl_name = $table";

    private const string ForeignKeysSql =
        """
        select t.name, f.id, f.seq, f."table", f."from", f."to", f.on_update, f.on_delete
        from pragma_table_list t, pragma_foreign_key_list(t.name) f
        where t.schema = 'main'
          and t.type in ('table', 'shadow')
          and t.name not like 'sqlite\_%' escape '\'
        order by t.name collate nocase, f.id, f.seq
        """;

    private const string PrimaryKeySql = "select name from pragma_table_info($table) where pk > 0 order by pk";

    private const string ModulesSql = "select name from pragma_module_list";

    private const string VirtualTablesSql = "select name from pragma_table_list where schema = 'main' and type = 'virtual'";

    private const string StatTableSql = "select count(*) from sqlite_master where type = 'table' and name = 'sqlite_stat1'";

    /// <summary>
    /// What the browser shows as the definition of a key SQLite keeps no text for: <c>PRIMARY KEY ("a", "b")</c>, each column quoted as SQLite quotes an identifier (a double quote
    /// inside a name doubled), so a column called <c>a, b</c> is one column and never two. An expression key is shown as <c>(expression)</c>.
    /// </summary>
    /// <param name="kind"><c>PRIMARY KEY</c> or <c>UNIQUE</c>.</param>
    /// <param name="columns">The key's columns, <see langword="null" /> for an expression.</param>
    internal static string KeyDefinition(string kind, IEnumerable<string?> columns) =>
        kind + " (" + string.Join(", ", columns.Select(static x => x is null ? "(expression)" : "\"" + x.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"")) + ")";

    /// <summary>
    /// The name of the index the browser writes for a table's row id, which SQLite lists no index for: in the namespace SQLite keeps for itself (<c>sqlite_</c>), where no object of the
    /// application can be, so it never shares a name with an index of the table.
    /// </summary>
    /// <param name="table">The table.</param>
    internal static string RowIdIndexName(string table) => "sqlite_studio_pk_" + table;

    /// <summary>The library's version, as <c>sqlite_version()</c> says it.</summary>
    /// <param name="connection">The runner's connection.</param>
    internal static string ReadVersion(SqliteConnection connection) =>
        Convert.ToString(Scalar(connection, VersionSql, []), CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>The relations of <c>main</c>: tables, virtual tables, shadow tables and views, in name order, at most <paramref name="limit" />.</summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="nameFilter">A case-insensitive name substring, or empty.</param>
    /// <param name="exact">An exact name, or empty for every relation.</param>
    /// <param name="limit">How many rows to read.</param>
    internal static List<SqliteTableRow> ReadTables(SqliteConnection connection, string nameFilter, string exact, int limit)
    {
        bool stat = Convert.ToInt64(Scalar(connection, StatTableSql, []), CultureInfo.InvariantCulture) > 0;
        string sql = TablesSql.Replace("{stat}", stat ? StatRowsSql : "null", StringComparison.Ordinal);

        return Read(
            connection,
            sql,
            [("$q", nameFilter), ("$exact", exact), ("$limit", limit)],
            static reader => new SqliteTableRow(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt64(2) != 0,
                reader.GetInt64(3) != 0,
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetInt64(5) > 0,
                reader.GetInt64(6) > 0,
                reader.IsDBNull(7) ? null : reader.GetInt64(7)));
    }

    /// <summary>How many tables, views and triggers the lists would show, by kind; a kind with none is absent.</summary>
    /// <param name="connection">The runner's connection.</param>
    internal static List<(string Kind, int Count)> ReadCounts(SqliteConnection connection) =>
        Read(connection, CountsSql, [], static reader => (reader.GetString(0), (int) reader.GetInt64(1))).Where(static x => x.Item2 > 0).ToList();

    /// <summary>The triggers of <c>main</c>, in name order, at most <paramref name="limit" />.</summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="nameFilter">A case-insensitive name substring, or empty.</param>
    /// <param name="table">One table's, or empty for every trigger.</param>
    /// <param name="exact">An exact name, or empty.</param>
    /// <param name="limit">How many rows to read.</param>
    internal static List<SqliteTriggerRow> ReadTriggers(SqliteConnection connection, string nameFilter, string table, string exact, int limit) =>
        Read(
            connection,
            TriggersSql,
            [("$q", nameFilter), ("$table", table), ("$exact", exact), ("$limit", limit)],
            static reader => new SqliteTriggerRow(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));

    /// <summary>One table's or view's columns, hidden ones included.</summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="table">The table.</param>
    internal static List<SqliteColumnRow> ReadColumns(SqliteConnection connection, string table) =>
        Read(
            connection,
            ColumnsSql,
            [("$table", table)],
            static reader => new SqliteColumnRow(
                (int) reader.GetInt64(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                reader.GetInt64(3) != 0,
                reader.IsDBNull(4) ? null : reader.GetString(4),
                (int) reader.GetInt64(5),
                (int) reader.GetInt64(6)));

    /// <summary>
    /// The collation a column of <paramref name="table" /> is declared with (<c>BINARY</c> when it declares none), as <c>sqlite3_table_column_metadata</c> says it - the one a comparison or a sort on
    /// the column uses, since a bound value has none of its own. <see langword="null" /> when it is unknown: no such column, a view's or virtual table's column the call cannot answer, or a host
    /// library built without <c>SQLITE_ENABLE_COLUMN_METADATA</c>.
    /// </summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="table">The table.</param>
    /// <param name="column">The column.</param>
    internal static string? ReadColumnCollation(SqliteConnection connection, string table, string column)
    {
        try
        {
            int rc = raw.sqlite3_table_column_metadata(connection.Handle, "main", table, column, out _, out string? collation, out _, out _, out _);

            return rc == raw.SQLITE_OK && !string.IsNullOrEmpty(collation) ? collation : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The declared collation of each of <paramref name="columns" /> of <paramref name="table" /> whose collation is known (<see cref="ReadColumnCollation" />), keyed ignoring ASCII case.</summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="table">The table.</param>
    /// <param name="columns">The columns, each read once.</param>
    internal static Dictionary<string, string> ReadColumnCollations(SqliteConnection connection, string table, IEnumerable<string> columns)
    {
        Dictionary<string, string> collations = new(StringComparer.OrdinalIgnoreCase);

        foreach (string column in columns)
        {
            if (!collations.ContainsKey(column) && ReadColumnCollation(connection, table, column) is { } collation)
            {
                collations[column] = collation;
            }
        }

        return collations;
    }

    /// <summary>One table's indexes with their key columns and, when <paramref name="withText" />, for one a person wrote, its text.</summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="table">The table.</param>
    /// <param name="withText">Whether to read the text of each index a person wrote.</param>
    internal static List<SqliteIndexRow> ReadIndexes(SqliteConnection connection, string table, bool withText)
    {
        List<(string Name, bool Unique, string Origin, bool Partial)> listed = Read(
            connection,
            IndexListSql,
            [("$table", table)],
            static reader => (reader.GetString(0), reader.GetInt64(1) != 0, reader.GetString(2), reader.GetInt64(3) != 0));

        List<SqliteIndexRow> indexes = new(listed.Count);

        foreach ((string name, bool unique, string origin, bool partial) in listed)
        {
            List<(string? Column, string Collation)> keyRows = Read(
                connection,
                IndexKeysSql,
                [("$index", name)],
                static reader => (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? string.Empty : reader.GetString(1)));
            List<string?> keys = [.. keyRows.Select(static x => x.Column)];

            // A partial index's text is read whether or not the caller asked for it: its predicate decides whether it serves a foreign key's lookup.
            string? text = origin == "c" && (withText || partial) ? ReadSchemaSql(connection, "index", name) : null;
            IReadOnlyList<string>? notNull = partial && origin == "c" ? Services.Database.SqliteDdl.NotNullPredicateColumns(text) : null;

            indexes.Add(new SqliteIndexRow(name, unique, origin, partial, keys, withText ? text : null, notNull) { KeyCollations = [.. keyRows.Select(static x => x.Collation)] });
        }

        return indexes;
    }

    /// <summary>Every foreign key column of every table of <c>main</c>.</summary>
    /// <param name="connection">The runner's connection.</param>
    internal static List<SqliteForeignKeyRow> ReadForeignKeys(SqliteConnection connection) =>
        Read(
            connection,
            ForeignKeysSql,
            [],
            static reader => new SqliteForeignKeyRow(
                reader.GetString(0),
                (int) reader.GetInt64(1),
                (int) reader.GetInt64(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7)));

    /// <summary>A table's primary key columns, in key order.</summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="table">The table.</param>
    internal static List<string> ReadPrimaryKey(SqliteConnection connection, string table) =>
        Read(connection, PrimaryKeySql, [("$table", table)], static reader => reader.GetString(0));

    /// <summary>The names of the virtual-table modules this library has.</summary>
    /// <param name="connection">The runner's connection.</param>
    internal static HashSet<string> ReadModules(SqliteConnection connection) =>
        new(Read(connection, ModulesSql, [], static reader => reader.GetString(0)), StringComparer.OrdinalIgnoreCase);

    /// <summary>The names of the virtual tables of <c>main</c>: what a shadow table's name is matched against.</summary>
    /// <param name="connection">The runner's connection.</param>
    internal static List<string> ReadVirtualTables(SqliteConnection connection) =>
        Read(connection, VirtualTablesSql, [], static reader => reader.GetString(0));

    /// <summary>The text SQLite kept for the view, table, index or trigger <paramref name="name" />, or <see langword="null" /> when there is none.</summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="type"><c>table</c>, <c>view</c>, <c>index</c> or <c>trigger</c>.</param>
    /// <param name="name">The object's name.</param>
    internal static string? ReadSchemaSql(SqliteConnection connection, string type, string name)
    {
        List<string?> found = Read(
            connection,
            SchemaSqlSql,
            [("$type", type), ("$name", name)],
            static reader => reader.IsDBNull(0) ? null : reader.GetString(0));

        return found.Count == 0 ? null : found[0];
    }

    /// <summary>The text of one trigger on one table, or <see langword="null" /> when there is none.</summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="table">The table.</param>
    /// <param name="name">The trigger.</param>
    internal static string? ReadTriggerSql(SqliteConnection connection, string table, string name)
    {
        List<string?> found = Read(
            connection,
            TriggerSqlSql,
            [("$name", name), ("$table", table)],
            static reader => reader.IsDBNull(0) ? null : reader.GetString(0));

        return found.Count == 0 ? null : found[0];
    }

    private static List<T> Read<T>(SqliteConnection connection, string sql, (string Name, object Value)[] parameters, Func<SqliteDataReader, T> map)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;

        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        using SqliteDataReader reader = command.ExecuteReader();
        List<T> rows = [];

        while (reader.Read())
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    private static object? Scalar(SqliteConnection connection, string sql, (string Name, object Value)[] parameters)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;

        foreach ((string name, object value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command.ExecuteScalar();
    }
}
