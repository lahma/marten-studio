using System.Text;

using DataStudio.Postgres.Internal.Sql;

using Npgsql;

using NpgsqlTypes;

namespace DataStudio.Marten.Internal.Sql;

/// <summary>
/// The statements that read <c>mt_parked_identities</c>, Marten 10's list of the identities an async projection parked after an event failed for them (marten#6003).
/// </summary>
/// <remarks>
/// <para>
/// <b>Reads only, and never Marten.</b> Marten's own <c>FetchParkedIdentitiesAsync</c> goes through the database's storage, which creates or migrates under its <c>AutoCreate</c>
/// (hard rule 14), so the studio asks the catalog whether the table exists (<see cref="BuildTableProbe" />) and reads it with its own statements: the event store's schema is
/// quoted through <see cref="SqlIdentifier" />, the table and its columns are Marten's own constants, and every value - a projection, a shard key, a tenant, a limit, an offset - is a
/// parameter. Every statement is built fresh, because an <see cref="NpgsqlParameter" /> belongs to one command.
/// </para>
/// <para>
/// <b>Counted from the list, never from <c>mt_event_progression.parked_count</c>.</b> That column is store-wide, so it would tell a tenant-pinned visitor how many identities
/// other tenants have parked. A pinned scope adds <c>tenant_id = @tenant</c> to the counts and to the list.
/// </para>
/// <para>
/// <b>Only a projection's current version is counted and listed</b> (the version the store registers for it, <c>projection_version</c>): an older version's rows stay in the table until Marten
/// ejects that version, and they are not this projection's. The counts take the registered names and versions as two parameter arrays and join them; the list takes one name and its version.
/// </para>
/// <para>
/// <b>Exception text is bounded in the statement</b> (<see cref="ParkedIdentityLimits.TextLength" /> characters), so a runaway message is never read in full.
/// </para>
/// </remarks>
internal static class ParkedIdentityQueries
{
    /// <summary>The table Marten 10 keeps parked identities in, in the event store's schema.</summary>
    public const string Table = "mt_parked_identities";

    /// <summary>The most projection, shard and tenant groups one count read returns; the statement asks for one more, so that hitting the cap is known and said (<see cref="ParkedCounts.Truncated" />).</summary>
    public const int MaxGroups = 2_000;

    /// <summary>The columns of the list, in the order <see cref="ReadRow" /> reads them.</summary>
    private const string ListColumns =
        "p.projection_name, p.projection_version, p.shard_key, p.tenant_id, p.identity, p.identity_type, p.first_failing_seq, p.resume_after, "
        + "p.failure_category, p.exception_type, pg_catalog.left(p.exception_message, @text_length), p.event_type, p.event_id, p.failing_stream, "
        + "p.parked_at, p.replay_attempts, p.last_attempt_at, pg_catalog.left(p.last_attempt_error, @text_length), p.requested_action, p.requested_at";

    /// <summary>
    /// Whether the table is in the event store's schema, asked of the catalog alone: <c>pg_class</c> and <c>pg_namespace</c>, which lock nothing and create nothing.
    /// </summary>
    /// <param name="schema">The event store's schema.</param>
    /// <param name="commandTimeout">A bound on the read.</param>
    public static NpgsqlCommand BuildTableProbe(string schema, TimeSpan? commandTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        return Build(
            TableProbeSql,
            commandTimeout,
            Text("schema", schema),
            Text("table", Table));
    }

    /// <summary>The probe's statement as a constant: no identifier or value is ever interpolated into it.</summary>
    internal const string TableProbeSql =
        """
        select exists (
            select 1
            from pg_catalog.pg_class c
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            where n.nspname = @schema and c.relname = @table and c.relkind in ('r', 'p')
        )
        """;

