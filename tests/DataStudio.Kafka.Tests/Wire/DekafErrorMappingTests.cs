using Dekaf.Errors;

using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;

using DekafErrorCode = Dekaf.Protocol.ErrorCode;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// The one table (<c>DekafErrors.Map</c>, SPIKE-310 decision 13): by <c>ErrorCode</c> first and by exception type second, so that the same code raised as an
/// <see cref="AuthorizationException" />, a <see cref="GroupException" /> or a plain <see cref="KafkaException" /> is one error value, and nothing above the seam sees a Dekaf type.
/// </summary>
public class DekafErrorMappingTests
{
    [Theory]
    [InlineData(DekafErrorCode.TopicAuthorizationFailed, "Fetch", "Read", "Topic")]
    [InlineData(DekafErrorCode.TopicAuthorizationFailed, "DescribeConfigs", "DescribeConfigs", "Topic")]
    [InlineData(DekafErrorCode.TopicAuthorizationFailed, "DescribeTopics", "Describe", "Topic")]
    [InlineData(DekafErrorCode.GroupAuthorizationFailed, "DescribeGroup", "Describe", "Group")]
    [InlineData(DekafErrorCode.ClusterAuthorizationFailed, "DescribeCluster", "Describe", "Cluster")]
    public void A_refused_ACL_is_not_authorized_with_the_operation_the_call_needed(DekafErrorCode code, string call, string operation, string type)
    {
        WireError error = DekafErrors.Map(code, Enum.Parse<WireCall>(call), "orders");

        error.Should().BeOfType<WireError.NotAuthorized>().Which.Should().Match<WireError.NotAuthorized>(
            x => x.Operation == Enum.Parse<KafkaAclOperation>(operation) && x.ResourceType == Enum.Parse<KafkaResourceType>(type));
    }

    [Fact]
    public void One_code_raised_as_three_exception_types_is_one_error()
    {
        WireError[] errors =
        [
            DekafErrors.Map(new AuthorizationException(DekafErrorCode.GroupAuthorizationFailed, "no"), WireCall.DescribeGroup, "g"),
            DekafErrors.Map(new GroupException(DekafErrorCode.GroupAuthorizationFailed, "FindCoordinator failed"), WireCall.DescribeGroup, "g"),
            DekafErrors.Map(new KafkaException(DekafErrorCode.GroupAuthorizationFailed, "no"), WireCall.DescribeGroup, "g"),
        ];

        errors.Distinct().Should().ContainSingle().Which.Should().Be(new WireError.NotAuthorized(KafkaAclOperation.Describe, KafkaResourceType.Group, "g"));
    }

    [Fact]
    public void A_credential_failure_is_an_authentication_failure_and_names_the_code()
    {
        DekafErrors.Map(new AuthenticationException(DekafErrorCode.SaslAuthenticationFailed, "bad"), WireCall.Metadata)
            .Should().Be(new WireError.AuthenticationFailed("SaslAuthenticationFailed"));
        DekafErrors.Map(new AuthenticationException("TLS handshake failed"), WireCall.Metadata)
            .Should().Be(new WireError.AuthenticationFailed("SaslAuthenticationFailed"));
        DekafErrors.Map(DekafErrorCode.UnsupportedSaslMechanism, WireCall.Metadata).Should().BeOfType<WireError.AuthenticationFailed>();
    }

    [Fact]
    public void An_offset_out_of_range_names_the_partition_and_the_position()
    {
        WirePartition partition = new("orders", 3);

        DekafErrors.Map(DekafErrorCode.OffsetOutOfRange, WireCall.Fetch, "orders", partition, 42).Should().Be(new WireError.OffsetOutOfRange(partition, 42));
        DekafErrors.Map(DekafErrorCode.OffsetOutOfRange, WireCall.Fetch, "orders").Should().Be(new WireError.OffsetOutOfRange(new WirePartition("orders", -1), null));
    }

    [Theory]
    [InlineData(DekafErrorCode.UnknownTopicOrPartition, "Topic")]
    [InlineData(DekafErrorCode.UnknownTopicId, "Topic")]
    [InlineData(DekafErrorCode.GroupIdNotFound, "Group")]
    public void An_unknown_resource_is_not_found(DekafErrorCode code, string type)
    {
        DekafErrors.Map(code, WireCall.DescribeTopics, "thing").Should().Be(new WireError.NotFound(Enum.Parse<KafkaResourceType>(type), "thing"));
    }

