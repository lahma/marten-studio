using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;

using Dekaf.Admin;
using Dekaf.Consumer;

using DataStudio.Kafka.Dekaf;

using DekafConsumerBuilder = Dekaf.ConsumerBuilder<string, byte[]>;
using DekafKafka = Dekaf.Kafka;
using DekafTopicPartition = Dekaf.TopicPartition;
using DekafTopicPartitionOffset = Dekaf.TopicPartitionOffset;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// AGENTS.md hard rule 17 at the IL, the Dekaf twin of <c>ForbiddenConfluentCallsTests</c>: DataStudio.Kafka.Dekaf never calls an API of Dekaf that creates, alters, deletes, commits,
/// subscribes, stores an offset, seeks, produces, begins a transaction, joins or names a group, adds an interceptor, sends a single-topic metadata request
/// (<c>DescribeTopicsAsync</c> creates the topic under Dekaf's defaults, SPIKE-310 Q1) or assigns without explicit offsets. Dekaf's <c>IAdminClient</c> carries its mutating calls on the same
/// interface as its reads, so this is the fence that keeps the facade a facade. The compiled methods are read (<c>GetMethodBody()</c>, then <c>Module.ResolveMethod</c> on each <c>call</c>,
/// <c>callvirt</c>, <c>newobj</c>, <c>ldftn</c> and <c>ldvirtftn</c> token, and <c>Module.ResolveMember</c> on each <c>ldtoken</c>), so a call in a lambda, a closure or an async state machine is
/// found, and so is a method group converted to a delegate; a comment that mentions a call is not. A token that cannot be resolved fails the test. The reflection entry points that could reach
/// a method by a name this scan never sees are closed by <c>Kafka_Dekaf_calls_no_reflection_entry_point</c>.
/// </summary>
public class ForbiddenDekafCallsTests
{
    /// <summary>Every name that writes, joins, seeks or lists groups, by the name of the member on any Dekaf type.</summary>
    private static readonly Regex ForbiddenNames = new(
        "^(Delete|Alter|IncrementalAlter|Elect|Remove|Update|Abort|Fence|Unregister|Expire|Renew|Commit|Store|Produce|Send|Subscribe|Unsubscribe|Seek|InitTransactions|BeginTransaction"
        + "|CreateTopics|CreatePartitions|CreateAcls|CreateDelegationToken|CreateProducer|CreateTransactional|AddRaftVoter|AddInterceptor|AddOffsets"
        + "|DescribeTopicsAsync|ListConsumerGroups|ListGroups|GetCommitted|WithGroup|WithOffsetCommit|WithEnableAutoCommit|WithInterceptor|WithAutoCommit|Unassign|Assign$)",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Dictionary<short, OpCode> OpCodesByValue = BuildOpCodes();

    [Fact]
    public void Kafka_Dekaf_calls_no_forbidden_dekaf_api()
    {
        List<string> found = [.. Offenders(typeof(DekafDriver).Assembly.GetTypes())];

        found.Should().BeEmpty("hard rule 17: a read never writes. Found: " + string.Join("; ", found));
    }

    /// <summary>
    /// Every Dekaf method or constructor the driver calls, by <c>Type.Member</c>, property accessors apart: a call to anything else fails <c>Kafka_Dekaf_calls_only_the_dekaf_members_it_uses_today</c>, so
    /// a new member (<c>ForceTerminateTransactionAsync</c>, <c>RegisterMetricForSubscription</c>, a mutating admin call, a builder option that changes what a client does) is a decision a reviewer
    /// sees in this list, and not a name a pattern had to think of. D37's overrides are what these calls are: the reads the wire makes and the builder settings of the consumer.
    /// </summary>
    private static readonly string[] AllowedDekafMembers =
    [
        "AdaptiveFetchSizingOptions..ctor()",
        "AdaptiveFetchSizingOptions.set_InitialFetchMaxBytes",
        "AdaptiveFetchSizingOptions.set_InitialPartitionFetchBytes",
        "AdaptiveFetchSizingOptions.set_MaxFetchMaxBytes",
        "AdaptiveFetchSizingOptions.set_MaxPartitionFetchBytes",
        "AdaptiveFetchSizingOptions.set_MinFetchMaxBytes",
        "AdaptiveFetchSizingOptions.set_MinPartitionFetchBytes",
        "AdminClient..ctor(AdminClientOptions, ILoggerFactory, MetadataOptions)",
        "AdminClient.DescribeConfigsAsync",
        "AdminClient.DescribeConsumerGroupsAsync",
        "AdminClient.DescribeTopicPartitionsAsync",
        "AdminClient.DisposeAsync",
        "AdminClient.ListConsumerGroupOffsetsAsync",
        "AdminClient.ListOffsetsAsync",
        "AdminClient.get_Metadata",
        "AdminClientBuilder.Build",
        "AdminClientBuilder.UseTls",
        "AdminClientBuilder.WithBootstrapServers",
        "AdminClientBuilder.WithClientId",
        "AdminClientBuilder.WithConnectionsMaxIdle",
        "AdminClientBuilder.WithLoggerFactory",
        "AdminClientBuilder.WithMetricsPush",
        "AdminClientBuilder.WithReconnectBackoff",
        "AdminClientBuilder.WithReconnectBackoffMax",
        "AdminClientBuilder.WithSaslPlain",
        "AdminClientBuilder.WithSaslScramSha256",
        "AdminClientBuilder.WithSaslScramSha512",
        "AdminClientOptions..ctor()",
        "AdminClientOptions.get_ApplicationMetrics",
        "AdminClientOptions.get_AwsMskIamConfig",
        "AdminClientOptions.get_BootstrapControllers",
        "AdminClientOptions.get_BootstrapResolveTimeoutMs",
        "AdminClientOptions.get_BootstrapServers",
        "AdminClientOptions.get_ClientDnsLookup",
        "AdminClientOptions.get_ClientId",
        "AdminClientOptions.get_ConnectionTimeout",
        "AdminClientOptions.get_ConnectionTimeoutMax",
        "AdminClientOptions.get_ConnectionsMaxIdleMs",
        "AdminClientOptions.get_EnableMetricsPush",
        "AdminClientOptions.get_EnableTcpKeepAlive",
        "AdminClientOptions.get_GssapiConfig",
        "AdminClientOptions.get_MetadataClusterCheckEnabled",
        "AdminClientOptions.get_MetadataRecoveryRebootstrapTriggerMs",
        "AdminClientOptions.get_MetadataRecoveryStrategy",
        "AdminClientOptions.get_OAuthBearerConfig",
        "AdminClientOptions.get_OAuthBearerToken",
        "AdminClientOptions.get_OAuthBearerTokenProvider",
        "AdminClientOptions.get_ReconnectBackoffMaxMs",
        "AdminClientOptions.get_ReconnectBackoffMs",
        "AdminClientOptions.get_RemoteCertificateValidationCallback",
        "AdminClientOptions.get_RequestTimeoutMs",
        "AdminClientOptions.get_RetryBackoffMaxMs",
        "AdminClientOptions.get_RetryBackoffMs",
        "AdminClientOptions.get_SaslCredentialProvider",
        "AdminClientOptions.get_SaslMechanism",
        "AdminClientOptions.get_SaslPassword",
        "AdminClientOptions.get_SaslScramMaxIterations",
        "AdminClientOptions.get_SaslScramTokenAuth",
        "AdminClientOptions.get_SaslUsername",
        "AdminClientOptions.get_TcpKeepAliveInterval",
        "AdminClientOptions.get_TcpKeepAliveRetryCount",
        "AdminClientOptions.get_TcpKeepAliveTime",
        "AdminClientOptions.get_TlsConfig",
        "AdminClientOptions.get_UseTls",
        "AdminClientOptions.set_ApplicationMetrics",
        "AdminClientOptions.set_AwsMskIamConfig",
        "AdminClientOptions.set_BootstrapControllers",
        "AdminClientOptions.set_BootstrapResolveTimeoutMs",
        "AdminClientOptions.set_BootstrapServers",
        "AdminClientOptions.set_ClientDnsLookup",
        "AdminClientOptions.set_ClientId",
        "AdminClientOptions.set_ConnectionTimeout",
        "AdminClientOptions.set_ConnectionTimeoutMax",
        "AdminClientOptions.set_ConnectionsMaxIdleMs",
        "AdminClientOptions.set_EnableMetricsPush",
        "AdminClientOptions.set_EnableTcpKeepAlive",
        "AdminClientOptions.set_GssapiConfig",
        "AdminClientOptions.set_MetadataClusterCheckEnabled",
        "AdminClientOptions.set_MetadataRecoveryRebootstrapTriggerMs",
        "AdminClientOptions.set_MetadataRecoveryStrategy",
        "AdminClientOptions.set_OAuthBearerConfig",
        "AdminClientOptions.set_OAuthBearerToken",
        "AdminClientOptions.set_OAuthBearerTokenProvider",
        "AdminClientOptions.set_ReconnectBackoffMaxMs",
        "AdminClientOptions.set_ReconnectBackoffMs",
        "AdminClientOptions.set_RemoteCertificateValidationCallback",
        "AdminClientOptions.set_RequestTimeoutMs",
        "AdminClientOptions.set_RetryBackoffMaxMs",
        "AdminClientOptions.set_RetryBackoffMs",
        "AdminClientOptions.set_SaslCredentialProvider",
        "AdminClientOptions.set_SaslMechanism",
        "AdminClientOptions.set_SaslPassword",
        "AdminClientOptions.set_SaslScramMaxIterations",
        "AdminClientOptions.set_SaslScramTokenAuth",
        "AdminClientOptions.set_SaslUsername",
        "AdminClientOptions.set_TcpKeepAliveInterval",
        "AdminClientOptions.set_TcpKeepAliveRetryCount",
        "AdminClientOptions.set_TcpKeepAliveTime",
        "AdminClientOptions.set_TlsConfig",
        "AdminClientOptions.set_UseTls",
        "BrokerNode.get_Host",
        "BrokerNode.get_NodeId",
        "BrokerNode.get_Port",
        "ClusterMetadata.GetBrokers",
        "ClusterMetadata.GetPartitionLeader",
        "ClusterMetadata.GetTopics",
        "ClusterMetadata.get_ClusterId",
        "ClusterMetadata.get_ControllerId",
        "ClusterMetadata.get_LastRefreshed",
        "CompressionCodecRegistry.IsSupported",
        "CompressionCodecRegistry.get_Default",
        "ConfigEntry.get_IsSensitive",
        "ConfigEntry.get_Name",
        "ConfigEntry.get_Value",
        "ConfigResource.Topic",
        "ConnectionOptions..ctor()",
        "ConnectionOptions.set_AwsMskIamConfig",
        "ConnectionOptions.set_ClientDnsLookup",
        "ConnectionOptions.set_ConnectionTimeout",
        "ConnectionOptions.set_ConnectionTimeoutMax",
        "ConnectionOptions.set_ConnectionsMaxIdleMs",
        "ConnectionOptions.set_EnableTcpKeepAlive",
        "ConnectionOptions.set_GssapiConfig",
        "ConnectionOptions.set_OAuthBearerConfig",
        "ConnectionOptions.set_OAuthBearerToken",
        "ConnectionOptions.set_OAuthBearerTokenProvider",
        "ConnectionOptions.set_ReconnectBackoff",
        "ConnectionOptions.set_ReconnectBackoffMax",
        "ConnectionOptions.set_RemoteCertificateValidationCallback",
        "ConnectionOptions.set_RequestTimeout",
        "ConnectionOptions.set_SaslCredentialProvider",
        "ConnectionOptions.set_SaslMechanism",
        "ConnectionOptions.set_SaslPassword",
        "ConnectionOptions.set_SaslScramMaxIterations",
        "ConnectionOptions.set_SaslScramTokenAuth",
        "ConnectionOptions.set_SaslUsername",
        "ConnectionOptions.set_TcpKeepAliveInterval",
        "ConnectionOptions.set_TcpKeepAliveRetryCount",
        "ConnectionOptions.set_TcpKeepAliveTime",
        "ConnectionOptions.set_TlsConfig",
        "ConnectionOptions.set_UseTls",
        "ConnectionPool..ctor(String, ConnectionOptions, ILoggerFactory, Int32)",
        "ConnectionPool.DisposeAsync",
        "ConsumeRawBatch.GetEnumerator",
        "ConsumeRawBatch.TryGetNextOffset",
        "ConsumeRawBatch.get_IsPartitionEof",
        "ConsumeRawBatch.get_Partition",
        "ConsumeRawBatch.get_PartitionEofOffset",
        "ConsumeRawBatch.get_Topic",
        "ConsumeRawRecord.get_Headers",
        "ConsumeRawRecord.get_IsKeyNull",
        "ConsumeRawRecord.get_IsValueNull",
        "ConsumeRawRecord.get_Key",
        "ConsumeRawRecord.get_LeaderEpoch",
        "ConsumeRawRecord.get_Offset",
        "ConsumeRawRecord.get_TimestampMs",
        "ConsumeRawRecord.get_TimestampType",
        "ConsumeRawRecord.get_Value",
        "ConsumerBuilder`2.Build",
        "ConsumerBuilder`2.UseTls",
        "ConsumerBuilder`2.WithAdaptiveConnections",
        "ConsumerBuilder`2.WithAdaptiveFetchSizing",
        "ConsumerBuilder`2.WithAllowAutoCreateTopics",
        "ConsumerBuilder`2.WithAutoOffsetReset",
        "ConsumerBuilder`2.WithBootstrapResolveTimeout",
        "ConsumerBuilder`2.WithBootstrapServers",
        "ConsumerBuilder`2.WithCheckCrcs",
        "ConsumerBuilder`2.WithClientId",
        "ConsumerBuilder`2.WithConnectionsMaxIdle",
        "ConsumerBuilder`2.WithConnectionsPerBroker",
        "ConsumerBuilder`2.WithDefaultApiTimeout",
        "ConsumerBuilder`2.WithFetchBufferMemory",
        "ConsumerBuilder`2.WithFetchMaxBytes",
        "ConsumerBuilder`2.WithIsolationLevel",
        "ConsumerBuilder`2.WithLoggerFactory",
        "ConsumerBuilder`2.WithMaxPartitionFetchBytes",
        "ConsumerBuilder`2.WithMetadataMaxAge",
        "ConsumerBuilder`2.WithMetricsPush",
        "ConsumerBuilder`2.WithPartitionEof",
        "ConsumerBuilder`2.WithPrefetchPipelineDepth",
        "ConsumerBuilder`2.WithQueuedMaxMessagesKbytes",
        "ConsumerBuilder`2.WithRebalanceListener",
        "ConsumerBuilder`2.WithReconnectBackoff",
        "ConsumerBuilder`2.WithReconnectBackoffMax",
        "ConsumerBuilder`2.WithSaslPlain",
        "ConsumerBuilder`2.WithSaslScramSha256",
        "ConsumerBuilder`2.WithSaslScramSha512",
        "ConsumerGroupOffsetResult.get_ErrorCode",
        "ConsumerGroupOffsetResult.get_Offset",
        "ConsumerGroupOffsetsResult.get_ErrorCode",
        "ConsumerGroupOffsetsResult.get_Offsets",
        "ConsumerOptions.get_GroupId",
        "ConsumerOptions.get_GroupInstanceId",
        "Enumerator.MoveNext",
        "Enumerator.get_Current",
        "GroupDescription.get_AssignorName",
        "GroupDescription.get_GroupEpoch",
        "GroupDescription.get_GroupId",
        "GroupDescription.get_Members",
        "GroupDescription.get_ProtocolData",
        "GroupDescription.get_State",
        "Header.get_IsValueNull",
        "Header.get_Key",
        "Header.get_Value",
        "IConsumerCommitConfiguration.get_HasConsumerGroup",
        "IConsumerPartitions.IncrementalAssign",
        "IConsumerPartitions.IncrementalUnassign",
        "IConsumerPartitions.Pause",
        "IConsumerPartitions.Resume",
        "IConsumerPositions.GetPosition",
        "IInitializableKafkaClient.InitializeAsync",
        "IKafkaConsumer`2.CloseAsync",
        "IKafkaConsumer`2.ConsumeRawBatchAsync",
        "IKafkaConsumer`2.get_Partitions",
        "IKafkaConsumer`2.get_Positions",
        "IKafkaConsumer`2.get_Subscription",
        "IKafkaConsumer`2.get_SubscriptionPattern",
        "Kafka.CreateAdminClient",
        "Kafka.CreateConsumer",
        "KafkaException.get_ErrorCode",
        "ListConsumerGroupOffsetsOptions..ctor()",
        "ListConsumerGroupOffsetsOptions.set_TimeoutMs",
        "ListConsumerGroupOffsetsSpec..ctor()",
        "ListConsumerGroupOffsetsSpec.set_TopicPartitions",
        "ListOffsetsOptions..ctor()",
        "ListOffsetsOptions.set_IsolationLevel",
        "ListOffsetsOptions.set_TimeoutMs",
        "ListOffsetsResultInfo.get_LeaderEpoch",
        "ListOffsetsResultInfo.get_Offset",
        "ListOffsetsResultInfo.get_Timestamp",
        "LogTruncationException.get_TruncationOffsets",
        "Lz4CompressionExtensions.AddLz4",
        "MemberDescription.get_Assignment",
        "MemberDescription.get_ClientHost",
        "MemberDescription.get_ClientId",
        "MemberDescription.get_MemberId",
        "MemberDescription.get_TargetAssignment",
        "MetadataManager..ctor(IConnectionPool, IEnumerable`1<String>, MetadataOptions, ILogger`1<MetadataManager>)",
        "MetadataManager.DisposeAsync",
        "MetadataManager.InitializeAsync",
        "MetadataManager.RefreshMetadataAsync",
        "MetadataManager.get_Metadata",
        "MetadataOptions..ctor()",
        "MetadataOptions.set_AllowAutoTopicCreation",
        "MetadataOptions.set_BootstrapResolveTimeoutMs",
        "MetadataOptions.set_ClientDnsLookup",
        "MetadataOptions.set_EnableBackgroundRefresh",
        "MetadataOptions.set_MetadataClusterCheckEnabled",
        "MetadataOptions.set_MetadataRecoveryRebootstrapTriggerMs",
        "MetadataOptions.set_MetadataRecoveryStrategy",
        "MetadataOptions.set_RetryBackoffMaxMs",
        "MetadataOptions.set_RetryBackoffMs",
        "PartitionInfo.get_IsrNodes",
        "PartitionInfo.get_LeaderId",
        "PartitionInfo.get_PartitionIndex",
        "PartitionInfo.get_ReplicaNodes",
        "SnappyCompressionExtensions.AddSnappy",
        "TlsConfig..ctor()",
        "TlsConfig.set_CaCertificateCollection",
        "TopicDescription.get_ErrorCode",
        "TopicDescription.get_IsInternal",
        "TopicDescription.get_Name",
        "TopicDescription.get_Partitions",
        "TopicDescription.get_TopicAuthorizedOperations",
        "TopicInfo.get_ErrorCode",
        "TopicInfo.get_Name",
        "TopicInfo.get_Partitions",
        "TopicPartition..ctor(String, Int32)",
        "TopicPartition.get_Partition",
        "TopicPartition.get_Topic",
        "TopicPartitionOffset..ctor(String, Int32, Int64)",
        "TopicPartitionOffset.get_Offset",
        "TopicPartitionOffset.get_Partition",
        "TopicPartitionOffset.get_Topic",
        "TopicPartitionOffsetSpec..ctor()",
        "TopicPartitionOffsetSpec.set_Spec",
        "TopicPartitionOffsetSpec.set_Timestamp",
        "TopicPartitionOffsetSpec.set_TopicPartition",
        "ZstdCompressionExtensions.AddZstd",
    ];

    [Fact]
    public void Kafka_Dekaf_calls_only_the_dekaf_members_it_uses_today()
    {
        // Constructors and property accessors are members too: a client built with a group id, or without the metadata options that turn auto-creation off, is one `new` and one `init` away.
        string[] used = [.. CalledDekafMethods(typeof(DekafDriver).Assembly.GetTypes()).Select(Member).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        used.Except(AllowedDekafMembers, StringComparer.Ordinal).Should().BeEmpty(
            "hard rule 17: the driver names only the Dekaf members this list names, constructors (`Type..ctor`) and accessors (`get_X`, `set_X`) included. Add a member here only after reading what it sends. Not on the list: "
            + string.Join(", ", used.Except(AllowedDekafMembers, StringComparer.Ordinal)));
        AllowedDekafMembers.Except(used, StringComparer.Ordinal).Should().BeEmpty("a member nobody calls is taken off the list");
    }

    [Fact]
    public void The_allow_list_catches_a_member_that_is_not_on_it()
    {
        // Anti-vacuity: the fixture's calls are on no list, and the scan names every one of them.
        string[] used = [.. CalledDekafMethods(WithNested(typeof(Fixture))).Select(Member).Distinct(StringComparer.Ordinal)];

        used.Except(AllowedDekafMembers, StringComparer.Ordinal).Should().Contain(static x => x.EndsWith(".DeleteConsumerGroupsAsync", StringComparison.Ordinal))
            .And.Contain(static x => x.EndsWith(".ForceTerminateTransactionAsync", StringComparison.Ordinal))
            .And.Contain(static x => x.EndsWith(".RegisterMetricForSubscription", StringComparison.Ordinal))
            .And.Contain(static x => x.StartsWith("KafkaConsumer`2..ctor(", StringComparison.Ordinal), "a consumer built directly, with its options")
            .And.Contain("ConsumerOptions.set_GroupId", "a group id set through an init accessor");
    }

    [Fact]
    public void Every_admin_client_the_driver_builds_is_built_with_the_metadata_options_that_turn_auto_creation_off()
    {
        // `new AdminClient(options)` is the same constructor as `new AdminClient(options, loggers, metadataOptions)` with two arguments left out, so the member list cannot tell them apart: the method
        // that builds one must also read DekafAdminBuild.Metadata, which has exactly two producers, DekafAdminSettings.ToMetadataOptions (a cluster with no callback) and DekafCallbackCheck's own (a cluster
        // with one), and both set AllowAutoTopicCreation = false (asserted below, and by the driver's tests).
        List<string> offenders = [.. AdminClientsBuiltWithoutTheOverride(typeof(DekafDriver).Assembly.GetTypes())];

        offenders.Should().BeEmpty("hard rule 17: an admin client with Dekaf's default metadata options creates a topic it is asked about. Found: " + string.Join("; ", offenders));
        AdminClientsBuiltWithoutTheOverride(WithNested(typeof(Fixture))).Should().NotBeEmpty("the scan sees the fixture's `new AdminClient(options)`, which has no metadata options");

        foreach (MethodInfo producer in new[]
        {
            typeof(DataStudio.Kafka.Dekaf.Wire.DekafAdminSettings).GetMethod(nameof(DataStudio.Kafka.Dekaf.Wire.DekafAdminSettings.ToMetadataOptions))!,
            typeof(DataStudio.Kafka.Dekaf.Wire.DekafCallbackCheck).GetMethod("MetadataOf", BindingFlags.NonPublic | BindingFlags.Static)!,
        })
        {
            CalledMethods(producer, []).Select(static x => x.DeclaringType!.Name + "." + x.Name).Should().Contain("MetadataOptions.set_AllowAutoTopicCreation", producer.Name + " turns auto-creation off");
        }
    }

    private static IEnumerable<string> AdminClientsBuiltWithoutTheOverride(IEnumerable<Type> types)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (Type type in types)
        {
            foreach (MethodBase method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                MethodBase[] calls = [.. CalledMethods(method, [])];

                if (calls.Any(static x => x.IsConstructor && x.DeclaringType == typeof(AdminClient)) && !calls.Any(static x => x.Name == "get_Metadata" && x.DeclaringType == typeof(DataStudio.Kafka.Dekaf.Wire.DekafAdminBuild)))
                {
                    yield return type.Name + "." + method.Name;
                }
            }
        }
    }

    [Fact]
    public void Every_client_the_driver_builds_turns_client_telemetry_off()
    {
        // D37, "no metrics push" (310-F; Dekaf 1.30.0, thomhurst/Dekaf#4221): Dekaf starts a KIP-714 telemetry manager in every client unless told not to, and the member list cannot tell `new AdminClient(options, ...)`
        // with options that say so from options that do not. So a method that builds an admin client must read DekafAdminBuild.Options, which has two producers: DekafAdminSettings.ToOptions, whose body sets
        // AdminClientOptions.EnableMetricsPush (to DekafAdminSettings.MetricsPush, which DekafOverridesTests pins to false), and DekafAdminSettings.CreateBuilder, which calls WithMetricsPush on the builder whose options
        // DekafCallbackCheck copies; a method that creates an admin or consumer builder must call WithMetricsPush on it. The fresh-metadata pool is a
        // ConnectionPool and a MetadataManager, which start no telemetry (a Dekaf client does), and so are no client to turn it off on.
        List<string> offenders = [.. ClientsBuiltWithTelemetry(typeof(DekafDriver).Assembly.GetTypes())];

        offenders.Should().BeEmpty("hard rule 17 and D37: a Dekaf client left with its defaults pushes the studio's client metrics to the cluster. Found: " + string.Join("; ", offenders));
        ClientsBuiltWithTelemetry(WithNested(typeof(TelemetryFixture))).Should().HaveCount(2, "the scan sees the fixture's admin client built with options that say nothing, and its consumer builder with no WithMetricsPush");

        MethodInfo toOptions = typeof(DataStudio.Kafka.Dekaf.Wire.DekafAdminSettings).GetMethod(nameof(DataStudio.Kafka.Dekaf.Wire.DekafAdminSettings.ToOptions))!;

        CalledMethods(toOptions, []).Select(static x => x.DeclaringType!.Name + "." + x.Name).Should().Contain("AdminClientOptions.set_EnableMetricsPush");
        CalledMethods(typeof(DataStudio.Kafka.Dekaf.Wire.DekafAdminSettings).GetMethod(nameof(DataStudio.Kafka.Dekaf.Wire.DekafAdminSettings.CreateBuilder))!, []).Select(static x => x.Name).Should().Contain("WithMetricsPush");
    }

    private static IEnumerable<string> ClientsBuiltWithTelemetry(IEnumerable<Type> types)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (Type type in types)
        {
            foreach (MethodBase method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                MethodBase[] calls = [.. CalledMethods(method, [])];

                if (calls.Any(static x => x.IsConstructor && x.DeclaringType == typeof(AdminClient)) && !calls.Any(static x => x.Name == "get_Options" && x.DeclaringType == typeof(DataStudio.Kafka.Dekaf.Wire.DekafAdminBuild)))
                {
                    yield return type.Name + "." + method.Name + " builds an admin client with options that are not DekafAdminBuild.Options";
                }

                if (calls.Any(static x => x.Name == "CreateAdminClient" && x.DeclaringType == typeof(DekafKafka)) && !calls.Any(static x => x.Name == "WithMetricsPush"))
                {
                    yield return type.Name + "." + method.Name + " creates an admin builder and never calls WithMetricsPush";
                }

                if (calls.Any(static x => x.Name == "CreateConsumer" && x.DeclaringType == typeof(DekafKafka)) && !calls.Any(static x => x.Name == "WithMetricsPush"))
                {
                    yield return type.Name + "." + method.Name + " creates a consumer builder and never calls WithMetricsPush";
                }
            }
        }
    }

