using System.Globalization;

using DataStudio.Kafka.Core.Decoding;
using DataStudio.Kafka.Core.Windows;

namespace DataStudio.Kafka.Core;

internal static partial class KafkaEngineText
{
    /// <summary>The basis of the estimate of a live tail.</summary>
    public const string EstimateTail = "A live tail reads what arrives.";

    /// <summary>The basis of the estimate of a plan with no offsets to read.</summary>
    public const string EstimateNothing = "Nothing to read.";

    /// <summary>The basis of the estimate of a search whose text has errors.</summary>
    public const string EstimateNotEstimated = "Not estimated: the search text has errors.";

    /// <summary>The basis of an estimate when no topic's record size is known.</summary>
    /// <param name="offsets">The offsets the plan reads.</param>
    public static string EstimateSizeUnknown(long offsets) => string.Create(
        CultureInfo.InvariantCulture,
        $"About {offsets:N0} offsets (an upper bound: offsets are not records); the record size is unknown.");

    /// <summary>The basis of an estimate when every topic's record size was sampled.</summary>
    /// <param name="offsets">The offsets the plan reads.</param>
    /// <param name="bytesEach">The mean record size.</param>
    /// <param name="sample">The most records a sample reads.</param>
    public static string EstimateSampled(long offsets, long bytesEach, int sample) => string.Create(
        CultureInfo.InvariantCulture,
        $"About {offsets:N0} offsets (an upper bound: offsets are not records) of about {bytesEach:N0} bytes each, from a sample of at most {sample} records.");

    /// <summary>The basis of an estimate when some topics' record size is unknown.</summary>
    /// <param name="offsets">The offsets the plan reads.</param>
    /// <param name="topics">How many topics' size is unknown.</param>
    public static string EstimateSomeSizesUnknown(long offsets, int topics) => string.Create(
        CultureInfo.InvariantCulture,
        $"About {offsets:N0} offsets (an upper bound: offsets are not records); the size of {topics} topic(s) is unknown, so the bytes are a lower bound.");

    /// <summary>What the undecidable records of a scan or a tail could not be, for the line beside a negative: <c>12 records had a key that could not be read as text</c>.</summary>
    /// <param name="count">How many records.</param>
    /// <param name="reason">Why they could not be judged.</param>
    public static string UndecidableRecords(long count, KafkaUnknownReason reason) => count == 1
        ? UndecidableOneRecord(reason)
        : string.Create(CultureInfo.InvariantCulture, $"{count:N0} records {KafkaUnknownReasonText.Describe(reason, one: false)}");

    /// <summary>What one undecidable record could not be, for the line beside a negative.</summary>
    /// <param name="reason">Why it could not be judged.</param>
    public static string UndecidableOneRecord(KafkaUnknownReason reason) =>
        string.Create(CultureInfo.InvariantCulture, $"{1:N0} record {KafkaUnknownReasonText.Describe(reason, one: true)}");

    /// <summary>A search error of one topic's own search, as a scan over several topics shows it.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="message">The error's message.</param>
    public static string OnTopic(string topic, string message) => "on " + topic + ": " + message;

    /// <summary>What a key clause's verdict says when the topic is not pruned for a reason a visitor can act on.</summary>
    /// <param name="description">The verdict.</param>
    /// <param name="reason">Why every partition is read.</param>
    public static string VerdictNotPruned(string description, string? reason) => description + "; not pruned: " + reason;

    /// <summary>Why a topic is not pruned: it declares no partitioner.</summary>
    public const string NotPrunedNoPartitioner = "the topic declares no partitioner";

    /// <summary>Why a topic is not pruned: the search does not fix the key.</summary>
    public const string NotPrunedKeyNotFixed = "the search does not fix the key with = or in";

    /// <summary>Why a topic is not pruned: the visitor asked for every partition.</summary>
    public const string NotPrunedEveryPartitionAsked = "you asked to search every partition";

    /// <summary>Why a topic is not pruned: a JSON-string key's escapes differ between serializers.</summary>
    public const string NotPrunedKeyEscaped = "a JSON-string key with characters other than letters, digits, space and -_.:@ is escaped differently by different serializers";

    /// <summary>Why a topic is not pruned: the sample could not be read.</summary>
    public const string NotPrunedSampleNotReadable = "the sample could not be read";

    /// <summary>Why a topic is not pruned: the keys map to every partition.</summary>
    public const string NotPrunedKeysReachEveryPartition = "the keys the search names map to every partition of the topic, so there is nothing to skip";

    /// <summary>Why a topic is not pruned: the window is small.</summary>
    public const string NotPrunedSmallWindow = "the window has fewer than 400 offsets, so it is read whole";

    /// <summary>Why a topic is not pruned: the partitioner does not decide the partition of an empty key.</summary>
    /// <param name="partitioner">The partitioner's name.</param>
    public static string NotPrunedEmptyKey(string partitioner) => $"{partitioner} does not decide the partition of an empty key";

