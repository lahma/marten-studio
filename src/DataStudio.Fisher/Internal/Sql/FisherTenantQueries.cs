using System.Text;

using Microsoft.Data.Sqlite;

using DataStudio.Database.Services;
using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// The Fisher module's tenant discovery for conjoined tenancy, where a tenant is a value of a column and not a file (hard rule 4: the statements are built here and nowhere else,
/// identifiers are quoted through the SQLite module's quoting, and every value is a parameter). Two reads on the studio's guarded read connection (D52): which tables of the file carry a
/// <c>tenant_id</c> column - the column set is read from the file, never guessed - and one bounded <c>select distinct</c> over them.
/// </summary>
internal static class FisherTenantQueries
{
    /// <summary>How many tenanted tables the read of tenant ids goes through before it gives up on being exhaustive: the event store's first, then the document tables in name order.</summary>
    internal const int MaxTenantedTables = TenantList.MaxTenantedTablesRead;

    /// <summary>The prefix Fisher gives every table of one logical schema: <c>fi_</c> for the default schema, <c>&lt;schema&gt;_fi_</c> for another.</summary>
    /// <param name="schemaName">The store's <c>DatabaseSchemaName</c>.</param>
    internal static string PrefixFor(string? schemaName) =>
        IsDefaultSchema(schemaName) ? "fi_" : schemaName + "_fi_";

    /// <summary>The name of the event store's streams table of one logical schema.</summary>
    internal static string StreamsTable(string? schemaName) => PrefixFor(schemaName) + "streams";

    /// <summary>Whether Fisher's table naming calls this the default schema: blank, or <c>main</c>.</summary>
    internal static bool IsDefaultSchema(string? schemaName) =>
        string.IsNullOrWhiteSpace(schemaName) || schemaName.Equals("main", StringComparison.OrdinalIgnoreCase);

    /// <summary>The <c>like</c> pattern, with <c>\</c> as the escape, that matches the document tables of one logical schema.</summary>
    internal static string DocumentTablePattern(string? schemaName) => EscapeLike(PrefixFor(schemaName)) + "doc\\_%";

    /// <summary>The tables a read of tenant ids goes through, and whether the file has more than it reads.</summary>
    /// <param name="Names">At most <see cref="MaxTenantedTables" /> tables, the streams table first.</param>
    /// <param name="IsTruncated">Whether the file has more tenanted tables than <paramref name="Names" /> holds, so that a tenant whose rows sit only in those is not among the ones found.</param>
    internal sealed record TenantedTableList(IReadOnlyList<string> Names, bool IsTruncated);

    /// <summary>
    /// The tables of the file that can hold tenant ids: the streams table and the document tables, each only when the file says it has a <c>tenant_id</c> column. Streams first, then
    /// by name; one more than <see cref="MaxTenantedTables" /> is read, so that a file with more is known to have more.
    /// </summary>
    /// <param name="connection">The studio's guarded connection to the file, open.</param>
    /// <param name="schemaName">The store's <c>DatabaseSchemaName</c>.</param>
    internal static TenantedTableList TenantedTables(SqliteConnection connection, string? schemaName)
    {
        ArgumentNullException.ThrowIfNull(connection);

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            """
            select m.name
            from sqlite_master m
            where m.type = 'table'
              and (m.name = $streams or m.name like $documents escape '\')
              and exists (select 1 from pragma_table_xinfo(m.name) c where c.name = 'tenant_id')
            order by case when m.name = $streams then 0 else 1 end, m.name
            limit $limit
            """;
        command.Parameters.AddWithValue("$streams", StreamsTable(schemaName));
        command.Parameters.AddWithValue("$documents", DocumentTablePattern(schemaName));
        command.Parameters.AddWithValue("$limit", MaxTenantedTables + 1);

        List<string> tables = [];
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            tables.Add(reader.GetString(0));
        }

        bool truncated = tables.Count > MaxTenantedTables;
        if (truncated)
        {
            tables.RemoveRange(MaxTenantedTables, tables.Count - MaxTenantedTables);
        }

        return new TenantedTableList(tables, truncated);
    }

    /// <summary>
    /// The statement: each table contributes at most <c>$cap</c> distinct ids of its own, so the union cannot carry more than the number of tables times that however large the tables
    /// are, and the whole is capped again on the way out - "more than the tenants the caller lists" is answerable without counting. The one value, the cap, is the parameter <c>$cap</c>.
    /// </summary>
    /// <param name="tables">Each tenanted table, as the file names it.</param>
    /// <returns>The statement, or <see langword="null" /> when none of the names can be quoted.</returns>
    internal static string? DistinctTenantIds(IReadOnlyList<string> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);

        StringBuilder branches = new();
        foreach (string table in tables)
        {
            if (SqliteSqlText.Quote(table) is not { } quoted)
            {
                continue;
            }

            if (branches.Length > 0)
            {
                branches.Append(" union ");
            }

            branches.Append("select tenant_id from (select distinct tenant_id from ").Append(quoted).Append(" order by tenant_id limit $cap)");
        }

        return branches.Length == 0
            ? null
            : "select tenant_id from (" + branches + ") where tenant_id is not null order by tenant_id limit $cap";
    }

    /// <summary>
    /// The tenants of the file by its tenant columns, capped at <see cref="TenantList.MaxListedTenants" />, or <see cref="TenantList.Unavailable" /> when the file has no tenanted table.
    /// The list is <em>truncated</em> - and the selector becomes a free-text box - when the file has more tenants than that, or more tenanted tables than <see cref="MaxTenantedTables" />:
    /// a tenant whose rows sit only in the tables not read is then not refused as unknown.
    /// </summary>
    /// <param name="connection">The studio's guarded connection to the file, open.</param>
    /// <param name="schemaName">The store's <c>DatabaseSchemaName</c>.</param>
    internal static TenantList Discover(SqliteConnection connection, string? schemaName)
    {
        ArgumentNullException.ThrowIfNull(connection);

        TenantedTableList tables = TenantedTables(connection, schemaName);

        if (DistinctTenantIds(tables.Names) is not { } statement)
        {
            return TenantList.Unavailable;
        }

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = statement;
        command.Parameters.AddWithValue("$cap", TenantList.MaxListedTenants + 1);

        List<string> ids = [];
        using (SqliteDataReader reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                ids.Add(reader.GetString(0));
            }
        }

        bool truncated = ids.Count > TenantList.MaxListedTenants;
        if (truncated)
        {
            ids.RemoveRange(TenantList.MaxListedTenants, ids.Count - TenantList.MaxListedTenants);
        }

        return new TenantList(ids, truncated || tables.IsTruncated, TenantListSource.Queried);
    }

    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