    [Fact]
    public void The_only_private_members_of_dekaf_the_driver_reaches_are_the_three_accessors_of_one_class()
    {
        // 360-C decision 1: the driver reads Dekaf's built options in one place, DekafBuiltOptions, until a public view exists (thomhurst/Dekaf#4268). Each private read is an [UnsafeAccessor] (no reflection call, which
        // the test above forbids by name), so the set of accessors in the assembly is the set of private members it reaches.
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        List<string> accessors = [];

        foreach (Type type in typeof(DekafDriver).Assembly.GetTypes())
        {
            foreach (MethodInfo method in type.GetMethods(all))
            {
                foreach (System.Runtime.CompilerServices.UnsafeAccessorAttribute attribute in method.GetCustomAttributes<System.Runtime.CompilerServices.UnsafeAccessorAttribute>())
                {
                    accessors.Add(type.Name + "." + method.Name + " -> " + attribute.Kind + " " + attribute.Name);
                }
            }
        }

        accessors.Order(StringComparer.Ordinal).Should().Equal(
            "DekafBuiltOptions.AdminOptionsOf -> Field _options",
            "DekafBuiltOptions.ConsumerOptionsOf -> Field _options",
            "DekafBuiltOptions.InterceptorsOf -> Method get_Interceptors");
    }

