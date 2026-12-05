namespace DataStudio.Fisher.Internal.Sql;

/// <summary>The event types page's read: each type with how many events carry it, grouped in SQL over the events table (a scan, bounded by the command's budget on the runner).</summary>
internal static class FisherEventTypeQueries
{
    private const string Alias = FisherEventQueries.Alias;

    /// <summary>Every event type, most frequent first.</summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    /// <param name="includeArchived">Whether archived events are counted.</param>
    /// <param name="limit">The most types to return, bounded.</param>
    public static FisherStatement? BuildTypes(FisherSchema schema, string? tenantId, bool includeArchived, int limit)
    {
        ArgumentNullException.ThrowIfNull(schema);
        FisherTableInfo events = schema.Events;

        if (!events.HasAll("seq_id", "type"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ").Column(Alias, "type").Append(" as type, ");

        if (events.Has("dotnet_type"))
        {
            writer.Append("max(").Column(Alias, "dotnet_type").Append(") as dotnet_type, ");
        }

        writer.Append("count(*) as events, min(").Column(Alias, "seq_id").Append(") as first_seq_id, max(").Column(Alias, "seq_id").Append(") as last_seq_id");

        if (events.Has("timestamp"))
        {
            writer.Append(", min(").Column(Alias, "timestamp").Append(") as first_timestamp, max(").Column(Alias, "timestamp").Append(") as last_timestamp");
        }

        writer.Append("\nfrom ").Append(events.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Line("where 1 = 1");
        FisherEventQueries.AppendFilters(writer, schema, tenantId, type: null, includeArchived);
        writer.Append("group by ").Column(Alias, "type").Line("");
        writer.Append("order by events desc, ").Column(Alias, "type").Line("");
        writer.Append("limit ").Value(FisherSqlText.Limit(limit));

        return writer.Build();
    }

    /// <summary>Maps a row of <see cref="BuildTypes" />.</summary>
    public static FisherEventTypeRow Read(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new FisherEventTypeRow(
            row.Text("type") ?? string.Empty,
            row.Text("dotnet_type"),
            row.Long("events") ?? 0,
            row.Long("first_seq_id") ?? 0,
            row.Long("last_seq_id") ?? 0,
            row.Moment("first_timestamp"),
            row.Moment("last_timestamp"));
    }
}
