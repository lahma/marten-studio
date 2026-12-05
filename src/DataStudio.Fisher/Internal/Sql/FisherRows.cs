using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Internal.Sql;

/// <summary>What one document row holds: the columns Fisher always writes, the ones an option adds, and every other column (a duplicated field, which is a generated column) as it was read.</summary>
/// <param name="Id">The id, as text (a Guid in lowercase canonical form, a number in digits).</param>
/// <param name="TenantId">The tenant, where the table is conjoined.</param>
/// <param name="Json">The document's JSON; <see langword="null" /> when a list read found it larger than the cap (<paramref name="JsonBytes" /> says how large).</param>
/// <param name="JsonBytes">The size of the JSON in bytes, as a list read reports it beside a value it capped; <see langword="null" /> for a read of one document, which brings the whole value.</param>
/// <param name="DotnetType">The CLR type name the document was written as.</param>
/// <param name="DocType">The hierarchy's type alias, where the table is a hierarchy.</param>
/// <param name="LastModified">When the row was last written.</param>
/// <param name="IsDeleted">Whether the row is soft deleted; <see langword="null" /> where the table does not soft-delete.</param>
/// <param name="DeletedAt">When it was soft deleted.</param>
/// <param name="GuidVersion">The optimistic-concurrency version, where the table has one.</param>
/// <param name="Revision">The numeric revision, where the table has one.</param>
/// <param name="CreatedAt">The metadata column of the same name, where enabled.</param>
/// <param name="CorrelationId">The metadata column of the same name, where enabled.</param>
/// <param name="CausationId">The metadata column of the same name, where enabled.</param>
/// <param name="LastModifiedBy">The metadata column of the same name, where enabled.</param>
/// <param name="Headers">The metadata column of the same name, where enabled.</param>
/// <param name="Columns">Every column not named above, in the table's order: the duplicated fields. A value is a <see cref="long" />, <see cref="double" />, <see cref="string" />, a <c>byte[]</c> or <see langword="null" />.</param>
internal sealed record FisherDocumentRow(
    string Id,
    string? TenantId,
    string? Json,
    long? JsonBytes,
    string? DotnetType,
    string? DocType,
    DateTimeOffset? LastModified,
    bool? IsDeleted,
    DateTimeOffset? DeletedAt,
    string? GuidVersion,
    long? Revision,
    DateTimeOffset? CreatedAt,
    string? CorrelationId,
    string? CausationId,
    string? LastModifiedBy,
    string? Headers,
    IReadOnlyList<KeyValuePair<string, object?>> Columns);

/// <summary>Where the next page of streams starts: after the stream whose three keys these are, in the order the page reads (newest first).</summary>
/// <param name="Timestamp">The stream's <c>timestamp</c> exactly as stored.</param>
/// <param name="TenantId">The stream's tenant.</param>
/// <param name="Id">The stream's id as stored.</param>
internal sealed record FisherStreamCursor(string Timestamp, string TenantId, string Id);

/// <summary>One row of <c>fi_streams</c>.</summary>
/// <param name="TenantId">The tenant (the default tenant's text where the store has no tenancy).</param>
/// <param name="Id">The stream's id as stored.</param>
/// <param name="Type">The aggregate type, where one was recorded.</param>
/// <param name="Version">The stream's last version.</param>
/// <param name="Timestamp">The last write.</param>
/// <param name="Created">When the stream was started.</param>
/// <param name="IsArchived">Whether the stream is archived.</param>
/// <param name="CompactedVersion">The version up to which the stream was compacted.</param>
/// <param name="Cursor">The stored keys this row sorts by, for the next page.</param>
internal sealed record FisherStreamRow(
    string TenantId,
    string Id,
    string? Type,
    long Version,
    DateTimeOffset? Timestamp,
    DateTimeOffset? Created,
    bool IsArchived,
    long CompactedVersion,
    FisherStreamCursor Cursor);