    [Theory]
    [InlineData(DekafErrorCode.LeaderNotAvailable)]
    [InlineData(DekafErrorCode.NotLeaderOrFollower)]
    [InlineData(DekafErrorCode.RequestTimedOut)]
    [InlineData(DekafErrorCode.BrokerNotAvailable)]
    [InlineData(DekafErrorCode.NetworkException)]
    [InlineData(DekafErrorCode.CoordinatorNotAvailable)]
    [InlineData(DekafErrorCode.NotCoordinator)]
    [InlineData(DekafErrorCode.CoordinatorLoadInProgress)]
    [InlineData(DekafErrorCode.OffsetNotAvailable)]
    public void A_cluster_that_did_not_answer_is_unavailable_and_retriable(DekafErrorCode code)
    {
        DekafErrors.Map(code, WireCall.ListOffsets, "orders").Should().Be(new WireError.Unavailable(code.ToString(), Retriable: true));
    }

    [Fact]
    public void Timeouts_and_a_name_that_does_not_resolve_are_unavailable()
    {
        DekafErrors.Map(new KafkaTimeoutException("Consumer API operation 'InitializeAsync' did not complete"), WireCall.Metadata)
            .Should().Be(new WireError.Unavailable("KafkaTimeoutException", Retriable: true));
        DekafErrors.Map(new BootstrapResolutionException(["nowhere.invalid:9092"], TimeSpan.FromSeconds(1)), WireCall.Metadata)
            .Should().Be(new WireError.Unavailable("BootstrapResolutionException", Retriable: true));
        DekafErrors.Map(new TaskCanceledException(), WireCall.Metadata).Should().Be(new WireError.Unavailable(DekafErrors.DeadlineCode, Retriable: true));
        DekafErrors.Map(new OperationCanceledException(), WireCall.Metadata).Should().Be(new WireError.Unavailable(DekafErrors.DeadlineCode, Retriable: true));
    }

    [Fact]
    public void A_broker_without_an_API_is_unsupported_and_a_Kafka_3_broker_says_what_the_driver_needs()
    {
        DekafErrors.Map(new BrokerVersionException("DescribeTopicPartitions"), WireCall.DescribeTopics)
            .Should().Be(new WireError.Unsupported(DekafErrors.NeedsKafka38));
        DekafErrors.Map(new BrokerVersionException("x"), WireCall.ListOffsets).Should().Be(new WireError.Unsupported("ListOffsets"));
        DekafErrors.Map(DekafErrorCode.UnsupportedVersion, WireCall.Metadata).Should().Be(new WireError.Unsupported("Metadata"));
        DekafErrors.NeedsKafka38.Should().Contain("Kafka 3.8 or later");
    }

    [Fact]
    public void Dekafs_internal_metadata_refresh_failure_still_exists_under_the_name_the_driver_matches_so_a_rename_fails_here_and_not_in_production()
    {
        Type.GetType(DekafErrors.MetadataRefreshFailedTypeName + ", Dekaf").Should().NotBeNull("the driver matches Dekaf's internal MetadataRefreshFailedException by its full name");
        DekafErrors.MetadataRefreshFailedTypeName.Should().Be("Dekaf.Networking.MetadataRefreshFailedException");
    }

    [Fact]
    public void An_outage_after_the_first_read_is_unavailable_and_not_a_failure_of_the_call()
    {
        // Dekaf throws it when every endpoint failed after the manager was initialized; its inner exception is the last endpoint's failure.
        Type type = Type.GetType(DekafErrors.MetadataRefreshFailedTypeName + ", Dekaf")!;
        Exception thrown = (Exception) Activator.CreateInstance(type, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, [new IOException("refused")], null)!;

        DekafErrors.Map(thrown, WireCall.Metadata).Should().Be(new WireError.Unavailable("MetadataRefreshFailed", Retriable: true));
        DekafErrors.Map(thrown, WireCall.ListOffsets, "orders").Should().Be(new WireError.Unavailable("MetadataRefreshFailed", Retriable: true));
        DekafErrors.Map(new InvalidOperationException("an invariant"), WireCall.Metadata).Should().BeOfType<WireError.Failed>("only Dekaf's own refresh failure is an outage");
    }

