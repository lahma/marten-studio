using DataStudio.Fisher.Services;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// The read time travel, the stepper and the compaction dialog's fold check make of one stream's events: whole bodies, binary bodies and every metadata column the file has, oldest first, in
/// pages that follow the version.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not the timeline's read.</b> The timeline (<see cref="FisherEventQueries.BuildStreamEvents" />) caps a body at the module's inline limit and brings a binary body back as its length. A fold runs
/// the projection's own code over the event as Fisher would hand it, so every body is read whole, with the bytes of a binary one and the metadata an <c>Apply</c> may read (the correlation and
/// causation ids, the headers, the user name); the page size and the caller's own limit bound the cost, never a cap on one body.
/// </para>
/// <para>
/// <b>Tenants.</b> The tenant is the scope's: a conjoined store is read for one tenant and refuses to run without one (the service asks which tenant first, N6), and under any other
/// tenancy a scope with a tenant folds only that tenant's events, as the timeline shows them. Archived events are never read: Fisher's own stream fetch does not return them.
/// </para>
/// </remarks>
internal static class FisherReplayQueries
{
    /// <summary>The most events one page of a replay holds.</summary>
    internal const int PageSize = 500;

    private const string Alias = "e";

    /// <summary>The columns every replay reads when the file has them, in the order they are selected.</summary>
    private static readonly string[] Columns =
    [
        "seq_id", "id", "stream_id", "version", "data", "type", "timestamp", "tenant_id", "dotnet_type", "is_archived",
        "correlation_id", "causation_id", "headers", "user_name", "data_binary",
    ];

    /// <summary>The columns without which an event cannot be folded at all.</summary>
    private static readonly string[] Required = ["seq_id", "id", "stream_id", "version", "data", "type", "timestamp"];

    /// <summary>One stream's events with a version above <paramref name="afterVersion" /> and, when given, up to <paramref name="throughVersion" />.</summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="streamId">The stream's id, typed (a Guid or a string, as the store's stream identity is).</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    /// <param name="afterVersion">Only versions above this are read; zero reads from the first.</param>
    /// <param name="throughVersion">The last version to read, or <see langword="null" /> for the end of the stream.</param>
    /// <param name="limit">The page's size, bounded.</param>
    /// <returns>The statement, or <see langword="null" /> when the file's events table is not there or lacks a column a fold needs.</returns>
    /// <exception cref="InvalidOperationException">The store is conjoined and no tenant was given: a stream is <c>(tenant_id, id)</c>, and one id may be two streams.</exception>
    public static FisherStatement? BuildReplayEvents(FisherSchema schema, object streamId, string? tenantId, long afterVersion, long? throughVersion, int limit)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(streamId);
        FisherTableInfo events = schema.Events;

        if (schema.ConjoinedEvents && tenantId is null)
        {
            throw new InvalidOperationException(FisherWords.StreamNeedsOneTenant);
        }

        if (!events.HasAll(Required))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ");
        writer.ColumnList(Alias, events, Columns);
        writer.Append("\nfrom ").Append(events.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Append("where ").Column(Alias, "stream_id").Append(" = ").Value(streamId).Line("");
        FisherEventQueries.AppendFilters(writer, schema, tenantId, type: null, includeArchived: false);

        if (afterVersion > 0)
        {
            writer.Append("  and ").Column(Alias, "version").Append(" > ").Value(afterVersion).Line("");
        }

        if (throughVersion is { } through)
        {
            writer.Append("  and ").Column(Alias, "version").Append(" <= ").Value(through).Line("");
        }

        writer.Append("order by ").Column(Alias, "version").Line("");
        writer.Append("limit ").Value(FisherSqlText.Limit(limit));

        return writer.Build();
    }

    /// <summary>
    /// The dead letters that name any of <paramref name="sequences" />, newest first: what the stepper shows beside the events of its window. Read as the dead-letter list reads them, and narrowed to the
    /// scope's tenant by the row's own <c>tenant_id</c>.
    /// </summary>
    /// <param name="schema">The file's tables.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    /// <param name="sequences">The window's event sequences.</param>
    /// <param name="limit">The most rows, bounded.</param>
    /// <returns>The statement, or <see langword="null" /> when the file has no dead-letter table or there is no sequence to ask about.</returns>
    public static FisherStatement? BuildDeadLettersOfEvents(FisherSchema schema, string? tenantId, IReadOnlyList<long> sequences, int limit)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(sequences);
        FisherTableInfo table = schema.DeadLetters;

        if (sequences.Count == 0 || !table.HasAll("id", "projection_name", "shard_name", "event_sequence", "timestamp"))
        {
            return null;
        }

        const string letter = "d";
        FisherStatementWriter writer = new();
        writer.Append("select ");
        writer.ColumnList(letter, table, ["id", "projection_name", "shard_name", "event_sequence", "tenant_id", "exception_type"]);

        if (table.Has("exception_message"))
        {
            writer.Append(", substr(").Column(letter, "exception_message").Append(", 1, ").Value(FisherDeadLetterQueries.MaxMessageCharacters).Append(") as ").Identifier("exception_message");
        }

        writer.Append("\nfrom ").Append(table.Quoted).Append(" as ").Identifier(letter).Line("");
        writer.Append("where ").Column(letter, "event_sequence").Append(" in (");

        for (int i = 0; i < sequences.Count; i++)
        {
            writer.Append(i == 0 ? string.Empty : ", ").Value(sequences[i]);
        }

        writer.Line(")");

        if (tenantId is not null && table.Has("tenant_id"))
        {
            writer.Append("  and ").Column(letter, "tenant_id").Append(" = ").Value(tenantId).Line("");
        }

        writer.Append("order by ").Column(letter, "timestamp").Append(" desc, ").Column(letter, "id").Line(" desc");
        writer.Append("limit ").Value(FisherSqlText.Limit(limit));

        return writer.Build();
    }
}
