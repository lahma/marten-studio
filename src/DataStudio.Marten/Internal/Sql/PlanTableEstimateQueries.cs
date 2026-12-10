using Npgsql;

using NpgsqlTypes;

using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Marten.Internal.Sql;

/// <summary>A document table's row estimate: <c>pg_class.reltuples</c>, <see langword="null" /> where the table was never analyzed or is not listed.</summary>
/// <param name="Schema">The table's schema, as asked.</param>
/// <param name="Table">The table's name, as asked.</param>
/// <param name="Rows">The estimate, or <see langword="null" />.</param>
internal sealed record MartenTableEstimate(string Schema, string Table, double? Rows);

/// <summary>
/// The one read P26 makes for a plain plan the studio planned itself (D32): the row estimate, <c>reltuples</c>, of the document tables
/// the plan's sequential scans name. A join of <c>pg_namespace</c> and <c>pg_class</c> on the names - the catalog, which needs no grant on
/// the tables and takes no lock on them (it never resolves a name to a relation, as <c>'schema.table'::regclass</c> would, which would wait
/// behind an <c>ACCESS EXCLUSIVE</c> lock). The names are two <c>text[]</c> parameters, never part of the statement.
/// </summary>
internal static class PlanTableEstimateQueries
{
    /// <summary>The bound on the read, in seconds.</summary>
    public const int CommandTimeoutSeconds = 5;

    /// <summary>The most tables one read asks about.</summary>
    public const int MaxTables = 50;

    /// <summary>The statement: the ordinality and the estimate of each listed table, in input order.</summary>
    internal const string Sql =
        """
        select t.ord::pg_catalog.int4,
               c.reltuples::pg_catalog.float8
        from rows from (pg_catalog.unnest(@schemas::pg_catalog.text[]), pg_catalog.unnest(@names::pg_catalog.text[])) with ordinality as t(sch, nam, ord)
        join pg_catalog.pg_namespace n on n.nspname = t.sch::pg_catalog.name
        join pg_catalog.pg_class c on c.relnamespace = n.oid and c.relname = t.nam::pg_catalog.name and c.relkind = 'r'
        order by t.ord
        """;

    /// <summary>
    /// One estimate for each of <paramref name="tables" />, in order, with <see cref="MartenTableEstimate.Rows" /> <see langword="null" /> for
    /// a table the catalog does not list or that was never analyzed (<c>reltuples</c> below 0). At most <see cref="MaxTables" /> are read;
    /// an empty list opens nothing.
    /// </summary>
    /// <param name="connection">A connection, open or not (it is opened when it is not).</param>
    /// <param name="tables">The schema and name of each table.</param>
    /// <param name="cancellationToken">The usual.</param>
    public static async Task<IReadOnlyList<MartenTableEstimate>> ReadAsync(
        NpgsqlConnection connection,
        IReadOnlyList<(string Schema, string Table)> tables,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(tables);

        if (tables.Count == 0)
        {
            return [];
        }

        (string Schema, string Table)[] asked = [.. tables.Take(MaxTables)];
        double?[] rows = new double?[asked.Length];

        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenStudioAsync(cancellationToken).ConfigureAwait(false);
        }

        await using NpgsqlCommand command = new(Sql, connection) { CommandTimeout = CommandTimeoutSeconds };
        command.Parameters.Add(new NpgsqlParameter("schemas", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = asked.Select(static x => x.Schema).ToArray() });
        command.Parameters.Add(new NpgsqlParameter("names", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = asked.Select(static x => x.Table).ToArray() });

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            int index = reader.GetInt32(0) - 1;
            double estimate = reader.GetDouble(1);

            if (index >= 0 && index < rows.Length && estimate >= 0)
            {
                rows[index] = estimate;
            }
        }

        return [.. asked.Select((x, i) => new MartenTableEstimate(x.Schema, x.Table, rows[i]))];
    }
}