    [Fact]
    public void A_deadline_on_a_tls_cluster_carries_the_tls_code_and_on_any_other_the_plain_one()
    {
        WireError deadline = DekafErrors.Map(new OperationCanceledException(), WireCall.Metadata);

        deadline.Should().Be(new WireError.Unavailable("TimedOut", Retriable: true));
        DekafErrors.ForCluster(deadline, useTls: false).Should().Be(new WireError.Unavailable("TimedOut", Retriable: true));
        DekafErrors.ForCluster(deadline, useTls: true).Should().Be(new WireError.Unavailable("TimedOutTls", Retriable: true));
        DekafErrors.ForCluster(new WireError.Unavailable("MetadataRefreshFailed", Retriable: true), useTls: true).Should().Be(new WireError.Unavailable("MetadataRefreshFailed", Retriable: true), "only a deadline is changed");
        DekafErrors.ForCluster(new WireError.NotFound(KafkaResourceType.Topic, "t"), useTls: true).Should().Be(new WireError.NotFound(KafkaResourceType.Topic, "t"));
    }

    [Fact]
    public void A_missing_codec_ends_the_scan_instead_of_stalling_it()
    {
        ConsumeException missing = new("Failed to parse record batch", new NotSupportedException("Compression type Lz4 is not supported. Please register the appropriate codec."));

        DekafErrors.IsCodecFailure(missing).Should().BeTrue();
        DekafErrors.Map(missing, WireCall.Fetch, "orders").Should().Be(new WireError.Failed("UnsupportedCompressionType", IsFatal: true));
        DekafErrors.Map(DekafErrorCode.UnsupportedCompressionType, WireCall.Fetch, "orders").Should().Be(new WireError.Failed("UnsupportedCompressionType", IsFatal: true));
        DekafErrors.IsCodecFailure(new ConsumeException("plain")).Should().BeFalse();
    }

    [Fact]
    public void A_batch_that_decompresses_to_more_than_the_bound_is_a_failure_of_its_own_and_never_fatal()
    {
        ConsumeException tooLarge = DekafBuilt.BatchTooLarge("orders", 3, 100, 164);

        tooLarge.ErrorCode.Should().BeNull("Dekaf raises it with no error code, so it must not fall to the opaque type name");
        tooLarge.SkipOffset.Should().NotBeNull();
        DekafErrors.IsCodecFailure(tooLarge).Should().BeFalse("it is no missing codec, so it must not end the scan");
        DekafErrors.Map(tooLarge, WireCall.Fetch, "orders").Should().Be(new WireError.Failed("BatchTooLarge", IsFatal: false, PartitionAbandoned: true), "the driver stops reading the partition, and says so, so that the scan ends it Unreadable");
        DekafErrors.BatchTooLargeCode.Should().Be("BatchTooLarge");

        // Anti-vacuity: a consume failure with no skip offset is still the opaque one.
        DekafErrors.Map(new ConsumeException("plain"), WireCall.Fetch, "orders").Should().Be(new WireError.Failed("ConsumeException", IsFatal: false), "no other failure says a partition was abandoned");
    }

    [Fact]
    public void The_sentence_that_says_what_a_batch_over_the_bound_is_names_the_bound_the_driver_reads()
    {
        // The sentence is a constant of the words type, and the bound a constant of the settings: one says the other's number.
        DataStudio.Kafka.Dekaf.KafkaDekafText.BatchTooLarge.Should().Contain(DekafConsumerSettings.MaxDecompressedBatchBytes / (1024 * 1024) + " MiB");
    }

    [Fact]
    public void Anything_else_is_a_failure_named_by_its_code_or_its_type()
    {
        DekafErrors.Map(DekafErrorCode.InvalidRequest, WireCall.ListOffsets).Should().Be(new WireError.Failed("InvalidRequest", IsFatal: false));
        DekafErrors.Map(new InvalidOperationException("boom"), WireCall.Metadata).Should().Be(new WireError.Failed("InvalidOperationException", IsFatal: false));
        DekafErrors.CodeOf(new InvalidOperationException()).Should().BeNull();
    }
}
