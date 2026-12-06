using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// The statements that read <c>fi_parked_identities</c>, Fisher's list of the identities an async projection parked after an event failed for them (fisher#652), on the SQLite module's guarded
/// read-only connection (D52, D54).
/// </summary>
/// <remarks>
/// <para>
/// <b>Reads only, and never Fisher.</b> Fisher's own <c>FetchParkedIdentitiesAsync</c> opens a connection of its own, so the studio reads the table with statements of its own: the table's name
/// comes from <see cref="FisherSchema.ParkedIdentities" />, every column is Fisher's own constant, and every value - a projection, a version, a shard key, a tenant, a limit, an offset - is a
/// parameter. A table the file does not have, or one missing a key column, is never named: the builders answer <see langword="null" /> and the service says "not created" (the probe is the
/// file's own catalog, <c>sqlite_master</c>, read by <see cref="FisherSchema.ActualColumnsStatement" /> before any builder runs).
/// </para>
/// <para>
/// <b>Counted from the list, never from <c>fi_event_progression.parked_count</c>.</b> That column is store-wide, so it would tell a tenant-pinned visitor how many identities other tenants have
/// parked. A pinned scope adds <c>tenant_id = $tenant</c> to the counts and to the list, wherever the service has shown that the column names the tenant.
/// </para>
/// <para>
/// <b>Only a projection's current version is counted and listed</b> (the version the store registers for it, <c>projection_version</c>): an older version's rows stay in the table until Fisher
/// ejects that version, and they are not this projection's.
/// </para>
/// <para>
/// <b>Exception text is bounded in the statement</b> (<see cref="ParkedIdentityLimits.TextLength" /> characters, <c>substr</c>), so a runaway message is never read in full. Timestamps are text and
/// are parsed by the module's own reader (<see cref="FisherSqlText.ParseTimestamp" />).
/// </para>
/// </remarks>
internal static class FisherParkedIdentityQueries
{
    /// <summary>The most projection, shard and tenant groups a count read keeps; the statement asks for one more, which says the read was cut.</summary>
    public const int MaxGroups = 2_000;

    private const string Alias = "p";

    private static readonly string[] KeyColumns = ["projection_name", "projection_version", "shard_key", "tenant_id", "identity", "parked_at"];

    /// <summary>Whether the file has the table with every column the reads below key on: false is "not created", and no statement is built.</summary>
    /// <param name="schema">The file's tables.</param>
    public static bool Usable(FisherSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        return schema.ParkedIdentities.HasAll(KeyColumns);
    }

    /// <summary>
    /// The parked identities of the scope, counted per projection, shard and tenant, with when the oldest was parked - for each registered projection's current version only.
    /// </summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="tenantId">The tenant a pinned scope is narrowed to, or <see langword="null" /> for every tenant.</param>
    /// <param name="current">Each registered projection's name and the version the store registers it at.</param>
    /// <returns>The statement, or <see langword="null" /> when the file has no usable table.</returns>
    public static FisherStatement? BuildCounts(FisherSchema schema, string? tenantId, IReadOnlyList<(string Name, int Version)> current)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(current);

        if (!Usable(schema))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ").Column(Alias, "projection_name").Append(" as projection_name, ").Column(Alias, "shard_key").Append(" as shard_key, ").Column(Alias, "tenant_id")
            .Append(" as tenant_id, count(*) as parked, min(").Column(Alias, "parked_at").Line(") as oldest");
        writer.Append("from ").Append(schema.ParkedIdentities.Quoted).Append(" as ").Identifier(Alias).Line("");

        if (current.Count == 0)
        {
            writer.Line("where 0");
        }
        else
        {
            writer.Append("where (").Column(Alias, "projection_name").Append(", ").Column(Alias, "projection_version").Append(") in (values ");

            for (int i = 0; i < current.Count; i++)
            {
                writer.Append(i == 0 ? "(" : ", (").Value(current[i].Name).Append(", ").Value(current[i].Version).Append(")");
            }

            writer.Line(")");
        }

        AppendTenant(writer, tenantId);

        writer.Append("group by ").Column(Alias, "projection_name").Append(", ").Column(Alias, "shard_key").Append(", ").Column(Alias, "tenant_id").Line("");
        writer.Append("order by ").Column(Alias, "projection_name").Append(", ").Column(Alias, "shard_key").Append(", ").Column(Alias, "tenant_id").Line("");

        // One group more than the cap: the extra one is how the read tells "exactly the cap" from "cut", and is never kept.
        writer.Append("limit ").Value(MaxGroups + 1);

