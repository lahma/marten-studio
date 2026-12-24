using DataStudio.Database.Services;
using DataStudio.Fisher.Services;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// Reads of the events table (<c>fi_events</c>): one stream's events by version, the feed by sequence, one event, a binary event's body, the last sequence.
/// </summary>
/// <remarks>
/// <para>
/// <b>A binary event is read as "binary body, N bytes".</b> Its <c>data</c> column holds the placeholder <c>{}</c> and its body is in <c>data_binary</c>: the read selects
/// <c>length(data_binary)</c>, never the bytes (<see cref="BuildBinaryBody" /> is the one that does), and the row's <c>Json</c> is <see langword="null" /> when there is a length, so the placeholder
/// is never taken for the event's JSON.
/// </para>
/// <para>
/// <b>Tenants.</b> Fisher writes the session's tenant into <c>fi_events.tenant_id</c> whether or not the events are conjoined, so every read carries <c>tenant_id</c> whenever a tenant is given and the
/// column is there (the tenant is the scope's, <see langword="null" /> for none). Under conjoined events a stream is <c>(tenant_id, id)</c>: <see cref="BuildStreamEvents" /> takes the tenant and refuses to
/// run without one, so two tenants' streams that share an id are never read as one (<see cref="FisherStreamQueries.BuildTenantsOfStream" /> says which tenants have the id), and the join to
/// <c>fi_streams</c> (for a stream's aggregate type) joins on <c>(tenant_id, stream_id)</c>. Archived events are hidden unless the read asks (<c>is_archived</c>, served by the daemon's own index).
/// </para>
/// <para>
/// <b>A list read is bounded in bytes as well as rows.</b> The lists (<see cref="BuildStreamEvents" />, <see cref="BuildFeed" />, the tag events) bring a JSON body back only up to
/// <c>maxInlineBytes</c> (the module's <c>MaxInlineValueBytes</c>) and its size beside it; one event (<see cref="BuildBySequence" />) brings the whole value.
/// </para>
/// </remarks>
internal static class FisherEventQueries
{
    /// <summary>The alias of the events table in a statement.</summary>
    internal const string Alias = "e";

    private const string StreamAlias = "s";

    /// <summary>The events of one stream by version, from <paramref name="fromVersion" />.</summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="streamId">The stream's id, typed (a Guid or a string, as the store's stream identity is).</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    /// <param name="fromVersion">The first version to read, or <see langword="null" /> for the start.</param>
    /// <param name="includeArchived">Whether archived events are shown.</param>
    /// <param name="maxInlineBytes">The most bytes of a JSON body the page brings back.</param>
    /// <param name="limit">The page's size, bounded.</param>
    /// <exception cref="InvalidOperationException">The store is conjoined and no tenant was given: a stream is <c>(tenant_id, id)</c>, and one id may be two streams.</exception>
    public static FisherStatement? BuildStreamEvents(FisherSchema schema, object streamId, string? tenantId, long? fromVersion, bool includeArchived, int maxInlineBytes, int limit)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(streamId);
        FisherTableInfo events = schema.Events;

        if (schema.ConjoinedEvents && tenantId is null)
        {
            throw new StudioSentenceException(FisherWords.StreamNeedsOneTenant);
        }

