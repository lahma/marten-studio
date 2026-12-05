using System.Globalization;

using Microsoft.Data.Sqlite;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>What the overview reads inside the database: the pragmas that describe its storage, the library's version and the count of each kind of object.</summary>
/// <param name="PageSize">The page size in bytes (<c>PRAGMA page_size</c>).</param>
/// <param name="PageCount">The pages in the file (<c>PRAGMA page_count</c>).</param>
/// <param name="FreelistCount">The pages on the freelist (<c>PRAGMA freelist_count</c>): free space the file keeps.</param>
/// <param name="JournalMode">The journal mode, as SQLite says it (<c>wal</c>, <c>delete</c>).</param>
/// <param name="AutoVacuum">The auto-vacuum mode as a word: <c>none</c>, <c>full</c> or <c>incremental</c>.</param>
/// <param name="UserVersion">The application's own schema number (<c>PRAGMA user_version</c>).</param>
/// <param name="SqliteVersion">The version of the SQLite library the application loaded (<c>sqlite_version()</c>).</param>
/// <param name="Tables">The tables the host made (not SQLite's own <c>sqlite_</c> ones).</param>
/// <param name="Views">The views.</param>
/// <param name="Indexes">The indexes the host made (not SQLite's own automatic ones).</param>
/// <param name="Triggers">The triggers.</param>
/// <param name="MainFile">The absolute path of the file SQLite opened for <c>main</c> (<c>PRAGMA database_list</c>), or empty for a memory or temporary database, which has none.</param>
/// <param name="SqliteTables">The tables SQLite keeps for itself (<c>sqlite_sequence</c>, <c>sqlite_stat1</c>): not in <paramref name="Tables" />, and listed by the browser all the same.</param>
internal sealed record SqliteOverviewFacts(
    long PageSize,
    long PageCount,
    long FreelistCount,
    string JournalMode,
    string AutoVacuum,
    long UserVersion,
    string SqliteVersion,
    int Tables,
    int Views,
    int Indexes,
    int Triggers,
    string MainFile,
    int SqliteTables = 0);

/// <summary>
/// The overview's reads (AGENTS.md hard rule 4): a handful of pragmas and one count over <c>sqlite_master</c>, all through the guarded connection
/// (<see cref="SqliteStatementRunner" />) and none of them reading a row of the host's own tables.
/// </summary>
/// <remarks>
/// <b>The catalog table is <c>sqlite_master</c>, never <c>sqlite_schema</c>:</b> the second name needs SQLite 3.33 and the module brings no native SQLite of its own, so the
/// library a host loads may be older (a system <c>libsqlite3</c>); the first works on every version. Every statement of this module's SQL says so.
/// </remarks>
internal static class SqliteOverviewQueries
{
    /// <summary>
    /// Reads the overview's facts on <paramref name="connection" />, which is open and guarded. Synchronous, and everything it reads is materialized before it returns:
    /// the runner disposes the connection when the work ends.
    /// </summary>
    /// <param name="connection">The runner's connection.</param>
    public static SqliteOverviewFacts Read(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        long pageSize = Pragma(connection, "page_size");
        long pageCount = Pragma(connection, "page_count");
        long freelist = Pragma(connection, "freelist_count");
        string journal = Convert.ToString(Scalar(connection, "PRAGMA journal_mode"), CultureInfo.InvariantCulture) ?? string.Empty;
        string autoVacuum = AutoVacuumWord(Pragma(connection, "auto_vacuum"));
        long userVersion = Pragma(connection, "user_version");
        string version = Convert.ToString(Scalar(connection, "SELECT sqlite_version()"), CultureInfo.InvariantCulture) ?? string.Empty;

        int tables = 0, views = 0, indexes = 0, triggers = 0, sqliteTables = 0;

        using (SqliteCommand command = connection.CreateCommand())
        {
            // SQLite's own objects (sqlite_sequence, sqlite_stat1, the automatic indexes of a unique constraint) are not the host's; the underscore is escaped with !, because _ is a wildcard.
            // The tables of SQLite's own are counted apart: the browser lists them, and the overview says how many it leaves out of its count of tables.
            command.CommandText =
                "SELECT type, name LIKE 'sqlite!_%' ESCAPE '!', count(*) FROM sqlite_master WHERE type IN ('table', 'view', 'index', 'trigger') GROUP BY type, name LIKE 'sqlite!_%' ESCAPE '!'";

            using SqliteDataReader reader = command.ExecuteReader();

            while (reader.Read())
            {
                int count = (int) reader.GetInt64(2);
                bool own = reader.GetInt64(1) != 0;

                switch (reader.GetString(0))
                {
                    case "table" when own:
                        sqliteTables = count;
                        break;
                    case "table":
                        tables = count;
                        break;
                    case "view" or "index" or "trigger" when own:
                        break;
                    case "view":
                        views = count;
                        break;
                    case "index":
                        indexes = count;
                        break;
                    case "trigger":
                        triggers = count;
                        break;
                }
            }
        }

        return new SqliteOverviewFacts(pageSize, pageCount, freelist, journal, autoVacuum, userVersion, version, tables, views, indexes, triggers, MainFile(connection), sqliteTables);
    }

    /// <summary>
    /// The file SQLite itself opened for <c>main</c>: its absolute path, whatever the host's <c>Data Source</c> said (a relative path, <c>|DataDirectory|</c>, a <c>file:</c> URI),
    /// or empty for a memory database. The one reader of it: the overview and the Storage page both call it.
    /// </summary>
    /// <param name="connection">The runner's connection.</param>
    internal static string MainFile(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA database_list";

        using SqliteDataReader reader = command.ExecuteReader();

        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), "main", StringComparison.Ordinal))
            {
                return reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
            }
        }

        return string.Empty;
    }

    /// <summary>A setting pragma read with no argument - the one form the guard's allowlist admits for a setting.</summary>
    internal static long Pragma(SqliteConnection connection, string name) =>
        Convert.ToInt64(Scalar(connection, "PRAGMA " + name), CultureInfo.InvariantCulture);

    /// <summary>The auto-vacuum mode <c>PRAGMA auto_vacuum</c> answers, as a word.</summary>
    internal static string AutoVacuumWord(long mode) => mode switch
    {
        0 => "none",
        1 => "full",
        2 => "incremental",
        _ => mode.ToString(CultureInfo.InvariantCulture),
    };

    internal static object? Scalar(SqliteConnection connection, string statement)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = statement;
        return command.ExecuteScalar();
    }
}
