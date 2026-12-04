using System.Globalization;

using Microsoft.Data.Sqlite;

using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>What the Connection page reads inside the database: the file's own settings, which are stored in it, and what the library says of itself.</summary>
/// <param name="PageSize">The page size in bytes (<c>PRAGMA page_size</c>).</param>
/// <param name="AutoVacuum">The auto-vacuum mode as a word: <c>none</c>, <c>full</c> or <c>incremental</c>.</param>
/// <param name="Encoding">The text encoding the file stores (<c>PRAGMA encoding</c>).</param>
/// <param name="UserVersion">The application's own schema number (<c>PRAGMA user_version</c>).</param>
/// <param name="ApplicationId">The application id the file carries (<c>PRAGMA application_id</c>).</param>
/// <param name="JournalMode">The journal mode, as SQLite says it (<c>wal</c> is a property of the file; the others are each connection's choice).</param>
/// <param name="SqliteVersion">The library's version (<c>sqlite_version()</c>).</param>
/// <param name="SourceId">The library's source id (<c>sqlite_source_id()</c>).</param>
/// <param name="CompileOptions">The library's compile options (<c>PRAGMA compile_options</c>).</param>
internal sealed record SqliteConnectionFacts(
    long PageSize,
    string AutoVacuum,
    string Encoding,
    long UserVersion,
    long ApplicationId,
    string JournalMode,
    string SqliteVersion,
    string SourceId,
    IReadOnlyList<string> CompileOptions);

/// <summary>What the Storage page reads without measuring any table: the pages, and whether the library can measure tables at all.</summary>
/// <param name="PageSize">The page size in bytes.</param>
/// <param name="PageCount">The pages in the file.</param>
/// <param name="FreelistCount">The pages on the freelist.</param>
/// <param name="AutoVacuum">The auto-vacuum mode as a word.</param>
/// <param name="SqliteVersion">The library's version.</param>
/// <param name="HasDbstat">Whether the library was built with the <c>dbstat</c> table (<c>ENABLE_DBSTAT_VTAB</c> among its compile options).</param>
/// <param name="FilePath">The file SQLite itself says <c>main</c> is (<c>PRAGMA database_list</c>: an absolute path, resolved by SQLite, with a URI's escapes decoded), or empty for a memory database.</param>
internal sealed record SqliteStorageFacts(long PageSize, long PageCount, long FreelistCount, string AutoVacuum, string SqliteVersion, bool HasDbstat, string FilePath = "")
{
    /// <summary>The size of the file's pages: what the database file holds, without its journal.</summary>
    public long PageBytes => PageSize * PageCount;

    /// <summary>The bytes of the pages on the freelist.</summary>
    public long FreeBytes => PageSize * FreelistCount;
}

/// <summary>One b-tree <c>dbstat</c> measured: a table or an index, and the bytes of all its pages.</summary>
/// <param name="Name">The b-tree's name, as <c>dbstat</c> says it.</param>
/// <param name="Bytes">The bytes of its pages.</param>
internal sealed record SqliteBTreeSize(string Name, long Bytes);

/// <summary>One table or index of <c>sqlite_schema</c>.</summary>
/// <param name="Type"><c>table</c> or <c>index</c>.</param>
/// <param name="Name">The object's name.</param>
/// <param name="TableName">The table it belongs to (<c>tbl_name</c>): its own name for a table.</param>
internal sealed record SqliteSchemaObject(string Type, string Name, string TableName);

/// <summary>What one table-sizing read answered: each b-tree's bytes, the objects that name them and the kind of each table, all materialized.</summary>
/// <param name="BTrees">The b-trees <c>dbstat</c> measured.</param>
/// <param name="Objects">The tables and indexes of <c>sqlite_schema</c>.</param>
/// <param name="TableKinds">Each table's kind by name (<c>table</c>, <c>virtual</c>, <c>shadow</c>, <c>view</c>) when the library says them (3.37 and later), else empty.</param>
internal sealed record SqliteTableSizeFacts(IReadOnlyList<SqliteBTreeSize> BTrees, IReadOnlyList<SqliteSchemaObject> Objects, IReadOnlyDictionary<string, string> TableKinds);