    [Fact]
    public void No_method_token_of_Kafka_Dekaf_goes_unresolved()
    {
        List<string> unresolved = [];

        _ = CalledMethodsOf(typeof(DekafDriver).Assembly.GetTypes(), unresolved).ToList();

        unresolved.Should().BeEmpty("a token the scan could not resolve is a call it did not see");
    }

    [Fact]
    public void Kafka_Dekaf_calls_no_reflection_entry_point()
    {
        List<string> found = [.. ReflectionOffenders(typeof(DekafDriver).Assembly.GetTypes())];

        found.Should().BeEmpty("a forbidden Dekaf method could be reached through reflection, which the scan above cannot see. Found: " + string.Join("; ", found));
    }

    [Fact]
    public void Property_reflection_is_allowed_in_one_method_and_the_scan_finds_it_anywhere_else()
    {
        // Anti-vacuity for the guard: the fixture reads and writes a setting by name, and the scan names all three entry points; the check's own comparison is the one method that may, and it is found there as an exception.
        List<string> found = [.. ReflectionOffenders(WithNested(typeof(PropertyReflectionFixture)))];

        found.Should().Contain(static x => x.StartsWith("Type.GetProperties", StringComparison.Ordinal))
            .And.Contain(static x => x.StartsWith("PropertyInfo.GetValue", StringComparison.Ordinal))
            .And.Contain(static x => x.StartsWith("PropertyInfo.SetValue", StringComparison.Ordinal))
            .And.Contain(static x => x.StartsWith("FieldInfo.GetValue", StringComparison.Ordinal))
            .And.Contain(static x => x.StartsWith("FieldInfo.SetValue", StringComparison.Ordinal))
            .And.Contain(static x => x.StartsWith("TypeInfo.get_DeclaredFields", StringComparison.Ordinal))
            .And.Contain(static x => x.StartsWith("TypeInfo.GetDeclaredField", StringComparison.Ordinal))
            .And.Contain(static x => x.StartsWith("RuntimeReflectionExtensions.GetRuntimeFields", StringComparison.Ordinal))
            .And.Contain(static x => x.StartsWith("RuntimeReflectionExtensions.GetRuntimeField (", StringComparison.Ordinal));

        typeof(DataStudio.Kafka.Dekaf.Wire.DekafCallbackCheck).GetMethod("FirstDifference", BindingFlags.NonPublic | BindingFlags.Static).Should().NotBeNull("the one method the guard names exists");
        CalledMethods(typeof(DataStudio.Kafka.Dekaf.Wire.DekafCallbackCheck).GetMethod("FirstDifference", BindingFlags.NonPublic | BindingFlags.Static)!, []).Select(static x => x.Name).Should().Contain("GetProperties").And.Contain("GetValue")
            .And.NotContain("SetValue", "the check only reads");
    }