/// <summary>
/// One row of <c>fi_events</c>.
/// </summary>
/// <param name="SeqId">The global sequence.</param>
/// <param name="Id">The event's own id.</param>
/// <param name="StreamId">The stream's id as stored.</param>
/// <param name="Version">The version in its stream.</param>
/// <param name="Json">The body as JSON text - <see langword="null" /> for a binary event, whose <c>data</c> column holds only the placeholder, and for a JSON body a list read found larger than the cap.</param>
/// <param name="JsonBytes">The size of a JSON body in bytes, as a list read reports it beside a value it capped; <see langword="null" /> for a read of one event, and for a binary one.</param>
/// <param name="BinaryLength">The size in bytes of a binary event's body, or <see langword="null" /> when the event is a JSON one.</param>
/// <param name="Type">The event type's alias.</param>
/// <param name="Timestamp">When it was written.</param>
/// <param name="TenantId">The tenant.</param>
/// <param name="DotnetType">The CLR type name.</param>
/// <param name="CorrelationId">The metadata column of the same name.</param>
/// <param name="CausationId">The metadata column of the same name.</param>
/// <param name="Headers">The metadata column of the same name.</param>
/// <param name="UserName">The metadata column of the same name.</param>
/// <param name="IsArchived">Whether the event is archived.</param>
/// <param name="StreamType">The stream's aggregate type, where the read joined the stream.</param>
internal sealed record FisherEventRow(
    long SeqId,
    string Id,
    string StreamId,
    long Version,
    string? Json,
    long? JsonBytes,
    long? BinaryLength,
    string Type,
    DateTimeOffset? Timestamp,
    string? TenantId,
    string? DotnetType,
    string? CorrelationId,
    string? CausationId,
    string? Headers,
    string? UserName,
    bool IsArchived,
    string? StreamType)
{
    /// <summary>Whether the event's body is binary: shown as "binary body, N bytes", never as its placeholder JSON.</summary>
    public bool IsBinary => BinaryLength is not null;

    /// <summary>Whether a list read left the JSON out because it is larger than the cap.</summary>
    public bool IsOverCap => !IsBinary && Json is null && JsonBytes is not null;
}

/// <summary>One event type's line on the event types page.</summary>
/// <param name="Type">The type's alias.</param>
/// <param name="DotnetType">The CLR type name of its newest event.</param>
/// <param name="Count">How many events (archived ones included only when the read asked).</param>
/// <param name="FirstSeqId">The lowest sequence.</param>
/// <param name="LastSeqId">The highest sequence.</param>
/// <param name="FirstTimestamp">The oldest write.</param>
/// <param name="LastTimestamp">The newest write.</param>
internal sealed record FisherEventTypeRow(string Type, string? DotnetType, long Count, long FirstSeqId, long LastSeqId, DateTimeOffset? FirstTimestamp, DateTimeOffset? LastTimestamp);

/// <summary>One value of a tag type, with how many events carry it.</summary>
/// <param name="Value">The tag value as text.</param>
/// <param name="Events">How many events carry it.</param>
/// <param name="LastSeqId">The highest sequence of them.</param>
internal sealed record FisherTagValueRow(string Value, long Events, long LastSeqId);

/// <summary>One natural key of an aggregate.</summary>
/// <param name="TenantId">The tenant, where the table is conjoined.</param>
/// <param name="Value">The key as text.</param>
/// <param name="StreamId">The stream it names, as stored.</param>
internal sealed record FisherNaturalKeyRow(string? TenantId, string Value, string StreamId);

/// <summary>Where the next page of dead letters starts: after the letter whose keys these are, newest first.</summary>
/// <param name="Timestamp">The letter's <c>timestamp</c> exactly as stored.</param>
/// <param name="Id">The letter's id.</param>
internal sealed record FisherDeadLetterCursor(string Timestamp, string Id);

/// <summary>One row of <c>fi_dead_letters</c>, with its event's type where the event is still there.</summary>
/// <param name="Id">The letter's id.</param>
/// <param name="ProjectionName">The projection that could not apply the event.</param>
/// <param name="ShardName">The shard it ran on.</param>
/// <param name="EventSequence">The event's sequence.</param>
/// <param name="TenantId">The tenant the letter was recorded for.</param>
/// <param name="ExceptionType">The exception's type.</param>
/// <param name="ExceptionMessage">The exception's message, bounded by the read that asked for it.</param>
/// <param name="Timestamp">When it was recorded.</param>
/// <param name="EventType">The event's type alias, or <see langword="null" /> when the event is not in <c>fi_events</c>.</param>
/// <param name="Cursor">The stored keys this row sorts by, for the next page.</param>
internal sealed record FisherDeadLetterRow(
    string Id,
    string ProjectionName,
    string ShardName,
    long EventSequence,
    string? TenantId,
    string? ExceptionType,
    string? ExceptionMessage,
    DateTimeOffset? Timestamp,
    string? EventType,
    FisherDeadLetterCursor Cursor);