/// <summary>
/// The Connection and Storage pages' reads (AGENTS.md hard rule 4): pragmas that describe the file, the library's own functions, and - only when a visitor asks to measure the tables,
/// and only where the library has it - the <c>dbstat</c> table. All of them through the guarded connection (<see cref="SqliteStatementRunner" />), and none of them reads a row of the host's
/// own tables.
/// </summary>
internal static class SqlitePageQueries
{
    /// <summary>The compile option that says the library has the <c>dbstat</c> table.</summary>
    internal const string DbstatCompileOption = "ENABLE_DBSTAT_VTAB";

    /// <summary>The first release whose <c>dbstat</c> can aggregate a b-tree in one row (<c>aggregate = TRUE</c>).</summary>
    internal static readonly Version DbstatAggregateSince = new(3, 31, 0);

    /// <summary>The first release that has <c>pragma_table_list</c>, which says which tables are shadow tables.</summary>
    internal static readonly Version TableListSince = new(3, 37, 0);

    /// <summary>Reads the Connection page's facts on <paramref name="connection" />, which is open and guarded. Everything is materialized before it returns.</summary>
    /// <param name="connection">The runner's connection.</param>
    public static SqliteConnectionFacts ReadConnectionFacts(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        long pageSize = SqliteOverviewQueries.Pragma(connection, "page_size");
        string autoVacuum = SqliteOverviewQueries.AutoVacuumWord(SqliteOverviewQueries.Pragma(connection, "auto_vacuum"));
        string encoding = Text(SqliteOverviewQueries.Scalar(connection, "PRAGMA encoding"));
        long userVersion = SqliteOverviewQueries.Pragma(connection, "user_version");
        long applicationId = SqliteOverviewQueries.Pragma(connection, "application_id");
        string journal = Text(SqliteOverviewQueries.Scalar(connection, "PRAGMA journal_mode"));
        string version = Text(SqliteOverviewQueries.Scalar(connection, "SELECT sqlite_version()"));
        string sourceId = Text(SqliteOverviewQueries.Scalar(connection, "SELECT sqlite_source_id()"));

        return new SqliteConnectionFacts(pageSize, autoVacuum, encoding, userVersion, applicationId, journal, version, sourceId, CompileOptions(connection));
    }

    /// <summary>Reads the Storage page's facts on <paramref name="connection" />, which is open and guarded. Everything is materialized before it returns.</summary>
    /// <param name="connection">The runner's connection.</param>
    public static SqliteStorageFacts ReadStorageFacts(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        long pageSize = SqliteOverviewQueries.Pragma(connection, "page_size");
        long pageCount = SqliteOverviewQueries.Pragma(connection, "page_count");
        long freelist = SqliteOverviewQueries.Pragma(connection, "freelist_count");
        string autoVacuum = SqliteOverviewQueries.AutoVacuumWord(SqliteOverviewQueries.Pragma(connection, "auto_vacuum"));
        string version = Text(SqliteOverviewQueries.Scalar(connection, "SELECT sqlite_version()"));
        bool dbstat = CompileOptions(connection).Any(static option => string.Equals(option, DbstatCompileOption, StringComparison.OrdinalIgnoreCase));

        return new SqliteStorageFacts(pageSize, pageCount, freelist, autoVacuum, version, dbstat, MainFile(connection));
    }