    [Fact]
    public void The_scan_reads_the_methods_it_is_meant_to_read()
    {
        // Anti-vacuity: the scan sees at least the Dekaf calls the driver really makes.
        List<string> calls = [.. CalledDekafMethods(typeof(DekafDriver).Assembly.GetTypes()).Select(Format)];

        calls.Should().Contain(static x => x.Contains("ListOffsetsAsync", StringComparison.Ordinal));
        calls.Should().Contain(static x => x.Contains("DescribeTopicPartitionsAsync", StringComparison.Ordinal));
        calls.Should().Contain(static x => x.Contains("DescribeConfigsAsync", StringComparison.Ordinal));
        calls.Should().Contain(static x => x.Contains("DescribeConsumerGroupsAsync", StringComparison.Ordinal));
        calls.Should().Contain(static x => x.Contains("ListConsumerGroupOffsetsAsync", StringComparison.Ordinal));
        calls.Should().Contain(static x => x.Contains("RefreshMetadataAsync", StringComparison.Ordinal), "the fresh metadata of D38");
    }

    [Fact]
    public void The_scan_finds_each_kind_of_forbidden_call_in_a_fixture()
    {
        List<string> found = [.. Offenders(WithNested(typeof(Fixture)))];

        foreach (string expected in new[]
        {
            "DeleteConsumerGroupsAsync", "DescribeTopicsAsync", "Assign(", "Seek(", "CommitAsync", "CreateProducer", "WithGroupId", "StoreOffset", "CreateTopicsAsync", "AlterConsumerGroupOffsetsAsync",
        })
        {
            found.Should().Contain(x => x.Contains(expected, StringComparison.Ordinal), "the fixture calls " + expected);
        }

        found.Should().NotContain(static x => x.Contains("IncrementalAssign", StringComparison.Ordinal), "an assign with explicit offsets is the one the reader makes");
        found.Should().NotContain(static x => x.Contains("ListOffsetsAsync", StringComparison.Ordinal), "a read is not forbidden");
    }

