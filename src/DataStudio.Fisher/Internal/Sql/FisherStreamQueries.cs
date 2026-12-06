using DataStudio.Fisher.Services;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// Reads of the streams table (<c>fi_streams</c>): a page, newest first, one stream, a bounded count. Archived streams are hidden unless the read asks. Under conjoined tenancy the table is keyed
/// <c>(tenant_id, id)</c>, so two tenants' streams of one id are two streams: the page's cursor holds the tenant, and one stream is read only for one tenant
/// (<see cref="BuildOne" /> refuses to run without one; <see cref="BuildTenantsOfStream" /> says which tenants have the id). Fisher writes the session's tenant into a stream's row whether or not the
/// store is conjoined, so every read carries a tenant that is given.
/// </summary>
internal static class FisherStreamQueries
{
    private const string Alias = "s";

    /// <summary>One page, ordered by the last write, newest first, after <paramref name="after" />.</summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="tenantId">The tenant to read, or <see langword="null" /> for every tenant.</param>
    /// <param name="includeArchived">Whether archived streams are shown.</param>
    /// <param name="type">An aggregate type to keep, or <see langword="null" />.</param>
    /// <param name="after">The row the page starts after, or <see langword="null" /> for the first page.</param>
    /// <param name="limit">The page's size, bounded.</param>
    public static FisherStatement? BuildPage(FisherSchema schema, string? tenantId, bool includeArchived, string? type, FisherStreamCursor? after, int limit)
    {
        ArgumentNullException.ThrowIfNull(schema);
        FisherTableInfo table = schema.Streams;

        if (!table.HasAll("id", "version", "timestamp", "tenant_id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, table);
        AppendWhere(writer, table, tenantId, includeArchived, type);

        if (after is not null)
        {
            writer.Append("  and (").Column(Alias, "timestamp").Append(", ").Column(Alias, "tenant_id").Append(", ").Column(Alias, "id").Append(") < (")
                .Value(after.Timestamp).Append(", ").Value(after.TenantId).Append(", ").Value(after.Id).Line(")");
        }

        writer.Append("order by ").Column(Alias, "timestamp").Append(" desc, ").Column(Alias, "tenant_id").Append(" desc, ").Column(Alias, "id").Line(" desc");
        writer.Append("limit ").Value(FisherSqlText.Limit(limit));

        return writer.Build();
    }

    /// <summary>
    /// The tenants that have a stream of this id: at most two rows of <c>tenant_id</c>, which is all a caller needs to know whether the id names one stream (the tenant to read it for) or several (ask which).
    /// </summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="id">The stream's id, typed (a <see cref="Guid" /> or a string, as the store's stream identity is).</param>
    public static FisherStatement? BuildTenantsOfStream(FisherSchema schema, object id)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(id);
        FisherTableInfo table = schema.Streams;

        if (!table.HasAll("id", "tenant_id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ").Column(Alias, "tenant_id").Append(" as tenant_id\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Append("where ").Column(Alias, "id").Append(" = ").Value(id).Line("");
        writer.Append("order by ").Column(Alias, "tenant_id").Line("");
        writer.Append("limit 2");

        return writer.Build();
    }

    /// <summary>One stream by id (a <see cref="Guid" /> or a string, as the store's stream identity is) for one tenant.</summary>
    /// <exception cref="InvalidOperationException">The streams are keyed by tenant and no tenant was given: one id may be two streams.</exception>
    public static FisherStatement? BuildOne(FisherSchema schema, object id, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(id);
        FisherTableInfo table = schema.Streams;

        if (table.IsTenantKeyed && tenantId is null)
        {
            throw new InvalidOperationException(FisherWords.StreamNeedsOneTenant);
        }

        if (!table.HasAll("id", "version", "timestamp", "tenant_id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, table);
        writer.Append("  and ").Column(Alias, "id").Append(" = ").Value(id).Line("");

        if (tenantId is not null)
        {
            writer.Append("  and ").Column(Alias, "tenant_id").Append(" = ").Value(tenantId).Line("");
        }

        writer.Append("order by ").Column(Alias, "tenant_id").Line("");
        writer.Append("limit 1");

        return writer.Build();
    }

    /// <summary>
    /// The stream list as the Streams page asks for it: by the last write, newest first, narrowed by one stream's id, a type's name prefix, a tenant or a set of tenants, and paged by a keyset cursor
    /// or by an offset. Under conjoined tenancy a read for one id with no tenant lists every tenant's stream of it: the list has no key to refuse, only rows to show.
    /// </summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="query">What to list.</param>
    public static FisherStatement? BuildList(FisherSchema schema, FisherStreamListQuery query)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(query);
        FisherTableInfo table = schema.Streams;

        if (!table.HasAll("id", "version", "timestamp", "tenant_id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, table);
        AppendWhere(writer, table, query.TenantId, query.IncludeArchived, type: null);

        if (query.Id is not null)
        {
            writer.Append("  and ").Column(Alias, "id").Append(" = ").Value(query.Id).Line("");
        }

        if (!string.IsNullOrEmpty(query.TypePrefix) && table.Has("type"))
        {
            // A prefix by length and equality, never LIKE (nothing of the visitor's text is a pattern), ignoring case as a box that is typed into should.
            writer.Append("  and lower(substr(").Column(Alias, "type").Append(", 1, ").Value(query.TypePrefix.Length).Append(")) = lower(").Value(query.TypePrefix).Line(")");
        }

        if (query.TenantId is null && query.Tenants is { Count: > 0 } tenants)
        {
            writer.Append("  and ").Column(Alias, "tenant_id").Append(" in (");

            for (int i = 0; i < tenants.Count; i++)
            {
                writer.Append(i == 0 ? string.Empty : ", ").Value(tenants[i]);
            }

            writer.Line(")");
        }

        if (query.After is { } after)
        {
            // The whole of the order, tenant included: two tenants' streams of one id stamped in one millisecond are two rows, and a cursor that dropped the tenant would skip the second.
            writer.Append("  and (").Column(Alias, "timestamp").Append(", ").Column(Alias, "id").Append(", ").Column(Alias, "tenant_id").Append(") < (")
                .Value(after.Timestamp).Append(", ").Value(after.Id).Append(", ").Value(after.TenantId).Line(")");
        }

        writer.Append("order by ").Column(Alias, "timestamp").Append(" desc, ").Column(Alias, "id").Append(" desc, ").Column(Alias, "tenant_id").Line(" desc");
        writer.Append("limit ").Value(FisherSqlText.Limit(query.Limit));

        if (query.Offset > 0)
        {
            writer.Append(" offset ").Value(query.Offset);
        }

        return writer.Build();
    }

    /// <summary>How many streams the read matches, counted up to <paramref name="cap" />.</summary>
    public static FisherStatement? BuildCount(FisherSchema schema, string? tenantId, bool includeArchived, string? type, int cap)
    {
        ArgumentNullException.ThrowIfNull(schema);
        FisherTableInfo table = schema.Streams;

        if (!table.HasAll("id", "tenant_id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Line("select count(*) as n from (").Append("select 1 from ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Line("where 1 = 1");
        AppendWhere(writer, table, tenantId, includeArchived, type);
        writer.Append("limit ").Value(FisherSqlText.Limit(cap, int.MaxValue)).Append(")");

        return writer.Build();
    }

    /// <summary>Maps a row of a stream read.</summary>
    public static FisherStreamRow Read(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        string tenant = row.Text("tenant_id") ?? global::JasperFx.StorageConstants.DefaultTenantId;
        string id = row.Text("id") ?? string.Empty;

        return new FisherStreamRow(
            tenant,
            id,
            row.Text("type"),
            row.Long("version") ?? 0,
            row.Moment("timestamp"),
            row.Moment("created"),
            row.Flag("is_archived") ?? false,
            row.Long("compacted_version") ?? 0,
            new FisherStreamCursor(row.Text("timestamp") ?? string.Empty, tenant, id));
    }

    private static void Select(FisherStatementWriter writer, FisherTableInfo table)
    {
        writer.Append("select ");
        writer.ColumnList(Alias, table, ["tenant_id", "id", "type", "version", "timestamp", "created", "is_archived", "compacted_version"]);
        writer.Append("\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Line("where 1 = 1");
    }

    private static void AppendWhere(FisherStatementWriter writer, FisherTableInfo table, string? tenantId, bool includeArchived, string? type)
    {
        if (tenantId is not null && table.Has("tenant_id"))
        {
            writer.Append("  and ").Column(Alias, "tenant_id").Append(" = ").Value(tenantId).Line("");
        }

        if (!includeArchived && table.Has("is_archived"))
        {
            writer.Append("  and ").Column(Alias, "is_archived").Line(" = 0");
        }

        if (type is not null && table.Has("type"))
        {
            writer.Append("  and ").Column(Alias, "type").Append(" = ").Value(type).Line("");
        }
    }
}

/// <summary>What <see cref="FisherStreamQueries.BuildList" /> reads.</summary>
/// <param name="TenantId">The tenant to read, or <see langword="null" /> for every tenant (narrowed by <paramref name="Tenants" /> when given).</param>
/// <param name="Tenants">With no tenant, the only tenants whose streams are read, or <see langword="null" /> for all.</param>
/// <param name="Id">One stream's id, typed, or <see langword="null" />.</param>
/// <param name="TypePrefix">The start of the aggregate type's name, or <see langword="null" />.</param>
/// <param name="IncludeArchived">Whether archived streams are listed.</param>
/// <param name="After">The keyset cursor: the last row's timestamp text and id, or <see langword="null" /> for the first page.</param>
/// <param name="Offset">How many rows to skip, for an offset page.</param>
/// <param name="Limit">The most rows, bounded.</param>
internal sealed record FisherStreamListQuery(string? TenantId, IReadOnlyList<string>? Tenants, object? Id, string? TypePrefix, bool IncludeArchived, FisherStreamListCursor? After, int Offset, int Limit);

/// <summary>Where the next keyset page of <see cref="FisherStreamQueries.BuildList" /> starts.</summary>
/// <param name="Timestamp">The last row's timestamp, as the text Fisher stores.</param>
/// <param name="TenantId">The last row's tenant: the list orders by timestamp, id and tenant, so the cursor holds all three.</param>
/// <param name="Id">The last row's id.</param>
internal sealed record FisherStreamListCursor(string Timestamp, string TenantId, string Id);
