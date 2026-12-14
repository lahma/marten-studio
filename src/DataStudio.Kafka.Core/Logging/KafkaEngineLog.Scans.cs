using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Core.Logging;

/// <summary>
/// The scan engine's log events, 9665 to 9676 (decision 11; 9675 is the payload rules' and 9676 the partitioner verification's in M3), 9679 (the record index, M5) and 9683 (a partition the driver stopped reading). They carry cluster keys, topics, partitions, offsets, counts, enum names and
/// exception type names, and never a predicate, a literal, a key, a header, a value, an owner or a user: the audit of a scan is the Kafka module's.
/// </summary>
internal static partial class KafkaEngineLog
{
    [LoggerMessage(EventId = 9665, Level = LogLevel.Debug, Message = "Scan {ScanId} on {Cluster}: {Topics} topics, {Partitions} partitions, about {Offsets} offsets, {Isolation}")]
    public static partial void ScanStarted(ILogger logger, Guid scanId, string cluster, int topics, int partitions, long offsets, string isolation);

    [LoggerMessage(EventId = 9666, Level = LogLevel.Debug, Message = "Scan {ScanId} on {Cluster} stopped ({Reason}): {Records} records, {Bytes} bytes, {Matches} matches, {Undecidable} undecidable, {ElapsedMilliseconds} ms")]
    public static partial void ScanStopped(
        ILogger logger, Guid scanId, string cluster, string reason, long records, long bytes, long matches, long undecidable, long elapsedMilliseconds);

    [LoggerMessage(EventId = 9667, Level = LogLevel.Debug, Message = "Data Studio refused a scan on {Cluster}: {Refusal}")]
    public static partial void ScanRefused(ILogger logger, string cluster, string refusal);

    [LoggerMessage(EventId = 9668, Level = LogLevel.Warning, Message = "Scan {ScanId} on {Cluster} failed: {ExceptionKind}")]
    public static partial void ScanFailed(ILogger logger, Guid scanId, string cluster, string exceptionKind);

    [LoggerMessage(EventId = 9669, Level = LogLevel.Debug, Message = "Scan {ScanId}: {Lost} offsets of {Topic} partition {Partition} were deleted while it read")]
    public static partial void OffsetsDeletedDuringScan(ILogger logger, Guid scanId, long lost, string topic, int partition);

    [LoggerMessage(EventId = 9670, Level = LogLevel.Debug, Message = "Scan {ScanId}: {Topic} partition {Partition} made no progress at offset {Position}")]
    public static partial void PartitionStalled(ILogger logger, Guid scanId, string topic, int partition, long position);

    [LoggerMessage(EventId = 9671, Level = LogLevel.Debug, Message = "Scan {ScanId} on {Cluster}: the group coordinator refused its group (no group ACL)")]
    public static partial void GroupCoordinatorRefused(ILogger logger, Guid scanId, string cluster);

    [LoggerMessage(EventId = 9672, Level = LogLevel.Debug, Message = "Decoder {Decoder} of {Topic} on {Cluster} threw {ExceptionKind}")]
    public static partial void DecoderFailed(ILogger logger, string decoder, string topic, string cluster, string exceptionKind);

    [LoggerMessage(EventId = 9673, Level = LogLevel.Debug, Message = "Scan {ScanId}'s consumer took {ElapsedMilliseconds} ms to close")]
    public static partial void ConsumerCloseSlow(ILogger logger, Guid scanId, long elapsedMilliseconds);

    [LoggerMessage(EventId = 9674, Level = LogLevel.Debug, Message = "Data Studio could not sample record sizes of {Topic} on {Cluster}: {Kind}")]
    public static partial void SampleFailed(ILogger logger, string topic, string cluster, string kind);

    [LoggerMessage(EventId = 9675, Level = LogLevel.Debug, Message = "Data Studio could not apply a {Kind} redaction rule to a value of {Topic} on {Cluster}: {Reason}, {ExceptionKind}")]
    public static partial void PayloadRuleNotApplied(ILogger logger, string kind, string topic, string cluster, string reason, string exceptionKind);

    [LoggerMessage(EventId = 9676, Level = LogLevel.Debug, Message = "Data Studio could not read a partitioner verification sample of {Topic} on {Cluster}: {Kind}")]
    public static partial void PartitionerSampleFailed(ILogger logger, string topic, string cluster, string kind);

    /// <summary>9683: a partition the driver stopped reading for good (<c>WireError.Failed.PartitionAbandoned</c>): logged at Warning the first time within ten minutes and at Debug afterwards (<c>KafkaLogOnce.WarningOrDebug</c>), once per cluster, topic, partition and code. Cluster, topic, partition and the driver's code name only.</summary>
    [LoggerMessage(EventId = 9683, Message = "Data Studio stopped reading {Topic}[{Partition}] of Kafka cluster {Cluster}: {Code}")]
    public static partial void PartitionUnreadable(ILogger logger, LogLevel level, string topic, int partition, string cluster, string code);

    /// <summary>9679: the host's record index (AGENTS.md D48) threw, timed out or could not be created, so the search read its whole window. The index's type, the cluster and the failure's type only: never the query, the literal or the message. Once per cluster per ten minutes.</summary>
    [LoggerMessage(EventId = 9679, Level = LogLevel.Debug, Message = "Data Studio's record index {Index} did not answer for cluster {Cluster}: {Kind}")]
    public static partial void RecordIndexNotAnswered(ILogger logger, string index, string cluster, string kind);
}