    [Fact]
    public void A_method_group_alone_is_found()
    {
        // Only the delegate conversion reaches CommitAsync here: the fixture never calls it.
        List<string> found = [.. Offenders([typeof(MethodGroupFixture)])];

        found.Should().Contain(static x => x.Contains("CommitAsync", StringComparison.Ordinal));
    }

    [Fact]
    public void A_method_named_only_by_an_expression_tree_is_found()
    {
        List<string> found = [.. Offenders([typeof(ExpressionFixture)])];

        found.Should().Contain(static x => x.Contains("CommitAsync", StringComparison.Ordinal));
    }

    /// <summary>A type and every type nested in it: an async method's body is in its state machine.</summary>
    private static IEnumerable<Type> WithNested(Type type) =>
        new[] { type }.Concat(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(WithNested));

    private static IEnumerable<string> Offenders(IEnumerable<Type> types)
    {
        foreach (MethodBase call in CalledDekafMethods(types))
        {
            if (IsForbidden(call))
            {
                yield return Format(call);
            }
        }
    }

    private static bool IsForbidden(MethodBase call)
    {
        string name = call.IsConstructor ? ".ctor" : call.Name;
        string type = call.DeclaringType!.Name;

        // A producer, a producer builder, or a transaction, by the type; and a name that writes, joins or seeks, by the member.
        if (type.Contains("Producer", StringComparison.Ordinal) || type.Contains("Transaction", StringComparison.Ordinal) || ForbiddenNames.IsMatch(name))
        {
            return true;
        }

        // An assign without explicit offsets would let Dekaf fetch the committed ones, which needs a group (and there is none): only IncrementalAssign(offsets) is made.
        return name == "IncrementalAssign" && !call.GetParameters().Any(static x => IsOffsets(x.ParameterType));
    }

