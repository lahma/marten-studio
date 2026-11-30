using System.Globalization;

using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Windows;

namespace DataStudio.Kafka.Core;

internal static partial class KafkaEngineText
{
    /// <summary>The note of a record read that found no record at its offset (a compacted topic, a transaction marker or an aborted record).</summary>
    /// <param name="offset">The offset asked for.</param>
    public static string RecordNoneAtOffset(long offset) => string.Create(
        CultureInfo.InvariantCulture,
        $"No record at offset {offset}: the topic is compacted, or the offset holds a transaction marker or an aborted record. The nearest records are shown.");

    /// <summary>The note of a record read whose offset retention or <c>DeleteRecords</c> removed.</summary>
    /// <param name="offset">The offset asked for.</param>
    /// <param name="topic">The topic.</param>
    /// <param name="partition">The partition.</param>
    /// <param name="logStart">The earliest offset the partition still holds.</param>
    public static string RecordGone(long offset, string topic, int partition, long logStart) => string.Create(
        CultureInfo.InvariantCulture,
        $"Offset {offset} is gone: the earliest offset {topic}/{partition} still holds is {logStart} (retention or DeleteRecords removed the rest).");

    /// <summary>The note of a record read whose offset is at or past the end of the partition.</summary>
    /// <param name="offset">The offset asked for.</param>
    /// <param name="topic">The topic.</param>
    /// <param name="partition">The partition.</param>
    /// <param name="end">Where the partition ends.</param>
    public static string RecordNotWritten(long offset, string topic, int partition, long end) => string.Create(
        CultureInfo.InvariantCulture,
        $"Offset {offset} has not been written yet: {topic}/{partition} ends at offset {end}.");

    /// <summary>The note of a record read whose offset an open transaction holds.</summary>
    /// <param name="offset">The offset asked for.</param>
    /// <param name="lastStable">The last stable offset.</param>
    public static string RecordPastLastStable(long offset, long lastStable) => string.Create(
        CultureInfo.InvariantCulture,
        $"Offset {offset} is past the last stable offset {lastStable}: an open transaction holds it.");

    /// <summary>The note of a record read whose offset is not an offset.</summary>
    /// <param name="offset">The offset asked for.</param>
    public static string RecordNotAnOffset(long offset) => string.Create(CultureInfo.InvariantCulture, $"Offset {offset} is not an offset.");

    /// <summary>The note of a record read whose partition was not found or could not be described.</summary>
    /// <param name="partition">The partition asked for.</param>
    /// <param name="topic">The topic.</param>
    public static string RecordPartitionNotFound(int partition, string topic) => string.Create(
        CultureInfo.InvariantCulture,
        $"Partition {partition} of topic {topic} was not found, or this application's credentials cannot describe it.");

    /// <summary>The allowance that ran out, as a sentence names it: never the plan's capped value of the other one.</summary>
    /// <param name="scope">Whose allowance is spent, or <see langword="null" /> when it is not known.</param>
    /// <param name="bytesPerHour">What that allowance is.</param>
    public static string HourlyAllowance(KafkaBudgetScope? scope, long bytesPerHour) => scope switch
    {
        null => "your hourly allowance",
        KafkaBudgetScope.Cluster => $"your hourly allowance on this cluster of {KafkaRecordRead.Bytes(bytesPerHour)}",
        _ => $"your hourly allowance of {KafkaRecordRead.Bytes(bytesPerHour)}",
    };

    private static string Allowance(KafkaSpentBudget? spent) => spent is null ? HourlyAllowance(null, 0) : HourlyAllowance(spent.Scope, spent.BytesPerHour);

    /// <summary>What a visitor is told of a scan or a record read the engine refused to start.</summary>
    /// <param name="refusal">Why it was refused.</param>
    /// <param name="spent">The allowance that is spent, for an owner whose budget is.</param>
    public static string ScanRefusal(KafkaScanRefusal refusal, KafkaSpentBudget? spent) => refusal switch
    {
        KafkaScanRefusal.ProcessBusy => "The most searches this application runs at once are already running. Try again when one has finished.",
        KafkaScanRefusal.OwnerBusy => "Another search of yours is running, in this tab or another. Stop it, or wait for it to finish.",
        KafkaScanRefusal.OwnerBudgetSpent => $"You have read {Allowance(spent)}. It frees up as the hour rolls on.",
        KafkaScanRefusal.NeedsConfirmation => "This search needs your confirmation first.",
        KafkaScanRefusal.PredicateInvalid => "The search text has errors.",
        KafkaScanRefusal.ProfileForbids => "This cluster's profile forbids this.",
        _ => "The application is shutting down.",
    };

    /// <summary>What a visitor is told of a record read that stopped.</summary>
    /// <param name="reason">Why it stopped.</param>
    /// <param name="duration">The longest a record read runs, for a read that hit it.</param>
    /// <param name="spent">The allowance that is spent, for an owner whose budget is.</param>
    public static string RecordStop(KafkaScanStopReason reason, TimeSpan duration, KafkaSpentBudget? spent) => reason switch
    {
        KafkaScanStopReason.Deadline => $"Stopped after {WindowNote.Span(duration)}, the longest a record read runs.",
        KafkaScanStopReason.ByteBudget => "Stopped: the read reached the byte budget of a search.",
        KafkaScanStopReason.RecordBudget => "Stopped: the read reached the record budget of a search.",
        KafkaScanStopReason.OwnerBudget => $"Stopped: you have read {Allowance(spent)}.",
        KafkaScanStopReason.Cancelled or KafkaScanStopReason.CallerGone => "Stopped by you.",
        KafkaScanStopReason.Shutdown => "Stopped: the application is shutting down.",
        KafkaScanStopReason.Unavailable => "Stopped: the cluster stopped answering.",
        _ => "The read failed. The application's log has the reason.",
    };

    /// <summary>The basis of the estimate of a record read.</summary>
    public const string EstimateRecordRead = "A record read: at most 21 offsets.";
}
