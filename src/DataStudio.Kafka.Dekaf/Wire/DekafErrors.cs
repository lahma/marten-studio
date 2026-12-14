using Dekaf.Errors;

using DataStudio.Kafka.Core.Catalog;
using DataStudio.Kafka.Core.Wire;

using DekafErrorCode = Dekaf.Protocol.ErrorCode;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// The one table that turns Dekaf's errors into the engine's error values (D36, SPIKE-310 decision 13): by <c>ErrorCode</c> first and by exception type second, because
/// Dekaf raises one code as three types (an <see cref="AuthorizationException" />, a <see cref="GroupException" /> or a plain <see cref="KafkaException" />). Every Dekaf
/// exception is caught at the seam and mapped here, so nothing above it sees a Dekaf type.
/// </summary>
internal static class DekafErrors
{
    /// <summary>The code a call that ran into its deadline carries: Dekaf has no code for it, and a deadline cannot be told from an unreachable host.</summary>
    public const string DeadlineCode = KafkaAccessText.DeadlineCode;

    /// <summary>The code of a deadline on a cluster whose connection is TLS (<see cref="KafkaAccessText.DeadlineTlsCode" />): what the wire turns <see cref="DeadlineCode" /> into for such a cluster.</summary>
    public const string DeadlineTlsCode = KafkaAccessText.DeadlineTlsCode;

    /// <summary>The error a cluster's calls carry for a deadline: <see cref="DeadlineTlsCode" /> on a TLS connection, else the error as mapped.</summary>
    /// <param name="error">The mapped error.</param>
    /// <param name="useTls">Whether the cluster's admin connection is TLS.</param>
    public static WireError ForCluster(WireError error, bool useTls) =>
        useTls && error is WireError.Unavailable { UnavailableCode: DeadlineCode } ? new WireError.Unavailable(DeadlineTlsCode, Retriable: true) : error;

    /// <summary>The full name of the exception Dekaf's metadata manager throws when a refresh failed against every endpoint (internal in Dekaf, so matched by name).</summary>
    internal const string MetadataRefreshFailedTypeName = "Dekaf.Networking.MetadataRefreshFailedException";

    /// <summary>The code of a metadata refresh that failed against every endpoint after the first read: an outage, which is not a failure of the call.</summary>
    public const string MetadataRefreshFailedCode = "MetadataRefreshFailed";

    /// <summary>
    /// The code of a record batch that decompresses to more than the consumer's <c>MaxDecompressedBatchBytes</c> (<see cref="DekafConsumerSettings.MaxDecompressedBatchBytes" />, Dekaf 1.34.0): a failure of the
    /// partition the batch is in, not fatal (the other partitions are read on): the driver stops reading that partition, which the scan reports as could not be read, and the batch is neither read nor skipped. The words are <c>KafkaDekafText.BatchTooLarge</c>.
    /// </summary>
    public const string BatchTooLargeCode = "BatchTooLarge";

    /// <summary>The refusal of a broker older than Kafka 3.8, which has no DescribeTopicPartitions: the sentence the engine shows for <see cref="WireError.Unsupported" /> of this call.</summary>
    public const string NeedsKafka38 = "DescribeTopicPartitions: the Dekaf driver needs Kafka 3.8 or later";

