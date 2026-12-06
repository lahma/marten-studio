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

    /// <summary>
    /// Writes <c>and e.seq_id in (select seq_id from &lt;tag table&gt; where value = ...)</c> for an events read over <see cref="FisherEventQueries.Alias" />: the events that carry one tag value. A value that cannot be the
    /// column's type matches nothing.
    /// </summary>
    internal static void AppendEventFilter(FisherStatementWriter writer, FisherTableInfo table, string value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(value);

        if (!table.HasAll("value", "seq_id") || FisherSqlText.ForColumn(table.TypeOf("value"), value) is not { } bound)
        {
            writer.Line("  and 1 = 0");
            return;
        }

        writer.Append("  and ").Column(FisherEventQueries.Alias, "seq_id").Append(" in (select ").Column(Alias, "seq_id").Append(" from ").Append(table.Quoted).Append(" as ").Identifier(Alias)
            .Append(" where ").Column(Alias, "value").Append(" = ").Value(bound).Line(")");
    }

    /// <summary>
    /// The tags of these events: one row of <c>(tag_type, seq_id, tenant_id, value)</c> per tag, over every tag table given, narrowed to the scope's tenant by the event's own. The tag table has no tenant column, so
    /// the join to the events is what keeps another tenant's tags out.
    /// </summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="tables">The tag tables to read, with the suffix each is known by.</param>
    /// <param name="sequences">The events' sequences.</param>
    /// <param name="tenantId">The scope's tenant, or <see langword="null" />.</param>
    public static FisherStatement? BuildTagsForEvents(FisherSchema schema, IReadOnlyList<KeyValuePair<string, FisherTableInfo>> tables, IReadOnlyCollection<long> sequences, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(sequences);
        FisherTableInfo events = schema.Events;

        if (tables.Count == 0 || sequences.Count == 0 || !events.HasAll("seq_id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        bool first = true;

        foreach ((string suffix, FisherTableInfo table) in tables)
        {
            if (!table.HasAll("value", "seq_id"))
            {
                continue;
            }

            writer.Line(first ? string.Empty : "union all");
            first = false;
            writer.Append("select ").Value(suffix).Append(" as tag_type, ").Column(Alias, "seq_id").Append(" as seq_id, ");

            if (events.Has("tenant_id"))
            {
                writer.Column(FisherEventQueries.Alias, "tenant_id").Append(" as tenant_id, ");
            }
            else
            {
                writer.Append("null as tenant_id, ");
            }

            writer.Append("cast(").Column(Alias, "value").Append(" as text) as value\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Append(" join ").Append(events.Quoted).Append(" as ")
                .Identifier(FisherEventQueries.Alias).Append(" on ").Column(FisherEventQueries.Alias, "seq_id").Append(" = ").Column(Alias, "seq_id").Line("");
            writer.Append("where ").Column(Alias, "seq_id").Append(" in (");
            int index = 0;

            foreach (long sequence in sequences)
            {
                writer.Append(index++ == 0 ? string.Empty : ", ").Value(sequence);
            }

            writer.Line(")");

            if (tenantId is not null && events.Has("tenant_id"))
            {
                writer.Append("  and ").Column(FisherEventQueries.Alias, "tenant_id").Append(" = ").Value(tenantId).Line("");
            }
        }

        return first ? null : writer.Build();
    }

    /// <summary>Maps a row of <see cref="BuildTagsForEvents" />.</summary>
    public static FisherTagForEventRow ReadForEvent(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new FisherTagForEventRow(row.Text("tag_type") ?? string.Empty, row.Long("seq_id") ?? 0, row.Text("tenant_id"), row.Text("value") ?? string.Empty);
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

/// <summary>One tag of one event.</summary>
/// <param name="TagType">The tag type's table suffix.</param>
/// <param name="SeqId">The event's sequence.</param>
/// <param name="TenantId">The event's tenant, or <see langword="null" />.</param>
/// <param name="Value">The tag's value, as text.</param>
internal sealed record FisherTagForEventRow(string TagType, long SeqId, string? TenantId, string Value);
