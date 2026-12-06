using Microsoft.Data.Sqlite;

using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>One row of a tenant registry: a tenant, where its file is - which stays inside the module - and whether it is switched off.</summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="ConnectionString">The registry's connection string for the tenant's file: a secret, never shown, logged or audited.</param>
/// <param name="Disabled">Whether the registry has the tenant suspended.</param>
internal sealed record FisherRegistryRow(string TenantId, string ConnectionString, bool Disabled)
{
    /// <summary>Never the connection string.</summary>
    public override string ToString() => "FisherRegistryRow " + TenantId;
}

/// <summary>What a read of a tenant registry found.</summary>
/// <param name="TableExists">Whether the registry file has its tenants table.</param>
/// <param name="Rows">The rows, in tenant order, at most <see cref="FisherRegistryQueries.MaxRows" />.</param>
/// <param name="IsTruncated">Whether the registry holds more rows than were read.</param>
internal sealed record FisherRegistryRead(bool TableExists, IReadOnlyList<FisherRegistryRow> Rows, bool IsTruncated);

/// <summary>
/// The Fisher module's read of a tenant registry (hard rule 4: built here and nowhere else, the identifier quoted through the SQLite module's quoting, the values parameters). The registry is a
/// SQLite file with one table of tenants; the studio reads it on its own guarded read connection (D52) and never through Fisher's own tenant source, whose listing creates the file and the
/// table and writes the seed rows.
/// </summary>
internal static class FisherRegistryQueries
{
    /// <summary>The most registry rows one read returns.</summary>
    internal const int MaxRows = 1000;

    /// <summary>The registry's tenants table, as Fisher names it: <c>fi_tenants</c>, with the logical schema folded into the name as it is for every other table.</summary>
    /// <param name="schemaName">The registry's <c>SchemaName</c>.</param>
    internal static string TableName(string? schemaName) =>
        FisherTenantQueries.IsDefaultSchema(schemaName) ? "fi_tenants" : schemaName + "_fi_tenants";

    /// <summary>The quoted name of the table, or <see langword="null" /> when it cannot be quoted.</summary>
    /// <param name="schemaName">The registry's <c>SchemaName</c>.</param>
    internal static string? QuotedTable(string? schemaName) => SqliteSqlText.Quote(TableName(schemaName));

    /// <summary>
    /// Whether <paramref name="fisherName" />, the name Fisher's registry source reports for its table, is the table this builder reads: the same name, plain or quoted. A registry whose
    /// table is called anything else is not read.
    /// </summary>
    /// <param name="schemaName">The registry's <c>SchemaName</c>.</param>
    /// <param name="fisherName">The name Fisher reports.</param>
    internal static bool IsRegistryTable(string? schemaName, string fisherName) =>
        string.Equals(fisherName, TableName(schemaName), StringComparison.Ordinal) || string.Equals(fisherName, QuotedTable(schemaName), StringComparison.Ordinal);

    /// <summary>Reads the registry's tenants.</summary>
    /// <param name="connection">The studio's guarded connection to the registry file, open.</param>
    /// <param name="schemaName">The registry's <c>SchemaName</c>.</param>
    internal static FisherRegistryRead Read(SqliteConnection connection, string? schemaName)
    {
        ArgumentNullException.ThrowIfNull(connection);

        string? quoted = QuotedTable(schemaName);
        if (quoted is null)
        {
            return new FisherRegistryRead(false, [], false);
        }

        using (SqliteCommand exists = connection.CreateCommand())
        {
            exists.CommandText = "select 1 from sqlite_master where type = 'table' and name = $name";
            exists.Parameters.AddWithValue("$name", TableName(schemaName));

            if (exists.ExecuteScalar() is null)
            {
                return new FisherRegistryRead(false, [], false);
            }
        }

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select tenant_id, connection_string, disabled from " + quoted + " order by tenant_id limit $cap";
        command.Parameters.AddWithValue("$cap", MaxRows + 1);

        List<FisherRegistryRow> rows = [];
        using (SqliteDataReader reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                rows.Add(new FisherRegistryRow(reader.GetString(0), reader.GetString(1), reader.GetInt64(2) != 0));
            }
        }

        bool truncated = rows.Count > MaxRows;
        if (truncated)
        {
            rows.RemoveRange(MaxRows, rows.Count - MaxRows);
        }

        return new FisherRegistryRead(true, rows, truncated);
    }
}