    /// <summary>
    /// The parked identities of the scope, counted per projection, shard and tenant, with when the oldest was parked - for each registered projection's current version only.
    /// </summary>
    /// <param name="schema">The event store's schema.</param>
    /// <param name="tenantId">The tenant a pinned scope is narrowed to, or <see langword="null" /> for every tenant.</param>
    /// <param name="current">Each registered projection's name and the version the store registers it at.</param>
    /// <param name="commandTimeout">A bound on the read.</param>
    public static NpgsqlCommand BuildCounts(string schema, string? tenantId, IReadOnlyList<(string Name, int Version)> current, TimeSpan? commandTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        ArgumentNullException.ThrowIfNull(current);

        List<NpgsqlParameter> parameters = [Integer("limit", MaxGroups + 1), .. CurrentVersions(current)];
        StringBuilder sql = new();

        sql.Append("select p.projection_name, p.shard_key, p.tenant_id, pg_catalog.count(*), pg_catalog.min(p.parked_at)\n")
            .Append("from ").Append(SqlIdentifier.Qualify(schema, Table)).Append(" p\n")
            .Append("join rows from (pg_catalog.unnest(@names), pg_catalog.unnest(@versions)) as v(projection, vers) on v.projection = p.projection_name and v.vers = p.projection_version\n");

        if (tenantId is not null)
        {
            sql.Append("where p.tenant_id = @tenant\n");
            parameters.Add(Text("tenant", tenantId));
        }

        sql.Append("group by p.projection_name, p.shard_key, p.tenant_id\n")
            .Append("order by p.projection_name, p.shard_key, p.tenant_id\n")
            .Append("limit @limit");

        return Build(sql.ToString(), commandTimeout, [.. parameters]);
    }

    /// <summary>
    /// The registered names and versions, as the two parameters <see cref="BuildCounts" /> and D11's statement join on. Shared so that the two read the same list the same way.
    /// </summary>
    /// <param name="current">Each registered projection's name and version.</param>
    public static IEnumerable<NpgsqlParameter> CurrentVersions(IReadOnlyList<(string Name, int Version)> current)
    {
        ArgumentNullException.ThrowIfNull(current);

        yield return new NpgsqlParameter("names", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = current.Select(static x => x.Name).ToArray() };
        yield return new NpgsqlParameter("versions", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = current.Select(static x => x.Version).ToArray() };
    }

    /// <summary>One page of the parked identities of a projection, newest first, with one row more than the page so that "is there another page" needs no count.</summary>
    /// <param name="schema">The event store's schema.</param>
    /// <param name="query">The projection, the shard and the page; the page size is clamped to 1..<see cref="ParkedIdentityLimits.MaxPageSize" />.</param>
    /// <param name="tenantId">The tenant a pinned scope is narrowed to, or <see langword="null" /> for every tenant.</param>
    /// <param name="version">The version the store registers the projection at: only that version's rows are listed.</param>
    /// <param name="commandTimeout">A bound on the read.</param>
    public static NpgsqlCommand BuildPage(string schema, ParkedIdentityQuery query, string? tenantId, int version, TimeSpan? commandTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        ArgumentNullException.ThrowIfNull(query);

        int pageSize = Math.Clamp(query.PageSize, 1, ParkedIdentityLimits.MaxPageSize);

        List<NpgsqlParameter> parameters =
        [
            Integer("text_length", ParkedIdentityLimits.TextLength),
            Text("projection", query.ProjectionName),
            Integer("limit", pageSize + 1),
            Integer("offset", Math.Max(0, query.Offset)),
            Integer("version", version),
        ];

        StringBuilder sql = new();

        sql.Append("select ").Append(ListColumns).Append('\n')
            .Append("from ").Append(SqlIdentifier.Qualify(schema, Table)).Append(" p\n")
            .Append("where p.projection_name = @projection and p.projection_version = @version\n");

        AppendFilters(sql, parameters, query.ShardKey, tenantId);

        sql.Append("order by p.parked_at desc, p.identity\n")
            .Append("limit @limit offset @offset");

        return Build(sql.ToString(), commandTimeout, [.. parameters]);
    }

