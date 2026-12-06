namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// Reads of the dead-letter table (<c>fi_dead_letters</c>), read-only: Fisher has no API to delete or replay a dead letter, so there is no statement here that does either. A letter's event type is looked up
/// in <c>fi_events</c> by sequence - on the letter's own tenant when the store is conjoined - and is <see langword="null" /> when the event is gone. The message is bounded by the read, not by the caller.
/// </summary>
internal static class FisherDeadLetterQueries
{
    /// <summary>The most characters of an exception message a read brings back.</summary>
    internal const int MaxMessageCharacters = 4000;

    /// <summary>The most letters the grouped view reads: its window plus the one that proves there were more.</summary>
    internal const int MaxGroupedLetters = 20_001;

    private const string Alias = "d";
    private const string EventAlias = "ev";

    /// <summary>One page of letters, newest first, after <paramref name="after" />.</summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="tenantId">The tenant the letter was recorded for, or <see langword="null" />.</param>
    /// <param name="projectionName">A projection to keep, or <see langword="null" />.</param>
    /// <param name="shardName">A shard to keep, or <see langword="null" />.</param>
    /// <param name="after">The row the page starts after, or <see langword="null" /> for the first page.</param>
    /// <param name="messageCharacters">How much of each message to bring back, bounded.</param>
    /// <param name="limit">The page's size, bounded.</param>
    /// <param name="maxLimit">The bound on <paramref name="limit" />: the module's row cap for a page, and the grouped view's window for the read that feeds it.</param>
    public static FisherStatement? BuildPage(
        FisherSchema schema,
        string? tenantId,
        string? projectionName,
        string? shardName,
        FisherDeadLetterCursor? after,
        int messageCharacters,
        int limit,
        int maxLimit = FisherSqlText.MaxRows)
    {
        ArgumentNullException.ThrowIfNull(schema);

        if (!Usable(schema.DeadLetters))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, schema, messageCharacters);
        writer.Line("where 1 = 1");
        AppendFilters(writer, schema.DeadLetters, tenantId, projectionName, shardName);

        if (after is not null)
        {
            writer.Append("  and (").Column(Alias, "timestamp").Append(", ").Column(Alias, "id").Append(") < (").Value(after.Timestamp).Append(", ").Value(after.Id).Line(")");
        }

        writer.Append("order by ").Column(Alias, "timestamp").Append(" desc, ").Column(Alias, "id").Line(" desc");
        writer.Append("limit ").Value(FisherSqlText.Limit(limit, maxLimit));