    /// <summary>Why a topic is not pruned: the partitioner does not decide the partition of every key the search names.</summary>
    /// <param name="partitioner">The partitioner's name.</param>
    public static string NotPrunedKeyUndecided(string partitioner) => $"{partitioner} does not decide the partition of every key the search names";

    /// <summary>Why a topic is not pruned: a sampled record is in a partition its key does not map to.</summary>
    /// <param name="partition">The partition the record is in.</param>
    /// <param name="offset">Its offset.</param>
    /// <param name="partitioner">The partitioner's name.</param>
    /// <param name="keyRedacted">Whether a rule masks the key, so that the partition it maps to is not named.</param>
    /// <param name="expected">The partition the partitioner maps the key to.</param>
    public static string NotPrunedMismatch(int partition, long offset, string partitioner, bool keyRedacted, int expected) => string.Create(
        CultureInfo.InvariantCulture,
        $"record {partition}/{offset} is in partition {partition}, and {partitioner} maps its key to {(keyRedacted ? "another partition" : "partition " + expected.ToString(CultureInfo.InvariantCulture))}");

    /// <summary>Why a topic is not pruned: the window holds too few keyed records to check.</summary>
    /// <param name="checkedRecords">How many were checked.</param>
    /// <param name="needed">How many are needed.</param>
    public static string NotPrunedTooFewKeys(int checkedRecords, int needed) => string.Create(
        CultureInfo.InvariantCulture,
        $"only {checkedRecords:N0} keyed records could be checked; at least {needed} are needed");

    /// <summary>Why a topic is not pruned: a partition gave no keyed record to check.</summary>
    /// <param name="partition">The partition.</param>
    public static string NotPrunedRangeWithoutKeys(int partition) => string.Create(CultureInfo.InvariantCulture, $"partition {partition} gave no keyed record to check");

    /// <summary>The verdict of a key clause that reads one partition.</summary>
    /// <param name="partitioner">The partitioner's name.</param>
    /// <param name="partition">The partition.</param>
    /// <param name="partitionCount">How many partitions the topic has.</param>
    /// <param name="checkedRecords">How many keyed records the sample checked.</param>
    public static string PruningOnePartition(string partitioner, int partition, int partitionCount, int checkedRecords) => string.Create(
        CultureInfo.InvariantCulture,
        $"one partition: {partitioner} maps the key to partition {partition} of {partitionCount} (verified on {checkedRecords:N0} records)");

    /// <summary>The verdict of a key clause that reads several partitions.</summary>
    /// <param name="partitions">The partitions, written as a list.</param>
    /// <param name="partitionCount">How many partitions the topic has.</param>
    /// <param name="partitioner">The partitioner's name.</param>
    /// <param name="checkedRecords">How many keyed records the sample checked.</param>
    public static string PruningSeveralPartitions(string partitions, int partitionCount, string partitioner, int checkedRecords) => string.Create(
        CultureInfo.InvariantCulture,
        $"pruned to partitions {partitions} of {partitionCount} ({partitioner}, verified on {checkedRecords:N0} records)");

    /// <summary>The sentence beside a result's negatives: what a pruned search did not read.</summary>
    /// <param name="one">Whether one partition was read.</param>
    /// <param name="partitions">The partitions, written as a list.</param>
    /// <param name="partitionCount">How many partitions the topic has.</param>
    /// <param name="topic">The topic.</param>
    /// <param name="partitioner">The partitioner's name.</param>
    /// <param name="checkedRecords">How many keyed records the sample checked.</param>
    public static string PruningCaveat(bool one, string partitions, int partitionCount, string topic, string partitioner, int checkedRecords) => string.Create(
        CultureInfo.InvariantCulture,
        $"This search read only {(one ? "partition" : "partitions")} {partitions} of {partitionCount} of {topic} ({partitioner}, verified on {checkedRecords:N0} records).");

    /// <summary>What the audit message adds for a pruned topic whose key is masked: how many partitions were read, never which.</summary>
    /// <param name="read">How many partitions were read.</param>
    /// <param name="partitionCount">How many partitions the topic has.</param>
    /// <param name="topic">The topic.</param>
    public static string PruningAuditMasked(int read, int partitionCount, string topic) => string.Create(
        CultureInfo.InvariantCulture,
        $"; pruned to {read} of {partitionCount} partitions of {topic}");

    /// <summary>What the audit message adds for a pruned topic.</summary>
    /// <param name="one">Whether one partition was read.</param>
    /// <param name="partitions">The partitions, written as a list.</param>
    /// <param name="topic">The topic.</param>
    public static string PruningAudit(bool one, string partitions, string topic) => string.Create(
        CultureInfo.InvariantCulture,
        $"; pruned to {(one ? "partition" : "partitions")} {partitions} of {topic}");

    /// <summary>The problem of a window whose times are not UTC.</summary>
    public const string WindowNotUtc = "The window's times must be UTC.";

    /// <summary>The problem of a window that ends before it starts.</summary>
    public const string WindowEndsBeforeStart = "The window must start before it ends.";