    /// <summary>
    /// How many identities the list holds in all, for the one place that needs it: a page that asked for a place at or beyond the end, which links back to the last page.
    /// </summary>
    /// <param name="schema">The event store's schema.</param>
    /// <param name="query">The projection and shard.</param>
    /// <param name="tenantId">The tenant a pinned scope is narrowed to, or <see langword="null" /> for every tenant.</param>
    /// <param name="version">The version the store registers the projection at.</param>
    /// <param name="commandTimeout">A bound on the read.</param>
    public static NpgsqlCommand BuildListCount(string schema, ParkedIdentityQuery query, string? tenantId, int version, TimeSpan? commandTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        ArgumentNullException.ThrowIfNull(query);

        List<NpgsqlParameter> parameters = [Text("projection", query.ProjectionName), Integer("version", version)];
        StringBuilder sql = new();

        sql.Append("select pg_catalog.count(*)\n")
            .Append("from ").Append(SqlIdentifier.Qualify(schema, Table)).Append(" p\n")
            .Append("where p.projection_name = @projection and p.projection_version = @version\n");

        AppendFilters(sql, parameters, query.ShardKey, tenantId);

        return Build(sql.ToString().TrimEnd(), commandTimeout, [.. parameters]);
    }

    private static void AppendFilters(StringBuilder sql, List<NpgsqlParameter> parameters, string? shardKey, string? tenantId)
    {
        if (shardKey is { Length: > 0 } shard)
        {
            sql.Append("  and p.shard_key = @shard\n");
            parameters.Add(Text("shard", shard));
        }

        if (tenantId is not null)
        {
            sql.Append("  and p.tenant_id = @tenant\n");
            parameters.Add(Text("tenant", tenantId));
        }
    }

    /// <summary>Reads one row of <see cref="BuildPage" />.</summary>
    /// <param name="reader">A reader positioned on a row.</param>
    public static ParkedIdentityRow ReadRow(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return new ParkedIdentityRow(
            reader.GetString(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            reader.GetInt64(6),
            reader.GetInt64(7),
            reader.GetString(8),
            NullableText(reader, 9),
            NullableText(reader, 10),
            NullableText(reader, 11),
            reader.IsDBNull(12) ? null : reader.GetGuid(12),
            NullableText(reader, 13),
            reader.GetFieldValue<DateTimeOffset>(14),
            reader.GetInt32(15),
            reader.IsDBNull(16) ? null : reader.GetFieldValue<DateTimeOffset>(16),
            NullableText(reader, 17),
            NullableText(reader, 18),
            reader.IsDBNull(19) ? null : reader.GetFieldValue<DateTimeOffset>(19));
    }

    /// <summary>Reads one row of <see cref="BuildCounts" />.</summary>
    /// <param name="reader">A reader positioned on a row.</param>
    public static ParkedCount ReadCount(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return new ParkedCount(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt64(3),
            reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4),
            reader.GetString(2));
    }

    private static string? NullableText(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static NpgsqlParameter Text(string name, string value) => new(name, NpgsqlDbType.Text) { Value = value };

    private static NpgsqlParameter Integer(string name, int value) => new(name, NpgsqlDbType.Integer) { Value = value };

    private static NpgsqlCommand Build(string sql, TimeSpan? commandTimeout, params NpgsqlParameter[] parameters)
    {
        var command = new NpgsqlCommand(sql);

        try
        {
            foreach (NpgsqlParameter parameter in parameters)
            {
                command.Parameters.Add(parameter);
            }

            if (commandTimeout is { } timeout)
            {
                command.CommandTimeout = Math.Max((int) Math.Ceiling(timeout.TotalSeconds), 1);
            }

            return command;
        }
        catch
        {
            command.Dispose();
            throw;
        }
    }
}