        return writer.Build();
    }

    /// <summary>
    /// One page of letters as the Dead letters page asks for it: newest first, narrowed by projection, shard, a part of the exception type's name and one event's sequence, and paged by an offset.
    /// </summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="tenantId">The tenant the letter was recorded for, or <see langword="null" />.</param>
    /// <param name="projectionName">A projection to keep, or <see langword="null" />.</param>
    /// <param name="shardName">A shard to keep, or <see langword="null" />.</param>
    /// <param name="exceptionContains">A part of the exception type's name, or <see langword="null" />. Matched as text by position, never as a pattern.</param>
    /// <param name="eventSequence">One event's sequence, or <see langword="null" />.</param>
    /// <param name="offset">How many letters to skip.</param>
    /// <param name="messageCharacters">How much of each message to bring back, bounded.</param>
    /// <param name="limit">The page's size, bounded.</param>
    public static FisherStatement? BuildList(
        FisherSchema schema,
        string? tenantId,
        string? projectionName,
        string? shardName,
        string? exceptionContains,
        long? eventSequence,
        int offset,
        int messageCharacters,
        int limit)
    {
        ArgumentNullException.ThrowIfNull(schema);

        if (!Usable(schema.DeadLetters))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, schema, messageCharacters);
        writer.Line("where 1 = 1");
        AppendFilters(writer, schema.DeadLetters, tenantId, projectionName, shardName);

        if (!string.IsNullOrEmpty(exceptionContains) && schema.DeadLetters.Has("exception_type"))
        {
            writer.Append("  and instr(lower(").Column(Alias, "exception_type").Append("), lower(").Value(exceptionContains).Line(")) > 0");
        }

        if (eventSequence is { } sequence)
        {
            writer.Append("  and ").Column(Alias, "event_sequence").Append(" = ").Value(sequence).Line("");
        }

        writer.Append("order by ").Column(Alias, "timestamp").Append(" desc, ").Column(Alias, "id").Line(" desc");
        writer.Append("limit ").Value(FisherSqlText.Limit(limit));

        if (offset > 0)
        {
            writer.Append(" offset ").Value(offset);
        }

        return writer.Build();
    }

    /// <summary>
    /// The newest letters with the columns a grouping needs and a message cut to <paramref name="messageCharacters" />, newest first, at most <paramref name="limit" />: the grouped view reads this
    /// and groups by projection, shard, exception type and the message's shape in the web process, as the other store's view does.
    /// </summary>
    public static FisherStatement? BuildGroupRows(FisherSchema schema, string? tenantId, int messageCharacters, int limit) =>
        BuildPage(schema, tenantId, projectionName: null, shardName: null, after: null, messageCharacters, limit, MaxGroupedLetters);

    /// <summary>One letter by id, for the scope's tenant when one is given: a letter of another tenant is not found.</summary>
    public static FisherStatement? BuildOne(FisherSchema schema, string id, string? tenantId, int messageCharacters)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(id);

        if (!Usable(schema.DeadLetters))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, schema, messageCharacters);
        writer.Append("where ").Column(Alias, "id").Append(" = ").Value(id).Line("");

        if (tenantId is not null && schema.DeadLetters.Has("tenant_id"))
        {
            writer.Append("  and ").Column(Alias, "tenant_id").Append(" = ").Value(tenantId).Line("");
        }

        writer.Append("limit 1");

        return writer.Build();
    }

    /// <summary>How many letters match, counted up to <paramref name="cap" />.</summary>
    public static FisherStatement? BuildCount(FisherSchema schema, string? tenantId, string? projectionName, string? shardName, int cap)
    {
        ArgumentNullException.ThrowIfNull(schema);

        if (!Usable(schema.DeadLetters))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Line("select count(*) as n from (").Append("select 1 from ").Append(schema.DeadLetters.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Line("where 1 = 1");
        AppendFilters(writer, schema.DeadLetters, tenantId, projectionName, shardName);
        writer.Append("limit ").Value(FisherSqlText.Limit(cap, int.MaxValue)).Append(")");

        return writer.Build();
    }

    /// <summary>Maps a row of a dead-letter read.</summary>
    public static FisherDeadLetterRow Read(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        string id = row.Text("id") ?? string.Empty;

        return new FisherDeadLetterRow(
            id,
            row.Text("projection_name") ?? string.Empty,
            row.Text("shard_name") ?? string.Empty,
            row.Long("event_sequence") ?? 0,
            row.Text("tenant_id"),
            row.Text("exception_type"),
            row.Text("exception_message"),
            row.Moment("timestamp"),
            row.Text("event_type"),
            new FisherDeadLetterCursor(row.Text("timestamp") ?? string.Empty, id));
    }

    private static bool Usable(FisherTableInfo table) => table.HasAll("id", "projection_name", "shard_name", "event_sequence", "timestamp");

    private static void Select(FisherStatementWriter writer, FisherSchema schema, int messageCharacters)
    {
        FisherTableInfo table = schema.DeadLetters;
        writer.Append("select ");

        foreach (string column in new[] { "id", "projection_name", "shard_name", "event_sequence", "tenant_id", "exception_type", "timestamp" })
        {
            if (table.Has(column))
            {
                writer.Column(Alias, column).Append(", ");
            }
        }

        if (table.Has("exception_message"))
        {
            writer.Append("substr(").Column(Alias, "exception_message").Append(", 1, ").Value(FisherSqlText.Limit(messageCharacters, MaxMessageCharacters)).Append(") as exception_message, ");
        }

        bool lookup = schema.Events.HasAll("seq_id", "type");

        if (lookup)
        {
            writer.Column(EventAlias, "type").Append(" as event_type");
        }
        else
        {
            writer.Append("null as event_type");
        }

        writer.Append("\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");

        if (lookup)
        {
            writer.Append("left join ").Append(schema.Events.Quoted).Append(" as ").Identifier(EventAlias).Append(" on ").Column(EventAlias, "seq_id").Append(" = ").Column(Alias, "event_sequence");

            if (schema.ConjoinedEvents && schema.Events.Has("tenant_id") && table.Has("tenant_id"))
            {
                writer.Append(" and (").Column(Alias, "tenant_id").Append(" is null or ").Column(EventAlias, "tenant_id").Append(" = ").Column(Alias, "tenant_id").Append(")");
            }

            writer.Line("");
        }
    }

    private static void AppendFilters(FisherStatementWriter writer, FisherTableInfo table, string? tenantId, string? projectionName, string? shardName)
    {
        if (tenantId is not null && table.Has("tenant_id"))
        {
            writer.Append("  and ").Column(Alias, "tenant_id").Append(" = ").Value(tenantId).Line("");
        }

        if (projectionName is not null)
        {
            writer.Append("  and ").Column(Alias, "projection_name").Append(" = ").Value(projectionName).Line("");
        }

        if (shardName is not null)
        {
            writer.Append("  and ").Column(Alias, "shard_name").Append(" = ").Value(shardName).Line("");
        }
    }
}
