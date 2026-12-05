namespace DataStudio.Fisher.Internal.Sql;

/// <summary>
/// Reads of the progression table (<c>fi_event_progression</c>): every shard's row, one row, and the high-water mark (the row named <c>HighWaterMark</c>). The studio reads the table itself: asking
/// Fisher's own progress API would open the file and, on a file that was never created, create it.
/// </summary>
internal static class FisherProgressionQueries
{
    /// <summary>The name of the row that holds the high-water mark.</summary>
    internal const string HighWaterMarkName = "HighWaterMark";

    private const string Alias = "p";

    private static readonly string[] Wanted =
    [
        "name", "last_seq_id", "last_updated", "heartbeat", "agent_status", "pause_reason", "running_on_node", "failure_category", "failure_event_type",
        "failure_event_tenant_id", "warning_behind_threshold", "critical_behind_threshold", "failure_event_sequence", "parked_count", "mode", "rebuild_threshold",
    ];

    /// <summary>Every row, ordered by name.</summary>
    public static FisherStatement? BuildRows(FisherSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        if (!schema.Progression.HasAll("name", "last_seq_id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, schema.Progression);
        writer.Append("order by ").Column(Alias, "name");

        return writer.Build();
    }

    /// <summary>One row by name.</summary>
    public static FisherStatement? BuildRow(FisherSchema schema, string name)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(name);

        if (!schema.Progression.HasAll("name", "last_seq_id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        Select(writer, schema.Progression);
        writer.Append("where ").Column(Alias, "name").Append(" = ").Value(name).Line("");
        writer.Append("limit 1");

        return writer.Build();
    }

    /// <summary>The high-water mark: the last sequence of the row named <see cref="HighWaterMarkName" />, in a column <c>last_seq_id</c>; no row when the daemon never wrote one.</summary>
    public static FisherStatement? BuildHighWaterMark(FisherSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        if (!schema.Progression.HasAll("name", "last_seq_id"))
        {
            return null;
        }

        FisherStatementWriter writer = new();
        writer.Append("select ").Column(Alias, "last_seq_id").Append(" as last_seq_id\nfrom ").Append(schema.Progression.Quoted).Append(" as ").Identifier(Alias).Line("");
        writer.Append("where ").Column(Alias, "name").Append(" = ").Value(HighWaterMarkName).Line("");
        writer.Append("limit 1");

        return writer.Build();
    }

    /// <summary>Maps a row of a progression read.</summary>
    public static FisherProgressionRow Read(FisherRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new FisherProgressionRow(
            row.Text("name") ?? string.Empty,
            row.Long("last_seq_id") ?? 0,
            row.Moment("last_updated"),
            row.Moment("heartbeat"),
            row.Text("agent_status"),
            row.Text("pause_reason"),
            row.Text("running_on_node"),
            row.Text("failure_category"),
            row.Text("failure_event_type"),
            row.Text("failure_event_tenant_id"),
            row.Long("warning_behind_threshold"),
            row.Long("critical_behind_threshold"),
            row.Long("failure_event_sequence"),
            row.Long("parked_count"),
            row.Text("mode"),
            row.Long("rebuild_threshold"));
    }

    private static void Select(FisherStatementWriter writer, FisherTableInfo table)
    {
        writer.Append("select ");
        bool first = true;

        foreach (string column in Wanted)
        {
            if (!table.Has(column))
            {
                continue;
            }

            if (!first)
            {
                writer.Append(", ");
            }

            first = false;
            writer.Column(Alias, column);
        }

        writer.Append("\nfrom ").Append(table.Quoted).Append(" as ").Identifier(Alias).Line("");
    }
}