    private static bool IsOffsets(Type type) =>
        type == typeof(DekafTopicPartitionOffset)
        || (type.IsGenericType && type.GetGenericArguments().Any(static x => x == typeof(DekafTopicPartitionOffset)));

    /// <summary>Every method or constructor of Dekaf a type's methods call, take a delegate to, or name with <c>ldtoken</c>.</summary>
    private static IEnumerable<MethodBase> CalledDekafMethods(IEnumerable<Type> types) =>
        CalledMethodsOf(types, []).Where(static x => x.DeclaringType?.Assembly.GetName().Name?.StartsWith("Dekaf", StringComparison.Ordinal) == true);

    private static IEnumerable<MethodBase> CalledMethodsOf(IEnumerable<Type> types, List<string> unresolved)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (Type type in types)
        {
            foreach (MethodBase method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                foreach (MethodBase called in CalledMethods(method, unresolved))
                {
                    yield return called;
                }
            }
        }
    }

    /// <summary>The one method of the driver that reads and writes settings by property reflection: the read-only check's comparison of a callback's options with a reference (<c>DekafCallbackCheck.FirstDifference</c>).</summary>
    private const string PropertyReflectionCaller = "DekafCallbackCheck.FirstDifference";

    private static IEnumerable<string> ReflectionOffenders(IEnumerable<Type> types)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (Type type in types)
        {
            foreach (MethodBase method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                foreach (string offender in ReflectionOffendersOf(method, allowedPropertyReflection: type.Name + "." + method.Name.Split('<')[0] == PropertyReflectionCaller))
                {
                    yield return offender;
                }
            }
        }
    }

    private static IEnumerable<string> ReflectionOffendersOf(MethodBase method, bool allowedPropertyReflection)
    {
        foreach (MethodBase call in CalledMethods(method, []))
        {
            Type declaring = call.DeclaringType!;
            string name = call.Name;

            // Reading and writing a setting by name (GetProperties, then PropertyInfo.GetValue and SetValue) could reach a Dekaf member this scan never sees: one method may, the check's comparison, which reads.
            bool isPropertyReflection =
                (name == "GetProperties" && typeof(Type).IsAssignableFrom(declaring))
                || (name is "GetValue" or "SetValue" && typeof(PropertyInfo).IsAssignableFrom(declaring));

            if (isPropertyReflection && !allowedPropertyReflection)
            {
                yield return declaring.Name + "." + name + " (" + Format(call) + ") in " + method.DeclaringType!.Name + "." + method.Name;
                continue;
            }

            // A field read or written by name, or a FieldInfo obtained without Type.GetField: no method may, because the one private read the driver makes is an [UnsafeAccessor] (the test above names it).
            bool isFieldReflection =
                (name is "GetValue" or "SetValue" && typeof(FieldInfo).IsAssignableFrom(declaring))
                || (name is "get_DeclaredFields" or "GetDeclaredField" && typeof(TypeInfo).IsAssignableFrom(declaring))
                || (name is "GetRuntimeFields" or "GetRuntimeField" && declaring == typeof(RuntimeReflectionExtensions));

            if (isFieldReflection)
            {
                yield return declaring.Name + "." + name + " (" + Format(call) + ") in " + method.DeclaringType!.Name + "." + method.Name;
                continue;
            }

            bool isReflection =
                (name == "Invoke" && typeof(MethodBase).IsAssignableFrom(declaring))
                || (name == "DynamicInvoke" && typeof(Delegate).IsAssignableFrom(declaring))
                || (name == "CreateDelegate" && (typeof(Delegate).IsAssignableFrom(declaring) || typeof(MethodInfo).IsAssignableFrom(declaring)))
                || (name == "InvokeMember" && typeof(Type).IsAssignableFrom(declaring))
                || (name is "GetMethod" or "GetMethods" or "GetField" or "GetFields" or "GetProperty" or "GetMember" or "GetMembers" && typeof(Type).IsAssignableFrom(declaring))
                || (name == "Compile" && typeof(System.Linq.Expressions.LambdaExpression).IsAssignableFrom(declaring))
                || (name == "CreateInstance" && declaring == typeof(Activator));

            if (isReflection)
            {
                yield return declaring.Name + "." + name + " (" + Format(call) + ")";
            }
        }
    }

    /// <summary>A member as the allow-list names it: <c>Type.Method</c>, and for a constructor its parameter types too, because an overload that leaves out an argument (<c>new AdminClient(options)</c> has no metadata options) is not the one that was read.</summary>
    private static string Member(MethodBase method) =>
        method.DeclaringType!.Name + "." + method.Name + (method.IsConstructor ? "(" + string.Join(", ", method.GetParameters().Select(static x => Name(x.ParameterType))) + ")" : string.Empty);

    private static string Format(MethodBase method) =>
        method.DeclaringType!.Name + "." + (method.IsConstructor ? "ctor" : method.Name) + "(" + string.Join(", ", method.GetParameters().Select(static x => Name(x.ParameterType))) + ")";

    private static string Name(Type type) =>
        type.IsGenericType ? type.Name + "<" + string.Join(", ", type.GetGenericArguments().Select(Name)) + ">" : type.Name;

    internal static IEnumerable<MethodBase> CalledMethods(MethodBase method, List<string> unresolved)
    {
        byte[]? il = method.GetMethodBody()?.GetILAsByteArray();

        if (il is null)
        {
            yield break;
        }

        Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } ? method.DeclaringType.GetGenericArguments() : null;
        Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        int position = 0;

        while (position < il.Length)
        {
            OpCode opCode = il[position] == 0xFE
                ? OpCodesByValue[(short) (0xFE00 | il[position + 1])]
                : OpCodesByValue[il[position]];
            position += opCode.Size;

            int operandSize = opCode.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
                _ => 4,
            };

            bool isCall = opCode == OpCodes.Call || opCode == OpCodes.Callvirt || opCode == OpCodes.Newobj || opCode == OpCodes.Ldftn || opCode == OpCodes.Ldvirtftn;

            if (isCall || opCode == OpCodes.Ldtoken)
            {
                MethodBase? resolved = null;
                int token = BitConverter.ToInt32(il, position);

                try
                {
                    resolved = isCall
                        ? method.Module.ResolveMethod(token, typeArguments, methodArguments)
                        : method.Module.ResolveMember(token, typeArguments, methodArguments) as MethodBase;
                }
                catch (ArgumentException)
                {
                    unresolved.Add(method.DeclaringType?.FullName + "." + method.Name + " token 0x" + token.ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
                }

                if (resolved is not null)
                {
                    yield return resolved;
                }
            }

            position += operandSize;
        }
    }

    private static Dictionary<short, OpCode> BuildOpCodes()
    {
        Dictionary<short, OpCode> result = [];

        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is OpCode opCode)
            {
                result[opCode.Value] = opCode;
            }
        }

        return result;
    }

    /// <summary>What the scan has to find. Never called.</summary>
    private static class Fixture
    {
        public static async Task Calls(IAdminClient admin, IKafkaConsumer<byte[], byte[]> consumer, DekafConsumerBuilder builder, DekafTopicPartition partition)
        {
            await admin.DeleteConsumerGroupsAsync([]);
            await admin.DescribeTopicsAsync([]);
            await admin.CreateTopicsAsync([]);
            await admin.AlterConsumerGroupOffsetsAsync("g", []);
            await ((AdminClient) admin).ForceTerminateTransactionAsync("t");
            _ = new KafkaConsumer<byte[], byte[]>(new ConsumerOptions { BootstrapServers = ["b:9092"], GroupId = "g" }, null!, null!);
            _ = new AdminClient(new AdminClientOptions());
            _ = builder.RegisterMetricForSubscription(default!);
            consumer.Partitions.Assign(partition);
            consumer.Positions.Seek(new DekafTopicPartitionOffset("t", 0, 0));
            await consumer.CommitAsync();
            consumer.StoreOffset(new DekafTopicPartitionOffset("t", 0, 0));
            _ = DekafKafka.CreateProducer<byte[], byte[]>();
            _ = builder.WithGroupId("g");

            // Allowed: the one assign the reader makes, and a read.
            consumer.Partitions.IncrementalAssign([new DekafTopicPartitionOffset("t", 0, 0)]);
            await admin.ListOffsetsAsync([]);
        }
    }

    /// <summary>A setting read and written by name. Never called.</summary>
    private static class PropertyReflectionFixture
    {
        public static void Calls(object options)
        {
            foreach (PropertyInfo property in options.GetType().GetProperties())
            {
                property.SetValue(options, property.GetValue(options));
            }

            // A field, reached without Type.GetField.
            TypeInfo info = options.GetType().GetTypeInfo();

            foreach (FieldInfo field in info.DeclaredFields)
            {
                field.SetValue(options, field.GetValue(options));
            }

            _ = info.GetDeclaredField("x");
            _ = options.GetType().GetRuntimeFields().ToList();
            _ = options.GetType().GetRuntimeField("x");
        }
    }

    /// <summary>A client of each kind built with Dekaf's defaults, telemetry on. Never called.</summary>
    private static class TelemetryFixture
    {
        public static void Build()
        {
            _ = new AdminClient(new AdminClientOptions(), null, new global::Dekaf.Metadata.MetadataOptions());
            _ = DekafKafka.CreateConsumer<byte[], byte[]>();
        }
    }

    /// <summary>A delegate to a forbidden method with no direct call to it. Never called.</summary>
    private static class MethodGroupFixture
    {
        public static Func<ValueTask> Group(IKafkaConsumer<byte[], byte[]> consumer)
        {
            Func<CancellationToken, ValueTask> commit = consumer.CommitAsync;
            return () => commit(CancellationToken.None);
        }
    }

    /// <summary>A method named only by an expression tree, which loads its handle with ldtoken and never calls it. Never called.</summary>
    private static class ExpressionFixture
    {
        public static System.Linq.Expressions.Expression<Func<IKafkaConsumer<byte[], byte[]>, ValueTask>> Tree() => c => c.CommitAsync(CancellationToken.None);
    }
}