        if (!events.HasAll("seq_id", "stream_id", "version", "data", "type"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Columns(writer, schema, withStreamType: false, maxInlineBytes);
        writer.Append("\nfrom ").Append(events.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Append("where ").Column(Alias, "stream_id").Append(" = ").Value(streamId).Line("");
        AppendFilters(writer, schema, tenantId, type: null, includeArchived);

        if (fromVersion is not null)
        {
            writer.Append("  and ").Column(Alias, "version").Append(" >= ").Value(fromVersion.Value).Line("");
        }

        writer.Append("order by ").Column(Alias, "version").Line("");
        writer.Append("limit ").Value(FisherSqlText.Limit(limit));

        return writer.Build();
    }

    /// <summary>The feed: events by sequence, newest first (or oldest first), strictly after <paramref name="afterSeq" /> or strictly before <paramref name="beforeSeq" />.</summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    /// <param name="type">An event type alias to keep, or <see langword="null" />.</param>
    /// <param name="afterSeq">Only sequences above this, or <see langword="null" />.</param>
    /// <param name="beforeSeq">Only sequences below this, or <see langword="null" />.</param>
    /// <param name="newestFirst">Whether the highest sequence comes first.</param>
    /// <param name="includeArchived">Whether archived events are shown.</param>
    /// <param name="withStreamType">Whether each row also carries its stream's aggregate type.</param>
    /// <param name="maxInlineBytes">The most bytes of a JSON body the page brings back.</param>
    /// <param name="limit">The page's size, bounded.</param>
    public static FisherStatement? BuildFeed(
        FisherSchema schema,
        string? tenantId,
        string? type,
        long? afterSeq,
        long? beforeSeq,
        bool newestFirst,
        bool includeArchived,
        bool withStreamType,
        int maxInlineBytes,
        int limit)
    {
        ArgumentNullException.ThrowIfNull(schema);
        FisherTableInfo events = schema.Events;

        if (!events.HasAll("seq_id", "stream_id", "version", "data", "type"))
        {
            return null;
        }

        bool join = withStreamType && CanJoinStreams(schema);
        FisherStatementWriter writer = new();
        Columns(writer, schema, join, maxInlineBytes);
        writer.Append("\nfrom ").Append(events.Quoted).Append(" as ").Identifier(Alias).Line("");

        if (join)
        {
            StreamJoin(writer, schema);
        }

        writer.Line("where 1 = 1");
        AppendFilters(writer, schema, tenantId, type, includeArchived);

        if (afterSeq is not null)
        {
            writer.Append("  and ").Column(Alias, "seq_id").Append(" > ").Value(afterSeq.Value).Line("");
        }

        if (beforeSeq is not null)
        {
            writer.Append("  and ").Column(Alias, "seq_id").Append(" < ").Value(beforeSeq.Value).Line("");
        }

        writer.Append("order by ").Column(Alias, "seq_id").Line(newestFirst ? " desc" : "");
        writer.Append("limit ").Value(FisherSqlText.Limit(limit));

        return writer.Build();
    }

    /// <summary>
    /// The feed as the Feed page asks for it: newest first, narrowed by event types, one stream, a time window and one tag value, before a sequence. A page of the feed never joins the streams.
    /// </summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="query">What to read.</param>
    public static FisherStatement? BuildFeedPage(FisherSchema schema, FisherFeedQuery query)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(query);
        FisherTableInfo events = schema.Events;

        if (!events.HasAll("seq_id", "stream_id", "version", "data", "type"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Columns(writer, schema, withStreamType: false, query.MaxInlineBytes);
        writer.Append("\nfrom ").Append(events.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Line("where 1 = 1");
        AppendFilters(writer, schema, query.TenantId, type: null, query.IncludeArchived);

        if (query.EventTypes.Count > 0)
        {
            writer.Append("  and ").Column(Alias, "type").Append(" in (");

            for (int i = 0; i < query.EventTypes.Count; i++)
            {
                writer.Append(i == 0 ? string.Empty : ", ").Value(query.EventTypes[i]);
            }

            writer.Line(")");
        }

        if (query.StreamId is not null)
        {
            writer.Append("  and ").Column(Alias, "stream_id").Append(" = ").Value(query.StreamId).Line("");
        }

        if (query.From is { } from && events.Has("timestamp"))
        {
            writer.Append("  and ").Column(Alias, "timestamp").Append(" >= ").Value(from).Line("");
        }

        if (query.To is { } to && events.Has("timestamp"))
        {
            writer.Append("  and ").Column(Alias, "timestamp").Append(" < ").Value(to).Line("");
        }

        if (query.Tag is { } tag)
        {
            FisherTagQueries.AppendEventFilter(writer, tag.Table, tag.Value);
        }

        if (query.BeforeSeq is { } before)
        {
            writer.Append("  and ").Column(Alias, "seq_id").Append(" < ").Value(before).Line("");
        }

        writer.Append("order by ").Column(Alias, "seq_id").Line(" desc");
        writer.Append("limit ").Value(FisherSqlText.Limit(query.Limit));

        return writer.Build();
    }

    /// <summary>
    /// How many rows <paramref name="table" /> holds, counted up to <paramref name="cap" />: the bounded exact count the estimates fall back to for a table <c>ANALYZE</c> never counted. A table the file
    /// lacks answers <see langword="null" />.
    /// </summary>
    /// <param name="table">Any table of the file.</param>
    /// <param name="cap">The most rows counted, bounded.</param>
    public static FisherStatement? BuildBoundedTableCount(FisherTableInfo table, int cap)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!table.Created)
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Line("select count(*) as n from (").Append("select 1 from ").Append(table.Quoted).Line("");
        writer.Append("limit ").Value(FisherSqlText.Limit(cap, int.MaxValue)).Append(")");

        return writer.Build();
    }

    /// <summary>One event by its global sequence, with its whole body.</summary>
    public static FisherStatement? BuildBySequence(FisherSchema schema, long seqId, string? tenantId, bool withStreamType)
    {
        ArgumentNullException.ThrowIfNull(schema);
        FisherTableInfo events = schema.Events;

        if (!events.HasAll("seq_id", "stream_id", "version", "data", "type"))
        {
            return null;
        }

        bool join = withStreamType && CanJoinStreams(schema);
        FisherStatementWriter writer = new();
        Columns(writer, schema, join, maxInlineBytes: null);
        writer.Append("\nfrom ").Append(events.Quoted).Append(" as ").Identifier(Alias).Line("");

        if (join)
        {
            StreamJoin(writer, schema);
        }

        writer.Append("where ").Column(Alias, "seq_id").Append(" = ").Value(seqId).Line("");
        AppendFilters(writer, schema, tenantId, type: null, includeArchived: true);
        writer.Append("limit 1");

        return writer.Build();
    }

    /// <summary>A binary event's body: the one read that selects the bytes.</summary>
    public static FisherStatement? BuildBinaryBody(FisherSchema schema, long seqId, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(schema);
        FisherTableInfo events = schema.Events;

        if (!events.HasAll("seq_id", "data_binary"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ").Column(Alias, "data_binary").Append(" as data_binary\nfrom ").Append(events.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Append("where ").Column(Alias, "seq_id").Append(" = ").Value(seqId).Line("");
        AppendFilters(writer, schema, tenantId, type: null, includeArchived: true);
        writer.Append("limit 1");

        return writer.Build();
    }

    /// <summary>The highest sequence of the events table, or no row's value when it is empty.</summary>
    public static FisherStatement? BuildLastSequence(FisherSchema schema, string? tenantId)
    {
        ArgumentNullException.ThrowIfNull(schema);
        FisherTableInfo events = schema.Events;

        if (!events.HasAll("seq_id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select max(").Column(Alias, "seq_id").Append(") as last_seq_id\nfrom ").Append(events.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Line("where 1 = 1");
        AppendFilters(writer, schema, tenantId, type: null, includeArchived: true);

        return writer.Build();
    }

    /// <summary>Maps a row of an event read.</summary>
    public static FisherEventRow Read(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        long? binary = row.Long("binary_length");

        return new FisherEventRow(
            row.Long("seq_id") ?? 0,
            row.Text("id") ?? string.Empty,
            row.Text("stream_id") ?? string.Empty,
            row.Long("version") ?? 0,
            binary is null ? row.Text("data") : null,
            binary is null ? row.Long(FisherSqlText.SizeColumn("data")) : null,
            binary,
            row.Text("type") ?? string.Empty,
            row.Moment("timestamp"),
            row.Text("tenant_id"),
            row.Text("dotnet_type"),
            row.Text("correlation_id"),
            row.Text("causation_id"),
            row.Text("headers"),
            row.Text("user_name"),
            row.Flag("is_archived") ?? false,
            row.Text("stream_type"));
    }

    /// <summary>Whether the events can be joined to their streams: both tables are there and the stream's type is.</summary>
    internal static bool CanJoinStreams(FisherSchema schema) => schema.Streams.HasAll("id", "type");

    /// <summary>
    /// Writes the select list of an event: the columns the file has, the binary length in place of the bytes, the stream's type when joined, and the JSON capped at <paramref name="maxInlineBytes" /> with its
    /// size beside it - or whole when that is <see langword="null" />.
    /// </summary>
    internal static void Columns(FisherStatementWriter writer, FisherSchema schema, bool withStreamType, int? maxInlineBytes)
    {
        FisherTableInfo events = schema.Events;
        writer.Append("select ");
        bool first = true;

        foreach (string column in new[]
            { "seq_id", "id", "stream_id", "version", "data", "type", "timestamp", "tenant_id", "dotnet_type", "correlation_id", "causation_id", "headers", "user_name", "is_archived" })
        {
            if (!events.Has(column))
            {
                continue;
            }

            if (!first)
            {
                writer.Append(", ");
            }

            first = false;

            if (maxInlineBytes is { } cap && column == "data")
            {
                writer.CappedValue(Alias, column, cap);
            }
            else
            {
                writer.Column(Alias, column);
            }
        }

        writer.Append(", ");

        if (events.Has("data_binary"))
        {
            writer.Append("length(").Column(Alias, "data_binary").Append(") as binary_length");
        }
        else
        {
            writer.Append("null as binary_length");
        }

        if (withStreamType)
        {
            writer.Append(", ").Column(StreamAlias, "type").Append(" as stream_type");
        }
    }

    /// <summary>Writes the left join of an event to its stream, on the stream's key: <c>(tenant_id, id)</c> when the streams are keyed by tenant.</summary>
    internal static void StreamJoin(FisherStatementWriter writer, FisherSchema schema)
    {
        writer.Append("left join ").Append(schema.Streams.Quoted).Append(" as ").Identifier(StreamAlias).Append(" on ")
            .Column(StreamAlias, "id").Append(" = ").Column(Alias, "stream_id");

        if (schema.Streams.IsTenantKeyed && schema.Events.Has("tenant_id"))
        {
            writer.Append(" and ").Column(StreamAlias, "tenant_id").Append(" = ").Column(Alias, "tenant_id");
        }

        writer.Line("");
    }

    /// <summary>Writes the tenant, type and archive predicates of an event read, each as <c>and ...</c> after a <c>where</c>; the tenant is the scope's, <see langword="null" /> for none.</summary>
    internal static void AppendFilters(FisherStatementWriter writer, FisherSchema schema, string? tenantId, string? type, bool includeArchived)
    {
        FisherTableInfo events = schema.Events;

        if (tenantId is not null && events.Has("tenant_id"))
        {
            writer.Append("  and ").Column(Alias, "tenant_id").Append(" = ").Value(tenantId).Line("");
        }

        if (type is not null && events.Has("type"))
        {
            writer.Append("  and ").Column(Alias, "type").Append(" = ").Value(type).Line("");
        }

        if (!includeArchived && events.Has("is_archived"))
        {
            writer.Append("  and ").Column(Alias, "is_archived").Line(" = 0");
        }
    }
}

/// <summary>A tag value to keep: the tag table and the value as the visitor typed it.</summary>
/// <param name="Table">The tag table, with its columns settled against the file.</param>
/// <param name="Value">The value, as text.</param>
internal sealed record FisherTagPredicate(FisherTableInfo Table, string Value);

/// <summary>What <see cref="FisherEventQueries.BuildFeedPage" /> reads.</summary>
/// <param name="TenantId">The scope's tenant, or <see langword="null" />.</param>
/// <param name="EventTypes">Only these event type aliases; empty keeps every type.</param>
/// <param name="StreamId">Only this stream, typed, or <see langword="null" />.</param>
/// <param name="From">Only events at or after this moment.</param>
/// <param name="To">Only events before this moment.</param>
/// <param name="IncludeArchived">Whether archived events are shown.</param>
/// <param name="Tag">Only events that carry this tag value, or <see langword="null" />.</param>
/// <param name="BeforeSeq">Only sequences below this, or <see langword="null" /> for the newest page.</param>
/// <param name="MaxInlineBytes">The most bytes of a JSON body the page brings back.</param>
/// <param name="Limit">The page's size, bounded.</param>
internal sealed record FisherFeedQuery(
    string? TenantId,
    IReadOnlyList<string> EventTypes,
    object? StreamId,
    DateTimeOffset? From,
    DateTimeOffset? To,
    bool IncludeArchived,
    FisherTagPredicate? Tag,
    long? BeforeSeq,
    int MaxInlineBytes,
    int Limit);