    /// <summary>The note of a window whose start retention or <c>DeleteRecords</c> removed.</summary>
    /// <param name="earliestAt">The time of the first retained record, when known.</param>
    /// <param name="earliestRetained">The log start.</param>
    public static string WindowRetentionGap(DateTimeOffset? earliestAt, long earliestRetained) => string.Create(
        CultureInfo.InvariantCulture,
        $"Records before {(earliestAt is { } at ? WindowNote.Time(at) : "offset " + earliestRetained.ToString(CultureInfo.InvariantCulture))} are gone (retention): the earliest retained record is offset {earliestRetained}");

    /// <summary>The note of a key search that reads only the partitions its key maps to.</summary>
    /// <param name="one">Whether one partition is read.</param>
    /// <param name="partitions">The partitions, written as a list.</param>
    /// <param name="topic">The topic.</param>
    /// <param name="partitioner">The partitioner's name.</param>
    /// <param name="checkedRecords">How many keyed records the sample checked.</param>
    public static string WindowPartitionsPruned(bool one, string partitions, string topic, string partitioner, int checkedRecords) => string.Create(
        CultureInfo.InvariantCulture,
        $"{(one ? "Only partition" : "Only partitions")} {partitions} of {topic} {(one ? "is" : "are")} read: {partitioner} maps the key to {(one ? "it" : "them")}, verified on {checkedRecords:N0} records of this window.");

    /// <summary>The note of a partition that stops at its last stable offset.</summary>
    /// <param name="lso">The last stable offset.</param>
    /// <param name="highWatermark">The high watermark.</param>
    public static string WindowStoppedAtLso(long lso, long highWatermark) => string.Create(
        CultureInfo.InvariantCulture,
        $"Stopped at offset {lso}: an open transaction holds offsets up to {highWatermark}. Include uncommitted records to read past it.");

    /// <summary>The note of a window that includes uncommitted records.</summary>
    public const string WindowIncludesUncommitted = "Includes uncommitted records: a record may belong to a transaction that is later aborted";

    /// <summary>The note of a <c>CreateTime</c> window that ends a margin past its end.</summary>
    /// <param name="margin">The margin.</param>
    /// <param name="endOffset">The end offset of the partition's range.</param>
    public static string WindowMarginRead(TimeSpan margin, long endOffset) => string.Create(
        CultureInfo.InvariantCulture,
        $"A record stamped more than {WindowNote.Span(margin)} before a later one is not found after offset {endOffset}");

    /// <summary>The note of a <c>CreateTime</c> window that is read with no margin.</summary>
    /// <param name="endOffset">The end offset of the partition's range.</param>
    public static string WindowNoMargin(long endOffset) => string.Create(
        CultureInfo.InvariantCulture,
        $"No margin is read past the window's end: a record stamped earlier than one before offset {endOffset} but appended after it is not found");

    /// <summary>The note of a window that reads the partitions its topics had when it was resolved.</summary>
    /// <param name="resolvedAt">When the window was resolved.</param>
    public static string WindowPartitionsFixed(DateTimeOffset resolvedAt) =>
        "A partition added after " + WindowNote.Time(resolvedAt) + " is not read: a window reads the partitions its topics had when it was resolved";

    /// <summary>The note of a partition added after a tail started.</summary>
    /// <param name="partition">The partition.</param>
    /// <param name="topic">The topic.</param>
    public static string WindowPartitionAddedToTail(int partition, string topic) => string.Create(
        CultureInfo.InvariantCulture,
        $"Partition {partition} of {topic} was added after the tail started; it is read from its end.");

    /// <summary>The note of a paused tail's cursor that lies past the end of its partition.</summary>
    /// <param name="partition">The partition.</param>
    /// <param name="topic">The topic.</param>
    /// <param name="highWatermark">Where it is read from.</param>
    public static string WindowTailPastEnd(int partition, string topic, long highWatermark) => string.Create(
        CultureInfo.InvariantCulture,
        $"Partition {partition} of {topic} is shorter than where the tail paused (recreated or truncated); it is read from offset {highWatermark}.");

    /// <summary>The note of a compacted topic.</summary>
    public const string WindowCompactedTopic = "Compacted topic: a time-window search can miss superseded keys and sees tombstones";

    /// <summary>The note of a window that reaches into tiered storage.</summary>
    public const string WindowTieredStorage = "Older records are in tiered storage: reading them is slower and may cost more";

    /// <summary>The note of a topic whose configuration could not be read.</summary>
    /// <param name="error">What the engine says of the error (<c>KafkaAccessText</c>).</param>
    public static string WindowConfigNotReadable(string error) =>
        error + ". The topic's timestamp type is assumed to be CreateTime, so a margin is read past the window's end";

    /// <summary>The note of a broker that does not support what the window would like to ask.</summary>
    /// <param name="api">What.</param>
    public static string WindowApiUnsupported(string api) => "This broker does not support " + api + ", so the window does not use it";
}
