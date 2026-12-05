namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// Reads of a tag table (<c>fi_event_tag_&lt;suffix&gt;</c>: <c>value</c>, <c>seq_id</c>): the values with their counts, and the events that carry one. A value is as the column holds it - text, or a
/// whole number for an integer tag type - and one that cannot be that number matches nothing.
/// </summary>
internal static class FisherTagQueries
{
    private const string Alias = "t";

    /// <summary>
    /// The tag's values with how many events carry each, ordered, after <paramref name="afterValue" />. A tag table holds only <c>value</c> and <c>seq_id</c> - no tenant - so the read joins the events
    /// (on <c>seq_id</c>) and narrows by the event's tenant: a visitor of one tenant is never shown another tenant's values or counts.
    /// </summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="table">The tag table.</param>
    /// <param name="tenantId">The scope's tenant, or <see langword="null" /> for none.</param>
    /// <param name="includeArchived">Whether archived events count.</param>
    /// <param name="afterValue">The value the page starts after, as text, or <see langword="null" />.</param>
    /// <param name="limit">The page's size, bounded.</param>
    public static FisherStatement? BuildValues(FisherSchema schema, FisherTableInfo table, string? tenantId, bool includeArchived, string? afterValue, int limit)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(table);
        FisherTableInfo events = schema.Events;

        if (!table.HasAll("value", "seq_id") || !events.HasAll("seq_id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ").Column(Alias, "value").Append(" as value, count(*) as events, max(").Column(Alias, "seq_id").Append(") as last_seq_id\nfrom ")
            .Append(table.Quoted).Append(" as ").Identifier(Alias).Append(" join ").Append(events.Quoted).Append(" as ").Identifier(FisherEventQueries.Alias)
            .Append(" on ").Column(FisherEventQueries.Alias, "seq_id").Append(" = ").Column(Alias, "seq_id").Line("");
        writer.Line("where 1 = 1");
        FisherEventQueries.AppendFilters(writer, schema, tenantId, type: null, includeArchived);

        if (afterValue is not null)
        {
            AppendValue(writer, table, afterValue, ">");
        }

        writer.Append("group by ").Column(Alias, "value").Line("");
        writer.Append("order by ").Column(Alias, "value").Line("");
        writer.Append("limit ").Value(FisherSqlText.Limit(limit));

        return writer.Build();
    }

    /// <summary>The events that carry one tag value, newest first, before <paramref name="beforeSeq" />; the join to the events carries the tenant.</summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="table">The tag table.</param>
    /// <param name="value">The tag value, as text.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    /// <param name="beforeSeq">Only sequences below this, or <see langword="null" />.</param>
    /// <param name="includeArchived">Whether archived events are shown.</param>
    /// <param name="maxInlineBytes">The most bytes of a JSON body the page brings back.</param>
    /// <param name="limit">The page's size, bounded.</param>
    public static FisherStatement? BuildEvents(FisherSchema schema, FisherTableInfo table, string value, string? tenantId, long? beforeSeq, bool includeArchived, int maxInlineBytes, int limit)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(value);
        FisherTableInfo events = schema.Events;

        if (!table.HasAll("value", "seq_id") || !events.HasAll("seq_id", "stream_id", "version", "data", "type"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        FisherEventQueries.Columns(writer, schema, withStreamType: false, maxInlineBytes);
        writer.Append("\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Append(" join ").Append(events.Quoted).Append(" as ").Identifier(FisherEventQueries.Alias)
            .Append(" on ").Column(FisherEventQueries.Alias, "seq_id").Append(" = ").Column(Alias, "seq_id").Line("");
        writer.Line("where 1 = 1");
        AppendValue(writer, table, value, "=");
        FisherEventQueries.AppendFilters(writer, schema, tenantId, type: null, includeArchived);

        if (beforeSeq is not null)
        {
            writer.Append("  and ").Column(FisherEventQueries.Alias, "seq_id").Append(" < ").Value(beforeSeq.Value).Line("");
        }

        writer.Append("order by ").Column(FisherEventQueries.Alias, "seq_id").Line(" desc");
        writer.Append("limit ").Value(FisherSqlText.Limit(limit));

        return writer.Build();
    }

    /// <summary>Maps a row of <see cref="BuildValues" />.</summary>
    public static FisherTagValueRow Read(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new FisherTagValueRow(row.Text("value") ?? string.Empty, row.Long("events") ?? 0, row.Long("last_seq_id") ?? 0);
    }

    private static void AppendValue(FisherStatementWriter writer, FisherTableInfo table, string value, string comparison)
    {
        if (FisherSqlText.ForColumn(table.TypeOf("value"), value) is { } bound)
        {
            writer.Append("  and ").Column(Alias, "value").Append(" " + comparison + " ").Value(bound).Line("");
        }
        else
        {
            // Not a number for a numeric column: nothing is stored under it.
            writer.Line("  and 1 = 0");
        }
    }
}