        return writer.Build();
    }

    /// <summary>One page of the parked identities of a projection, newest first, with one row more than the page so that "is there another page" needs no count.</summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="query">The projection, the shard and the page; the page size is clamped to 1..<see cref="ParkedIdentityLimits.MaxPageSize" />.</param>
    /// <param name="tenantId">The tenant a pinned scope is narrowed to, or <see langword="null" /> for every tenant.</param>
    /// <param name="version">The version the store registers the projection at: only that version's rows are listed.</param>
    /// <returns>The statement, or <see langword="null" /> when the file has no usable table.</returns>
    public static FisherStatement? BuildPage(FisherSchema schema, ParkedIdentityQuery query, string? tenantId, int version)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(query);

        if (!Usable(schema))
        {
            return null;
        }

        int pageSize = Math.Clamp(query.PageSize, 1, ParkedIdentityLimits.MaxPageSize);
        FisherTableInfo table = schema.ParkedIdentities;
        FisherStatementWriter writer = new();

        writer.Append("select ");

        // A column the file lacks is read as null: every column but the key ones is optional to the page.
        string[] plain =
        [
            "projection_name", "projection_version", "shard_key", "tenant_id", "identity", "identity_type", "first_failing_seq", "resume_after", "failure_category", "exception_type",
            "event_type", "event_id", "failing_stream", "parked_at", "replay_attempts", "last_attempt_at", "requested_action", "requested_at",
        ];

        bool first = true;

        foreach (string column in plain)
        {
            if (!first)
            {
                writer.Append(", ");
            }

            first = false;

            if (table.Has(column))
            {
                writer.Column(Alias, column).Append(" as ").Identifier(column);
            }
            else
            {
                writer.Append("null as ").Identifier(column);
            }
        }

        foreach (string column in new[] { "exception_message", "last_attempt_error" })
        {
            writer.Append(", ");

            if (table.Has(column))
            {
                writer.Append("substr(").Column(Alias, column).Append(", 1, ").Value(ParkedIdentityLimits.TextLength).Append(") as ").Identifier(column);
            }
            else
            {
                writer.Append("null as ").Identifier(column);
            }
        }

        writer.Line("");
        writer.Append("from ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
        AppendWhere(writer, query, tenantId, version);
        writer.Append("order by ").Column(Alias, "parked_at").Append(" desc, ").Column(Alias, "identity").Line("");
        writer.Append("limit ").Value(pageSize + 1).Append(" offset ").Value(Math.Max(0, query.Offset));

        return writer.Build();
    }

    /// <summary>
    /// How many identities the list holds in all, for the one place that needs it: a page that asked for a place at or beyond the end, which links back to the last page.
    /// </summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="query">The projection and shard.</param>
    /// <param name="tenantId">The tenant a pinned scope is narrowed to, or <see langword="null" /> for every tenant.</param>
    /// <param name="version">The version the store registers the projection at.</param>
    /// <returns>The statement, or <see langword="null" /> when the file has no usable table.</returns>
    public static FisherStatement? BuildListCount(FisherSchema schema, ParkedIdentityQuery query, string? tenantId, int version)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(query);

        if (!Usable(schema))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Line("select count(*) as parked");
        writer.Append("from ").Append(schema.ParkedIdentities.Quoted).Append(" as ").Identifier(Alias).Line("");
        AppendWhere(writer, query, tenantId, version);

        return writer.Build();
    }

    /// <summary>Maps a row of <see cref="BuildCounts" />.</summary>
    /// <param name="row">A row.</param>
    public static ParkedCount ReadCount(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new ParkedCount(
            row.Text("projection_name") ?? string.Empty,
            row.Text("shard_key") ?? string.Empty,
            row.Long("parked") ?? 0,
            row.Moment("oldest"),
            row.Text("tenant_id"));
    }

    /// <summary>Maps a row of <see cref="BuildPage" />.</summary>
    /// <param name="row">A row.</param>
    public static ParkedIdentityRow ReadRow(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new ParkedIdentityRow(
            row.Text("projection_name") ?? string.Empty,
            (int) (row.Long("projection_version") ?? 0),
            row.Text("shard_key") ?? string.Empty,
            row.Text("tenant_id") ?? string.Empty,
            row.Text("identity") ?? string.Empty,
            row.Text("identity_type") ?? string.Empty,
            row.Long("first_failing_seq") ?? 0,
            row.Long("resume_after") ?? 0,
            row.Text("failure_category") ?? string.Empty,
            row.Text("exception_type"),
            row.Text("exception_message"),
            row.Text("event_type"),
            Guid.TryParse(row.Text("event_id"), out Guid eventId) ? eventId : null,
            row.Text("failing_stream"),
            row.Moment("parked_at") ?? default,
            (int) (row.Long("replay_attempts") ?? 0),
            row.Moment("last_attempt_at"),
            row.Text("last_attempt_error"),
            row.Text("requested_action"),
            row.Moment("requested_at"));
    }

    private static void AppendWhere(FisherStatementWriter writer, ParkedIdentityQuery query, string? tenantId, int version)
    {
        writer.Append("where ").Column(Alias, "projection_name").Append(" = ").Value(query.ProjectionName).Append(" and ").Column(Alias, "projection_version").Append(" = ").Value(version).Line("");

        if (query.ShardKey is { Length: > 0 } shard)
        {
            writer.Append("  and ").Column(Alias, "shard_key").Append(" = ").Value(shard).Line("");
        }

        AppendTenant(writer, tenantId);
    }

    private static void AppendTenant(FisherStatementWriter writer, string? tenantId)
    {
        if (tenantId is not null)
        {
            writer.Append("  and ").Column(Alias, "tenant_id").Append(" = ").Value(tenantId).Line("");
        }
    }
}
