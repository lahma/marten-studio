using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// The row estimates the relationship graph draws on a document node: <c>sqlite_stat1</c>'s, which only <c>ANALYZE</c> writes (hard rule 4: the statements live here; nothing here reads a row of any table).
/// </summary>
internal static class FisherEstimateQueries
{
    /// <summary>The estimate of a table the file has and <c>ANALYZE</c> never counted.</summary>
    internal const long NeverAnalyzed = -1;

    private const string TablesSql = "select name from sqlite_master where type = 'table'";

    private const string StatTableSql = "select count(*) from sqlite_master where type = 'table' and name = 'sqlite_stat1'";

    private const string StatRowsSql =
        "select tbl, max(cast(substr(stat, 1, instr(stat || ' ', ' ') - 1) as integer)) from sqlite_stat1 group by tbl";

    /// <summary>
    /// The estimate of every table the file has, by name ignoring case: <c>sqlite_stat1</c>'s row count, or <see cref="NeverAnalyzed" /> for a table it has no row for. A table the file does not have
    /// is not in the answer - the caller says "unavailable", never zero.
    /// </summary>
    /// <param name="connection">The studio's guarded connection to the file, open.</param>
    public static IReadOnlyDictionary<string, long> Read(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        Dictionary<string, long> estimates = new(StringComparer.OrdinalIgnoreCase);

        using (SqliteCommand tables = connection.CreateCommand())
        {
            tables.CommandText = TablesSql;
            using SqliteDataReader reader = tables.ExecuteReader();

            while (reader.Read())
            {
                estimates[reader.GetString(0)] = NeverAnalyzed;
            }
        }

        using (SqliteCommand exists = connection.CreateCommand())
        {
            exists.CommandText = StatTableSql;

            if (Convert.ToInt64(exists.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) == 0)
            {
                return estimates;
            }
        }

        using SqliteCommand stats = connection.CreateCommand();
        stats.CommandText = StatRowsSql;
        using SqliteDataReader rows = stats.ExecuteReader();

        while (rows.Read())
        {
            if (!rows.IsDBNull(1) && estimates.ContainsKey(rows.GetString(0)))
            {
                estimates[rows.GetString(0)] = rows.GetInt64(1);
            }
        }

        return estimates;
    }
}
