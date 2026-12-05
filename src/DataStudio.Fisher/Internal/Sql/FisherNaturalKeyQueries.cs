namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// Reads of a natural-key table (<c>fi_natural_key_&lt;alias&gt;</c>: <c>[tenant_id,] natural_key_value, stream_id | stream_key</c>): the keys of one stream, one key's stream, a page of keys. The stream column is
/// named by the store's stream identity, and under conjoined tenancy the table is keyed by tenant first, so a read with a tenant carries it.
/// </summary>
internal static class FisherNaturalKeyQueries
{
    private const string Alias = "k";

    /// <summary>The natural keys of one stream.</summary>
    /// <param name="table">The natural-key table.</param>
    /// <param name="streamId">The stream's id, typed.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    public static FisherStatement? BuildForStream(FisherTableInfo table, object streamId, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(streamId);

        if (StreamColumn(table) is not { } stream)
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, table, stream);
        writer.Append("where ").Column(Alias, stream).Append(" = ").Value(streamId).Line("");
        AppendTenant(writer, table, tenantId);
        writer.Append("order by ").Column(Alias, "natural_key_value").Line("");
        writer.Append("limit ").Value(FisherSqlText.MaxRows);

        return writer.Build();
    }

    /// <summary>The stream a key names.</summary>
    /// <param name="table">The natural-key table.</param>
    /// <param name="value">The key, as text (a number for an integer key).</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    public static FisherStatement? BuildByKey(FisherTableInfo table, string value, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(value);

        if (StreamColumn(table) is not { } stream)
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, table, stream);

        if (FisherSqlText.ForColumn(table.TypeOf("natural_key_value"), value) is { } bound)
        {
            writer.Append("where ").Column(Alias, "natural_key_value").Append(" = ").Value(bound).Line("");
        }
        else
        {
            writer.Line("where 1 = 0");
        }

        AppendTenant(writer, table, tenantId);
        writer.Append("order by ").Column(Alias, "natural_key_value").Line("");
        writer.Append("limit ").Value(FisherSqlText.MaxRows);

        return writer.Build();
    }

    /// <summary>A page of keys, ordered, after <paramref name="afterValue" />.</summary>
    public static FisherStatement? BuildPage(FisherTableInfo table, string? tenantId, string? afterValue, int limit)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (StreamColumn(table) is not { } stream)
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, table, stream);
        writer.Line("where 1 = 1");
        AppendTenant(writer, table, tenantId);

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

    private static void Select(FisherStatementWriter writer, FisherTableInfo table, string stream)
    {
        writer.Append("select ");

        if (table.Has("tenant_id"))
        {
            writer.Column(Alias, "tenant_id").Append(", ");
        }

        writer.Column(Alias, "natural_key_value").Append(", ").Column(Alias, stream).Append(" as stream\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
    }

    private static void AppendTenant(FisherStatementWriter writer, FisherTableInfo table, string? tenantId)
    {
        if (tenantId is not null && table.Has("tenant_id"))
        {
            writer.Append("  and ").Column(Alias, "tenant_id").Append(" = ").Value(tenantId).Line("");
        }
    }
}