    /// <summary>
    /// Measures every b-tree with <c>dbstat</c>, which reads every page of the file: it runs only when a visitor asks, inside the budget of the runner that calls it. One aggregating
    /// statement (3.31 and later), else the per-page form summed in SQL; then the objects that name the b-trees, and the kind of each table where the library says it.
    /// </summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="sqliteVersion">The library's version, as <c>sqlite_version()</c> says it.</param>
    public static SqliteTableSizeFacts ReadTableSizes(SqliteConnection connection, string sqliteVersion)
    {
        ArgumentNullException.ThrowIfNull(connection);

        bool aggregates = SqliteLibrary.TryParseVersion(sqliteVersion, out Version? parsed) && parsed >= DbstatAggregateSince;
        List<SqliteBTreeSize> btrees = [];

        using (SqliteCommand command = connection.CreateCommand())
        {
            // aggregate is a hidden column of dbstat: TRUE makes it answer one row per b-tree, with the bytes of all its pages in pgsize. Before 3.31 the same sum is made here.
            command.CommandText = aggregates
                ? "SELECT name, pgsize FROM dbstat WHERE aggregate = TRUE"
                : "SELECT name, sum(pgsize) FROM dbstat GROUP BY name";

            using SqliteDataReader reader = command.ExecuteReader();

            while (reader.Read())
            {
                btrees.Add(new SqliteBTreeSize(reader.GetString(0), reader.GetInt64(1)));
            }
        }

        return new SqliteTableSizeFacts(btrees, ReadSchemaObjects(connection), ReadTableKinds(connection, sqliteVersion));
    }

    /// <summary>The tables and indexes of <c>sqlite_master</c> (the name every SQLite has; <c>sqlite_schema</c> is its alias from 3.33): an index belongs to the table its <c>tbl_name</c> names, which is how an index is folded into its table.</summary>
    /// <param name="connection">The runner's connection.</param>
    internal static List<SqliteSchemaObject> ReadSchemaObjects(SqliteConnection connection)
    {
        List<SqliteSchemaObject> objects = [];

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT type, name, tbl_name FROM sqlite_master WHERE type IN ('table', 'index')";

        using SqliteDataReader reader = command.ExecuteReader();

        while (reader.Read())
        {
            objects.Add(new SqliteSchemaObject(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }

        return objects;
    }

    /// <summary>The kind of each table of <c>main</c> (<c>table</c>, <c>virtual</c>, <c>shadow</c>, <c>view</c>) where the library says it (3.37 and later), else nothing.</summary>
    /// <param name="connection">The runner's connection.</param>
    /// <param name="sqliteVersion">The library's version, as <c>sqlite_version()</c> says it.</param>
    internal static Dictionary<string, string> ReadTableKinds(SqliteConnection connection, string sqliteVersion)
    {
        Dictionary<string, string> kinds = new(StringComparer.OrdinalIgnoreCase);

        if (!SqliteLibrary.TryParseVersion(sqliteVersion, out Version? version) || version < TableListSince)
        {
            return kinds;
        }

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT name, type FROM pragma_table_list WHERE schema = 'main'";

        using SqliteDataReader reader = command.ExecuteReader();

        while (reader.Read())
        {
            kinds[reader.GetString(0)] = reader.GetString(1);
        }

        return kinds;
    }

    /// <summary>
    /// The file SQLite reports for <c>main</c>: <c>PRAGMA database_list</c> answers <c>seq</c>, <c>name</c> and <c>file</c>, and the file is an absolute path SQLite resolved itself (the
    /// host's <c>Data Source</c> may be relative to a directory the studio does not share, or a URI with escapes), empty for a memory database.
    /// </summary>
    private static string MainFile(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA database_list";

        using SqliteDataReader reader = command.ExecuteReader();

        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), "main", StringComparison.OrdinalIgnoreCase))
            {
                return reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
            }
        }

        return string.Empty;
    }

    private static List<string> CompileOptions(SqliteConnection connection)
    {
        List<string> options = [];

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA compile_options";

        using SqliteDataReader reader = command.ExecuteReader();

        while (reader.Read())
        {
            options.Add(reader.GetString(0));
        }

        return options;
    }

    private static string Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
}