/// <summary>One row of <c>fi_event_progression</c>: a shard's position, and what the daemon recorded about it.</summary>
/// <param name="Name">The shard's name; <c>HighWaterMark</c> is the high-water row.</param>
/// <param name="LastSeqId">The last sequence the shard processed.</param>
/// <param name="LastUpdated">When the row was written.</param>
/// <param name="Heartbeat">The agent's last heartbeat.</param>
/// <param name="AgentStatus">The agent's status.</param>
/// <param name="PauseReason">Why it is paused.</param>
/// <param name="RunningOnNode">The node it runs on.</param>
/// <param name="FailureCategory">The failure's category.</param>
/// <param name="FailureEventType">The failing event's type.</param>
/// <param name="FailureEventTenantId">The failing event's tenant.</param>
/// <param name="WarningBehindThreshold">The warning threshold.</param>
/// <param name="CriticalBehindThreshold">The critical threshold.</param>
/// <param name="FailureEventSequence">The failing event's sequence.</param>
/// <param name="ParkedCount">How many identities are parked.</param>
/// <param name="Mode">The projection's mode.</param>
/// <param name="RebuildThreshold">The rebuild threshold.</param>
internal sealed record FisherProgressionRow(
    string Name,
    long LastSeqId,
    DateTimeOffset? LastUpdated,
    DateTimeOffset? Heartbeat,
    string? AgentStatus,
    string? PauseReason,
    string? RunningOnNode,
    string? FailureCategory,
    string? FailureEventType,
    string? FailureEventTenantId,
    long? WarningBehindThreshold,
    long? CriticalBehindThreshold,
    long? FailureEventSequence,
    long? ParkedCount,
    string? Mode,
    long? RebuildThreshold);

/// <summary>A row of a reader, read by column name: a column the statement did not select reads as <see langword="null" />.</summary>
internal sealed class FisherRecord
{
    private readonly SqliteDataReader reader;
    private readonly Dictionary<string, int> ordinals;

    /// <summary>Wraps a reader that is positioned on a row.</summary>
    internal FisherRecord(SqliteDataReader reader)
    {
        this.reader = reader;
        ordinals = new Dictionary<string, int>(reader.FieldCount, StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < reader.FieldCount; i++)
        {
            ordinals.TryAdd(reader.GetName(i), i);
        }
    }

    /// <summary>The names of the columns, in the statement's order.</summary>
    public IEnumerable<string> Names => Enumerable.Range(0, reader.FieldCount).Select(reader.GetName);

    /// <summary>The value of a column, or <see langword="null" /> for SQL <c>NULL</c> or a column the statement did not select.</summary>
    public object? Value(string column)
    {
        if (!ordinals.TryGetValue(column, out int i) || reader.IsDBNull(i))
        {
            return null;
        }

        // SQLite types the value, not the column: read it by the storage class the current row holds, with a typed getter.
        Type type = reader.GetFieldType(i);

        return type == typeof(long) ? reader.GetInt64(i)
            : type == typeof(double) ? reader.GetDouble(i)
            : type == typeof(byte[]) ? reader.GetFieldValue<byte[]>(i)
            : reader.GetString(i);
    }

    /// <summary>A column as text, whatever its storage class.</summary>
    public string? Text(string column) => Value(column) switch
    {
        null => null,
        string text => text,
        byte[] bytes => Convert.ToHexString(bytes),
        IFormattable number => number.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        object other => other.ToString(),
    };

    /// <summary>A column as a whole number.</summary>
    public long? Long(string column) => Value(column) switch
    {
        long whole => whole,
        double real => (long) real,
        string text when long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long parsed) => parsed,
        _ => null,
    };

    /// <summary>A column as a flag: any non-zero number.</summary>
    public bool? Flag(string column) => Long(column) is { } whole ? whole != 0 : null;

    /// <summary>A column as the moment Fisher wrote.</summary>
    public DateTimeOffset? Moment(string column) => FisherSqlText.ParseTimestamp(Text(column));
}

/// <summary>Runs a <see cref="FisherStatement" /> on a connection of the SQLite module's runner and reads every row before it returns.</summary>
internal static class FisherReads
{
    /// <summary>Reads every row of <paramref name="statement" /> with <paramref name="map" />; the reader is closed before this returns.</summary>
    public static List<T> Rows<T>(SqliteConnection connection, FisherStatement statement, Func<FisherRecord, T> map)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(map);

        using SqliteCommand command = statement.CreateCommand(connection);
        using SqliteDataReader reader = command.ExecuteReader();

        List<T> rows = [];
        FisherRecord? record = null;

        while (reader.Read())
        {
            record ??= new FisherRecord(reader);
            rows.Add(map(record));
        }

        return rows;
    }

    /// <summary>The first column of the first row, or <see langword="null" />.</summary>
    public static object? Scalar(SqliteConnection connection, FisherStatement statement)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(statement);

        using SqliteCommand command = statement.CreateCommand(connection);
        object? value = command.ExecuteScalar();

        return value is DBNull ? null : value;
    }

    /// <summary>Reads the file's columns by table (<see cref="FisherSchema.ActualColumnsStatement" />).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ActualColumns(SqliteConnection connection) =>
        FisherSchema.ActualColumns(Rows(connection, FisherSchema.ActualColumnsStatement(), static x => new KeyValuePair<string, string>(x.Text("table_name")!, x.Text("column_name")!)));
}
