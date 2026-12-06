namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// Reads of a natural-key table (<c>fi_natural_key_&lt;alias&gt;</c>: <c>[tenant_id,] natural_key_value, stream_id | stream_key</c>): the keys of one stream, one key's stream, a page of keys. The stream column is
/// named by the store's stream identity, and under conjoined tenancy the table is keyed by tenant first, so a read with a tenant carries it.
/// </summary>
/// <remarks>
/// <b>The stream's own tenant is the authority.</b> Fisher writes the session's tenant into <c>fi_streams.tenant_id</c> whether or not the documents (and so this table) are conjoined, so a
/// store with conjoined documents and single-tenanted events has a key table with a <c>tenant_id</c> column beside streams that may carry another's. A read with a tenant therefore joins the streams
/// table on the stream's id (and on the tenant too where both tables have one) and narrows by the stream's tenant whenever that table carries the column - and by the
/// key table's own tenant where it has one. A table whose streams are not there, or have no tenant, is read as it was: the key table's own column alone.
/// </remarks>
internal static class FisherNaturalKeyQueries
{
    private const string Alias = "k";
    private const string StreamAlias = "s";

    /// <summary>The natural keys of one stream.</summary>
    /// <param name="schema">The file's tables, for the streams table the keys are narrowed through.</param>
    /// <param name="table">The natural-key table.</param>
    /// <param name="streamId">The stream's id, typed.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    public static FisherStatement? BuildForStream(FisherSchema schema, FisherTableInfo table, object streamId, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(streamId);

        if (StreamColumn(table) is not { } stream)
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, schema, table, stream, tenantId);
        writer.Append("where ").Column(Alias, stream).Append(" = ").Value(streamId).Line("");
        AppendTenant(writer, schema, table, tenantId);
        writer.Append("order by ").Column(Alias, "natural_key_value").Line("");
        writer.Append("limit ").Value(FisherSqlText.MaxRows);

        return writer.Build();
    }

    /// <summary>The stream a key names.</summary>
    /// <param name="schema">The file's tables, for the streams table the keys are narrowed through.</param>
    /// <param name="table">The natural-key table.</param>
    /// <param name="value">The key, as text (a number for an integer key).</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    public static FisherStatement? BuildByKey(FisherSchema schema, FisherTableInfo table, string value, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(value);

        if (StreamColumn(table) is not { } stream)
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, schema, table, stream, tenantId);

        if (FisherSqlText.ForColumn(table.TypeOf("natural_key_value"), value) is { } bound)
        {
            writer.Append("where ").Column(Alias, "natural_key_value").Append(" = ").Value(bound).Line("");
        }
        else
        {
            writer.Line("where 1 = 0");
        }

        AppendTenant(writer, schema, table, tenantId);
        writer.Append("order by ").Column(Alias, "natural_key_value").Line("");
        writer.Append("limit ").Value(FisherSqlText.MaxRows);

        return writer.Build();
    }

    /// <summary>A page of keys, ordered, after <paramref name="afterValue" />.</summary>
    /// <param name="schema">The file's tables, for the streams table the keys are narrowed through.</param>
    /// <param name="table">The natural-key table.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    /// <param name="afterValue">The key the page starts after, or <see langword="null" />.</param>
    /// <param name="limit">The page's size, bounded.</param>
    public static FisherStatement? BuildPage(FisherSchema schema, FisherTableInfo table, string? tenantId, string? afterValue, int limit)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(table);

        if (StreamColumn(table) is not { } stream)
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, schema, table, stream, tenantId);
        writer.Line("where 1 = 1");
        AppendTenant(writer, schema, table, tenantId);

        if (afterValue is not null)
        {
            if (FisherSqlText.ForColumn(table.TypeOf("natural_key_value"), afterValue) is { } bound)
            {
                writer.Append("  and ").Column(Alias, "natural_key_value").Append(" > ").Value(bound).Line("");
            }
            else
            {
                writer.Line("  and 1 = 0");
            }
        }

        writer.Append("order by ").Column(Alias, "natural_key_value").Line("");
        writer.Append("limit ").Value(FisherSqlText.Limit(limit));

        return writer.Build();
    }

    /// <summary>Maps a row of a natural-key read.</summary>
    public static FisherNaturalKeyRow Read(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new FisherNaturalKeyRow(row.Text("tenant_id"), row.Text("natural_key_value") ?? string.Empty, row.Text("stream") ?? string.Empty);
    }

    private static string? StreamColumn(FisherTableInfo table)
    {
        if (!table.Has("natural_key_value"))
        {
            return null;
        }

        return table.Has("stream_id") ? "stream_id" : table.Has("stream_key") ? "stream_key" : null;
    }

    /// <summary>Whether the streams table can narrow the keys: it is there with its id, and it carries a tenant.</summary>
    private static bool NarrowsByStream(FisherSchema schema, string? tenantId) => tenantId is not null && schema.Streams.HasAll("id", "tenant_id");

    private static void Select(FisherStatementWriter writer, FisherSchema schema, FisherTableInfo table, string stream, string? tenantId)
    {
        FisherTableInfo streams = schema.Streams;
        bool joined = NarrowsByStream(schema, tenantId);

        writer.Append("select ");

        if (table.Has("tenant_id"))
        {
            writer.Column(Alias, "tenant_id").Append(", ");
        }
        else if (joined)
        {
            writer.Column(StreamAlias, "tenant_id").Append(" as tenant_id, ");
        }

        writer.Column(Alias, "natural_key_value").Append(", ").Column(Alias, stream).Append(" as stream\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");

        if (joined)
        {
            writer.Append("join ").Append(streams.Quoted).Append(" as ").Identifier(StreamAlias).Append(" on ").Column(StreamAlias, "id").Append(" = ").Column(Alias, stream);

            if (table.Has("tenant_id"))
            {
                writer.Append(" and ").Column(StreamAlias, "tenant_id").Append(" = ").Column(Alias, "tenant_id");
            }

            writer.Line("");
        }
    }

    private static void AppendTenant(FisherStatementWriter writer, FisherSchema schema, FisherTableInfo table, string? tenantId)
    {
        if (tenantId is null)
        {
            return;
        }

        if (table.Has("tenant_id"))
        {
            writer.Append("  and ").Column(Alias, "tenant_id").Append(" = ").Value(tenantId).Line("");
        }

        if (NarrowsByStream(schema, tenantId))
        {
            writer.Append("  and ").Column(StreamAlias, "tenant_id").Append(" = ").Value(tenantId).Line("");
        }
    }
}