    /// <summary>Maps an exception a call raised.</summary>
    /// <param name="exception">The exception.</param>
    /// <param name="call">The wire call it came from.</param>
    /// <param name="resourceName">The topic or group the call was about; the cluster's name for a cluster call.</param>
    /// <param name="partition">The partition, for an out-of-range error.</param>
    /// <param name="position">The position that was asked for, for an out-of-range error.</param>
    public static WireError Map(Exception exception, WireCall call, string? resourceName = null, WirePartition? partition = null, long? position = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            // A caller's own cancellation never gets here (the wire rethrows it); this is a deadline, or Dekaf's own cancellation of a call.
            OperationCanceledException => new WireError.Unavailable(DeadlineCode, Retriable: true),

            // A cluster's builder callback the read-only check refused (360-C): the admin read is unavailable, with the refusal's kind as its code, and trying again changes nothing.
            DekafCallbackRefusedException refused => new WireError.Unavailable(refused.Refusal.Code, Retriable: false),
            BrokerVersionException => new WireError.Unsupported(call == WireCall.DescribeTopics ? NeedsKafka38 : call.ToString()),
            _ when exception.GetType().FullName == MetadataRefreshFailedTypeName => new WireError.Unavailable(MetadataRefreshFailedCode, Retriable: true),
            KafkaTimeoutException or BootstrapResolutionException => new WireError.Unavailable(exception.GetType().Name, Retriable: true),
            AuthenticationException => new WireError.AuthenticationFailed(CodeOf(exception) ?? DekafErrorCode.SaslAuthenticationFailed.ToString()),

            // A batch over the bound: Dekaf's ConsumeException carries no error code and a SkipOffset (the offset after the batch, which this driver never seeks to), and its inner exception is internal to Dekaf.
            ConsumeException { SkipOffset: not null } => new WireError.Failed(BatchTooLargeCode, IsFatal: false, PartitionAbandoned: true),
            KafkaException { ErrorCode: { } code } => Map(code, call, resourceName, partition, position, IsCodecFailure(exception)),
            ConsumeException when IsCodecFailure(exception) => new WireError.Failed("UnsupportedCompressionType", IsFatal: true),
            _ => new WireError.Failed(exception.GetType().Name, IsFatal: false),
        };
    }

    /// <summary>Maps an error code a call returned as a value (a per-topic or per-partition code).</summary>
    /// <param name="code">The code.</param>
    /// <param name="call">The wire call it came from.</param>
    /// <param name="resourceName">The topic or group the call was about.</param>
    /// <param name="partition">The partition, for an out-of-range error.</param>
    /// <param name="position">The position that was asked for, for an out-of-range error.</param>
    /// <param name="codecFailure">Whether the failure is a missing codec: the consumer cannot go on, so the scan must end.</param>
    public static WireError Map(DekafErrorCode code, WireCall call, string? resourceName = null, WirePartition? partition = null, long? position = null, bool codecFailure = false)
    {
        string name = resourceName ?? string.Empty;
        string text = code.ToString();

        if (codecFailure || code == DekafErrorCode.UnsupportedCompressionType)
        {
            return new WireError.Failed(DekafErrorCode.UnsupportedCompressionType.ToString(), IsFatal: true);
        }

        return code switch
        {
            DekafErrorCode.TopicAuthorizationFailed => new WireError.NotAuthorized(
                call switch
                {
                    WireCall.Fetch => KafkaAclOperation.Read,
                    WireCall.DescribeConfigs => KafkaAclOperation.DescribeConfigs,
                    _ => KafkaAclOperation.Describe,
                },
                KafkaResourceType.Topic,
                name),
            DekafErrorCode.GroupAuthorizationFailed => new WireError.NotAuthorized(KafkaAclOperation.Describe, KafkaResourceType.Group, name),
            DekafErrorCode.ClusterAuthorizationFailed => new WireError.NotAuthorized(KafkaAclOperation.Describe, KafkaResourceType.Cluster, "kafka-cluster"),

            DekafErrorCode.SaslAuthenticationFailed
                or DekafErrorCode.IllegalSaslState
                or DekafErrorCode.UnsupportedSaslMechanism => new WireError.AuthenticationFailed(text),

            DekafErrorCode.UnsupportedVersion => new WireError.Unsupported(call.ToString()),

            DekafErrorCode.OffsetOutOfRange => new WireError.OffsetOutOfRange(partition ?? new WirePartition(name, -1), position),

            DekafErrorCode.UnknownTopicOrPartition or DekafErrorCode.UnknownTopicId => new WireError.NotFound(KafkaResourceType.Topic, name),
            DekafErrorCode.GroupIdNotFound => new WireError.NotFound(KafkaResourceType.Group, name),

            DekafErrorCode.LeaderNotAvailable
                or DekafErrorCode.NotLeaderOrFollower
                or DekafErrorCode.RequestTimedOut
                or DekafErrorCode.BrokerNotAvailable
                or DekafErrorCode.NetworkException
                or DekafErrorCode.KafkaStorageError
                or DekafErrorCode.CoordinatorNotAvailable
                or DekafErrorCode.NotCoordinator
                or DekafErrorCode.CoordinatorLoadInProgress
                or DekafErrorCode.FencedLeaderEpoch
                or DekafErrorCode.UnknownLeaderEpoch
                or DekafErrorCode.OffsetNotAvailable => new WireError.Unavailable(text, Retriable: true),

            _ => new WireError.Failed(text, IsFatal: false),
        };
    }

    /// <summary>The error code an exception carries, by name, or <see langword="null" />.</summary>
    /// <param name="exception">The exception.</param>
    public static string? CodeOf(Exception exception) => (exception as KafkaException)?.ErrorCode?.ToString();

    /// <summary>
    /// Whether a consume failure is a codec the process has not registered: Dekaf reports it as a <see cref="ConsumeException" /> whose inner exception chain ends in a
    /// <see cref="NotSupportedException" /> ("Compression type Lz4 is not supported. Please register the appropriate codec.", SPIKE-310 Q5).
    /// </summary>
    /// <param name="exception">The exception.</param>
    public static bool IsCodecFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is NotSupportedException)
            {
                return true;
            }
        }

        return false;
    }
}
