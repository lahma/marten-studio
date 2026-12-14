using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Marten.Internal.Sql;

/// <summary>
/// Builds tenant discovery's last tier: one bounded read of <c>tenant_id</c> over every tenanted table of a store, de-duplicated by the
/// database (hard rule 4 - the statement is built here and nowhere else; the tables' names are quoted through
/// <see cref="SqlIdentifier" />, and the one value in it is a constant the builder owns).
/// </summary>
internal static class TenantIdQueries
{
    /// <summary>
    /// The statement: each table contributes at most <paramref name="limit" /> + 1 distinct ids of its own, so the union cannot carry
    /// more than the number of tables times that however large the tables are, and the whole is capped again on the way out - "more
    /// than <paramref name="limit" />" is answerable without counting.
    /// </summary>
    /// <param name="tables">Each tenanted table, as its schema and name.</param>
    /// <param name="limit">The most tenants the caller lists.</param>
    public static string DistinctTenantIds(IReadOnlyList<(string Schema, string Table)> tables, int limit)
    {
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentOutOfRangeException.ThrowIfLessThan(tables.Count, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        string cap = (limit + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        string branches = string.Join(
            " union ",
            tables.Select(table => $"(select distinct tenant_id from {SqlIdentifier.Qualify(table.Schema, table.Table)} order by tenant_id limit {cap})"));

        return $"select tenant_id from ({branches}) as tenants where tenant_id is not null order by tenant_id limit {cap}";
    }

    /// <summary>The name of the first array parameter of <see cref="ExistingTables" />: the schemas, side by side with <see cref="TablesParameter" />.</summary>
    public const string SchemasParameter = "schemas";

    /// <summary>The name of the second array parameter of <see cref="ExistingTables" />: the table names.</summary>
    public const string TablesParameter = "tables";

    /// <summary>
    /// Which of the candidate tables exist, in one read of the catalog, before the union is built over them (#215): under <c>AutoCreate</c> a
    /// table exists only after its first use, and one missing relation fails the whole union (42P01). The candidates are matched as
    /// (schema, table) pairs - the two arrays are unnested side by side, never crossed - and only ordinary and partitioned tables count.
    /// Not <c>to_regclass</c>, which raises 42501 for a schema the role has no USAGE on; <c>pg_class</c> names it all the same.
    /// </summary>
    /// <param name="candidates">Each tenanted table the options name, as its schema and name, exactly as Marten spells them.</param>
    /// <returns>The statement, which returns <c>(schema_name, table_name)</c> for each pair that exists, and the two parameters' values.</returns>
    public static ExistingTablesQuery ExistingTables(IReadOnlyList<(string Schema, string Table)> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentOutOfRangeException.ThrowIfLessThan(candidates.Count, 1);

        const string sql =
            "select n.nspname, c.relname\n"
            + "from pg_catalog.pg_class c\n"
            + "join pg_catalog.pg_namespace n on n.oid = c.relnamespace\n"
            + "join rows from (pg_catalog.unnest(@schemas), pg_catalog.unnest(@tables)) as t(schema_name, table_name) on t.schema_name = n.nspname and t.table_name = c.relname\n"
            + "where c.relkind in ('r', 'p')";

        return new ExistingTablesQuery(sql, [.. candidates.Select(static x => x.Schema)], [.. candidates.Select(static x => x.Table)]);
    }
}

/// <summary>The catalog read that says which tenanted tables exist, with the values of its two array parameters.</summary>
/// <param name="Sql">The statement, over <c>@schemas</c> and <c>@tables</c>.</param>
/// <param name="Schemas">The schemas, one per candidate.</param>
/// <param name="Tables">The table names, in the order of <paramref name="Schemas" />.</param>
internal sealed record ExistingTablesQuery(string Sql, string[] Schemas, string[] Tables);
