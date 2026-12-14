using System.Reflection;

using Dekaf;
using Dekaf.Admin;
using Dekaf.Consumer;
using Dekaf.Networking;
using Dekaf.Security.Sasl;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Dekaf.Wire;

using Microsoft.Extensions.Logging.Abstractions;

using DekafBuilder = Dekaf.ConsumerBuilder<string, byte[]>;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// 360-C decisions 2, 3, 4 and 6 on the Dekaf driver's builders, with no broker, as 370-D leaves them (Dekaf 1.31.0's public views): a cluster's builder callback runs after the neutral connection and before the driver's
/// overrides, so every override wins, and the read-only check, which reads the built client through Dekaf's public views alone, refuses what would make a read write (a group id, an interceptor, a record filter,
/// other servers, a subscription), a callback that throws, Dekaf's own refusal of what it built (an offset reset for new partitions) and a built client that shows no view. A callback that only sets credentials, TLS,
/// timeouts and a proxy, deserializers the raw scan never calls, a rebalance listener, adaptive fetch sizing or a group instance id is allowed, because the driver replaces or bounds them last (REVIEW-360-C).
/// </summary>
public class DekafCallbackCheckTests
{
    private static KafkaNeutralEndpoint Side(Delegate? callback, KafkaSaslMechanism sasl = KafkaSaslMechanism.None) =>
        new("127.0.0.1:1", "host", UseTls: false, sasl, sasl == KafkaSaslMechanism.None ? null : "u", sasl == KafkaSaslMechanism.None ? null : "p") { ClientCallback = callback };

    private static DekafConsumerSettings Settings(Action<DekafBuilder>? callback, TimeSpan? timeout = null) =>
        DekafClientSettings.ConsumerProbe(Side(callback), null) with { ApiTimeout = timeout ?? TimeSpan.FromSeconds(10) };

    private static DekafRefusal? Check(Action<DekafBuilder> callback) => DekafCallbackCheck.CheckConsumer(Settings(callback), NullLoggerFactory.Instance);

    private sealed class Noop : IConsumerInterceptor<string, byte[]>
    {
        public ConsumeResult<string, byte[]> OnConsume(ConsumeResult<string, byte[]> result) => result;

        public void OnCommit(IReadOnlyList<TopicPartitionOffset> offsets)
        {
        }
    }

    private sealed class DropAll : IConsumerRecordFilter
    {
        public bool ShouldDeserialize(scoped in ConsumerRecordFilterContext context) => false;
    }

    private sealed class ThrowingKey : global::Dekaf.Serialization.IDeserializer<string>
    {
        public string Deserialize(ReadOnlyMemory<byte> data, global::Dekaf.Serialization.SerializationContext context) => throw new InvalidOperationException("deserializer ran");
    }

    /// <summary>A host's listener that also asks to be told when partitions stop: Dekaf calls that from the close of any consumer, groupless too.</summary>
    private sealed class StopListener : IRebalanceListener, IPartitionStopListener
    {
        private int stopped;
        private int other;

        public int Stopped => stopped;

        public int Other => other;

        public IReadOnlyList<string> Partitions { get; private set; } = [];

        public ValueTask OnPartitionsAssignedAsync(IEnumerable<TopicPartition> partitions, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref other);
            return ValueTask.CompletedTask;
        }

        public ValueTask OnPartitionsRevokedAsync(IEnumerable<TopicPartition> partitions, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref other);
            return ValueTask.CompletedTask;
        }

        public ValueTask OnPartitionsLostAsync(IEnumerable<TopicPartition> partitions, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref other);
            return ValueTask.CompletedTask;
        }

        public ValueTask OnPartitionsStoppedAsync(IEnumerable<TopicPartition> partitions, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref stopped);
            Partitions = [.. partitions.Select(static x => x.Topic + "/" + x.Partition)];
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A host's client-state listener: Dekaf calls it on a background task for every change of a client's connectivity, which would run the host's code on the studio's clients.</summary>
    private sealed class StateListener : global::Dekaf.Diagnostics.IClientStateListener
    {
        public void OnBrokerStateChanged(global::Dekaf.Diagnostics.BrokerStateChange change)
        {
        }

        public void OnConnectivityChanged(global::Dekaf.Diagnostics.ClientConnectivityChange change)
        {
        }

        public void OnFatalError(global::Dekaf.Errors.KafkaException exception)
        {
        }
    }

    private sealed class Rebalance : IRebalanceListener
    {
        public ValueTask OnPartitionsAssignedAsync(IEnumerable<TopicPartition> partitions, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask OnPartitionsRevokedAsync(IEnumerable<TopicPartition> partitions, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask OnPartitionsLostAsync(IEnumerable<TopicPartition> partitions, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    [Fact]
    public void A_callback_that_sets_credentials_tls_timeouts_and_deserializers_is_allowed()
    {
        Check(static b => b.WithSaslScramSha256("cb-user", "cb-password").UseTls().WithKeyDeserializer(new ThrowingKey()).WithRebalanceListener(new Rebalance()).WithFetchMinBytes(1).WithConnectionTimeout(TimeSpan.FromSeconds(3)))
            .Should().BeNull("credentials, TLS and timeouts are the callback's, a deserializer is never called by the raw scan, and a rebalance listener is replaced last by the driver's own (it is an override, not harmless: see the stop-listener test)");
    }

    [Fact]
    public void A_callback_that_does_nothing_is_allowed()
    {
        Check(static _ => { }).Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(Hostile))]
    public void A_callback_that_would_make_a_read_write_or_cost_more_refuses_the_cluster(string name, Action<DekafBuilder> callback, string expected)
    {
        DekafRefusal? refusal = Check(callback);

        refusal.Should().NotBeNull(name);
        refusal!.Kind.ToString().Should().Be(expected, name);
    }

    public static TheoryData<string, Action<DekafBuilder>, string> Hostile() => new()
    {
        { "a group id with auto-commit", static b => b.WithGroupId("hostile"), "Group" },
        { "a group id with manual commit and no auto store", static b => b.WithGroupId("hostile").WithOffsetCommitMode(OffsetCommitMode.Manual).WithAutoOffsetStore(false), "Group" },
        { "an interceptor", static b => b.AddInterceptor(new Noop()), "Interceptor" },
        { "a record filter", static b => b.WithRecordFilter(new DropAll()), "RecordFilter" },
        { "other servers", static b => b.WithBootstrapServers("elsewhere:9092"), "OtherServers" },
        { "a subscription, which Dekaf 1.33.0 and later refuse at Build() for a consumer with no group (thomhurst/Dekaf#4731), so the driver's own check sees it only below", static b => b.SubscribeTo("orders"), DekafBuilt.RunningDekaf >= new Version(1, 33, 0) ? "BuildRefused" : "Subscription" },
        { "an offset reset for new partitions, which Dekaf 1.31.0 refuses at Build() for a consumer with no group", static b => b.WithAutoOffsetResetNewPartitions(AutoOffsetReset.Earliest), "BuildRefused" },
        { "a callback that throws", static _ => throw new InvalidOperationException("secret-in-the-message"), "Threw" },
    };

    [Fact]
    public void A_throwing_callback_is_named_by_its_type_and_never_by_its_message()
    {
        DekafRefusal? refusal = Check(static _ => throw new InvalidOperationException("secret-in-the-message"));

        refusal!.Detail.Should().Be(nameof(InvalidOperationException));
        refusal.ToString().Should().NotContain("secret-in-the-message");
        KafkaDekafTextOf(refusal).Should().NotContain("secret-in-the-message");
    }

    private static string KafkaDekafTextOf(DekafRefusal refusal) =>
        DataStudio.Kafka.Dekaf.KafkaDekafText.CallbackRefused("Cluster 'main'", "consumer", refusal.Kind, refusal.Detail, "1.31.0");

    [Fact]
    public void A_callback_of_another_builders_type_is_refused_as_the_wrong_type()
    {
        DekafConsumerSettings settings = DekafClientSettings.ConsumerProbe(Side(new Action<AdminClientBuilder>(static _ => { })), null);

        DekafCallbackCheck.CheckConsumer(settings, NullLoggerFactory.Instance)!.Kind.Should().Be(DekafRefusalKind.WrongType);
    }

    [Fact]
    public async Task A_callback_that_sets_only_a_group_instance_id_is_allowed_and_the_driver_clears_it()
    {
        // No view shows a group instance id (SPIKE-370 section 2): it is read only inside a group join, and a group id is refused, so it can do nothing; the driver clears it last anyway (decision 4).
        Check(static b => b.WithGroupInstanceId("static-member")).Should().BeNull();

        await using IKafkaConsumer<string, byte[]> consumer = Settings(static b => b.WithGroupInstanceId("static-member")).CreateBuilder(NullLoggerFactory.Instance).Build();

        DekafBuilt.ConsumerOptions(consumer).GroupInstanceId.Should().BeNull("the builder's own call, WithGroupInstanceId(null), takes null at Dekaf 1.31.0; if a later Dekaf refuses it, this fails here and the cluster would be unlisted as Threw");
        DekafBuilt.ConsumerOptions(consumer).GroupId.Should().BeNull();
    }

    // ---- build order: the driver's settings are the last word (decision 3)

    [Fact]
    public async Task Every_override_wins_over_what_the_callback_set()
    {
        DekafConsumerSettings plain = Settings(callback: null);
        DekafConsumerSettings hostile = Settings(static b => b
            .WithClientId("callback-id").WithAutoOffsetReset(AutoOffsetReset.Earliest).WithAllowAutoCreateTopics(true).WithMetricsPush(true)
            .WithIsolationLevel(global::Dekaf.Protocol.Messages.IsolationLevel.ReadUncommitted).WithPartitionEof(false).WithFetchMaxBytes(50 * 1024 * 1024).WithMaxPartitionFetchBytes(10 * 1024 * 1024)
            .WithQueuedMaxMessagesKbytes(1_000_000).WithPrefetchPipelineDepth(8).WithConnectionsPerBroker(6).WithFetchBufferMemory(1L << 30).WithCheckCrcs(false)
            .WithAdaptiveConnections(50).WithDefaultApiTimeout(TimeSpan.FromMinutes(5)).WithBootstrapResolveTimeout(TimeSpan.FromMinutes(5)).WithConnectionsMaxIdle(TimeSpan.FromHours(5))
            .WithReconnectBackoff(TimeSpan.FromSeconds(30)).WithReconnectBackoffMax(TimeSpan.FromMinutes(5)).WithGroupInstanceId("static-member")
            .WithRebalanceListener(new StopListener()).ForHighThroughput().WithMetadataMaxAge(TimeSpan.FromSeconds(1))
            .WithClientStateListener(new StateListener()).WithMaxDecompressedBatchBytes(int.MaxValue).WithQueuedMinMessages(1));

        IKafkaConsumer<string, byte[]> expected = plain.CreateBuilder(NullLoggerFactory.Instance).Build();
        IKafkaConsumer<string, byte[]> actual = hostile.CreateBuilder(NullLoggerFactory.Instance).Build();

        try
        {
            ConsumerOptions reference = DekafBuilt.ConsumerOptions(expected);
            ConsumerOptions options = DekafBuilt.ConsumerOptions(actual);

            List<string> notOverridden = [];
            List<string> unclassified = [];

            // Five settings are overridden on a cluster with a callback only, to values a cluster without one never has (checked by name below): the listeners, the adaptive sizing switch and its options.
            string[] byName =
            [
                nameof(ConsumerOptions.RebalanceListener), nameof(ConsumerOptions.ConsumerAwareRebalanceListener), nameof(ConsumerOptions.ClientStateListener),
                nameof(ConsumerOptions.EnableAdaptiveFetchSizing), nameof(ConsumerOptions.AdaptiveFetchSizingOptions),
            ];

            foreach (PropertyInfo property in typeof(ConsumerOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!DekafCallbackClassificationTests.ConsumerClasses.TryGetValue(property.Name, out DekafPropertyClass @class))
                {
                    unclassified.Add(property.Name);
                    continue;
                }

                if (@class == DekafPropertyClass.Neutralized
                    && !byName.Contains(property.Name)
                    && DekafCallbackClassificationTests.Differs(property.GetValue(reference), property.GetValue(options)))
                {
                    notOverridden.Add(property.Name);
                }
            }

            unclassified.Should().BeEmpty("a ConsumerOptions setting no class names (DekafCallbackClassificationTests says what to do): " + string.Join(", ", unclassified));
            notOverridden.Should().BeEmpty("every setting classified as neutralized is the driver's last word, whatever the callback said. Not overridden: " + string.Join(", ", notOverridden));

            options.RebalanceListener.Should().BeSameAs(DekafNoRebalance.Instance, "the host's listener is replaced, whatever it implements");
            options.ConsumerAwareRebalanceListener.Should().BeNull();
            options.ClientStateListener.Should().BeSameAs(DekafNoClientState.Instance, "the host's client-state listener is replaced, so none of the host's code runs on the studio's client");
            options.MaxDecompressedBatchBytes.Should().Be(DekafConsumerSettings.MaxDecompressedBatchBytes, "a callback cannot raise what one record batch may decompress to");
            options.QueuedMinMessages.Should().Be(DekafConsumerSettings.QueuedMinMessages, "a callback cannot turn prefetch off under a scan");
            options.EnableAdaptiveFetchSizing.Should().BeTrue("ForHighThroughput turns it on and no builder call turns it off: the driver bounds it instead");
            AssertSizingIsTheEngines(options.AdaptiveFetchSizingOptions, hostile);
        }
        finally
        {
            await expected.DisposeAsync();
            await actual.DisposeAsync();
        }
    }

    private static void AssertSizingIsTheEngines(AdaptiveFetchSizingOptions? sizing, DekafConsumerSettings settings)
    {
        sizing.Should().NotBeNull();

        // Field by field, because Differs compares class instances by reference: every bound is the engine's own size, so the sizer has nowhere to grow or shrink to.
        (sizing!.MinPartitionFetchBytes, sizing.InitialPartitionFetchBytes, sizing.MaxPartitionFetchBytes).Should().Be((settings.MaxPartitionFetchBytes, settings.MaxPartitionFetchBytes, settings.MaxPartitionFetchBytes));
        (sizing.MinFetchMaxBytes, sizing.InitialFetchMaxBytes, sizing.MaxFetchMaxBytes).Should().Be((settings.FetchMaxBytes, settings.FetchMaxBytes, settings.FetchMaxBytes));
    }

    [Fact]
    public async Task A_callbacks_high_throughput_preset_lists_the_cluster_and_is_bounded_by_the_engines_sizes()
    {
        // REVIEW-360-C question 3: ForHighThroughput() turns adaptive fetch sizing on and no builder call turns it off; the driver replaces its options so that every bound is the engine's size. The cluster stays listed.
        DekafConsumerSettings settings = Settings(static b => b.ForHighThroughput());

        Check(static b => b.ForHighThroughput()).Should().BeNull("a preset is no reason to unlist a cluster: the sizing is bounded last");

        IKafkaConsumer<string, byte[]> consumer = settings.CreateBuilder(NullLoggerFactory.Instance).Build();

        try
        {
            ConsumerOptions options = DekafBuilt.ConsumerOptions(consumer);

            options.EnableAdaptiveFetchSizing.Should().BeTrue();
            AssertSizingIsTheEngines(options.AdaptiveFetchSizingOptions, settings);
            options.FetchMaxBytes.Should().Be(settings.FetchMaxBytes);
            options.MaxPartitionFetchBytes.Should().Be(settings.MaxPartitionFetchBytes);
            options.CheckCrcs.Should().BeTrue("the preset turns CRC checks off, and the driver puts them back");

            // ForHighThroughput() alone recomputes the fetch buffer (and deepens the pipeline) from its own sizes; the driver's explicit settings replace both.
            options.FetchBufferMemoryBytes.Should().Be(settings.FetchBufferMemoryBytes);
            options.PrefetchPipelineDepth.Should().Be(DekafConsumerSettings.PrefetchPipelineDepth);
        }
        finally
        {
            await consumer.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_cluster_without_a_callback_is_built_with_no_listener_and_no_sizing_options()
    {
        // The last-word replacements apply to a cluster with a callback only: the other is built exactly as before.
        IKafkaConsumer<string, byte[]> consumer = Settings(callback: null).CreateBuilder(NullLoggerFactory.Instance).Build();

        try
        {
            ConsumerOptions options = DekafBuilt.ConsumerOptions(consumer);

            options.RebalanceListener.Should().BeNull();
            options.ClientStateListener.Should().BeNull();
            options.EnableAdaptiveFetchSizing.Should().BeFalse();
            options.AdaptiveFetchSizingOptions.Should().BeNull();
        }
        finally
        {
            await consumer.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_listener_that_wants_to_be_told_when_partitions_stop_is_never_called_by_a_scan_consumers_close()
    {
        // REVIEW-360-C B1. Dekaf calls a listener that also implements IPartitionStopListener from the close of ANY consumer, groupless too, with the partitions it was manually assigned. A host's listener is
        // shared with its own consumers, so a visitor's scan would tell it that partitions it may still own had stopped. Before the fix this test saw one call.
        StopListener listener = new();
        IKafkaConsumer<string, byte[]> consumer = Settings(b => b.WithRebalanceListener(listener)).CreateBuilder(NullLoggerFactory.Instance).Build();

        consumer.Partitions.IncrementalAssign([new TopicPartitionOffset("ks.probe", 0, 0)]);
        await consumer.CloseAsync(TestContext.Current.CancellationToken);
        await consumer.DisposeAsync();

        listener.Stopped.Should().Be(0, "the host's partition-stop listener never runs; the driver's own no-op listener replaced it last. Partitions it was told: " + string.Join(", ", listener.Partitions));
        listener.Other.Should().Be(0);
    }

    [Fact]
    public async Task Anti_vacuity_the_same_close_calls_the_listener_when_nothing_replaces_it()
    {
        // The positive control: a consumer built straight from the callback's builder, with no driver override, is told. Without it the test above could pass because Dekaf stopped calling the hook.
        StopListener listener = new();
        IKafkaConsumer<string, byte[]> consumer = global::Dekaf.Kafka.CreateConsumer<string, byte[]>().WithBootstrapServers("127.0.0.1:1").WithRebalanceListener(listener).Build();

        consumer.Partitions.IncrementalAssign([new TopicPartitionOffset("ks.probe", 0, 0)]);
        await consumer.CloseAsync(TestContext.Current.CancellationToken);
        await consumer.DisposeAsync();

        listener.Stopped.Should().Be(1, "Dekaf calls the stop listener from the close of a groupless consumer: the hazard is real");
    }

    [Fact]
    public async Task The_drivers_sasl_is_never_applied_after_the_callback()
    {
        // A callback that set SCRAM credentials on a cluster whose neutral connection has none keeps them, and a callback that set OAuth on a cluster that has PLAIN keeps the OAuth: the driver never applies its own
        // mechanism after the callback, which would clobber a callback's OAuth bearer or MSK IAM.
        DekafConsumerSettings settings = DekafClientSettings.ConsumerProbe(Side(new Action<DekafBuilder>(static b => b.WithSaslScramSha512("cb", "cbpw")), KafkaSaslMechanism.Plain), null);
        IKafkaConsumer<string, byte[]> consumer = settings.CreateBuilder(NullLoggerFactory.Instance).Build();

        try
        {
            ConsumerOptions options = DekafBuilt.ConsumerOptions(consumer);

            options.SaslMechanism.Should().Be(SaslMechanism.ScramSha512);
            options.SaslUsername.Should().Be("cb");
            options.SaslPassword.Should().Be("cbpw");
        }
        finally
        {
            await consumer.DisposeAsync();
        }
    }

    // ---- the admin client (decision 4 of 360-C; one build path for every cluster since 370-D)

    private static DekafAdminSettings AdminSettings(Action<AdminClientBuilder>? callback, int timeoutMs = 8_000) =>
        DekafClientSettings.AdminProbe(Side(callback), null) with { RequestTimeoutMs = timeoutMs };

    private static IAdminClient BuildAdmin(DekafAdminSettings settings) => DekafCallbackCheck.BuildAdmin(settings, NullLoggerFactory.Instance);

    [Fact]
    public async Task A_cluster_without_a_callback_takes_the_same_builder_path_and_its_client_shows_what_the_settings_say()
    {
        await using IAdminClient client = BuildAdmin(AdminSettings(callback: null));

        IAdminClientConfigurationInfo info = client.Should().BeAssignableTo<IAdminClientConfigurationInfo>().Subject;
        info.BootstrapServers.Should().Equal("127.0.0.1:1");
        info.BootstrapControllers.Should().BeEmpty();
        info.ClientId.Should().Be("host.data-studio");
        info.AllowAutoTopicCreation.Should().BeFalse();

        AdminClientOptions options = DekafBuilt.AdminOptions(client);

        options.RequestTimeoutMs.Should().Be(8_000);
        options.EnableMetricsPush.Should().BeFalse();
        options.ConnectionsMaxIdleMs.Should().Be(180_000);
        DekafBuilt.AdminMetadataOptions(client).MetadataRefreshInterval.Should().Be(TimeSpan.FromMinutes(15));
    }

    [Fact]
    public async Task The_admin_client_with_a_callback_keeps_the_callbacks_credentials_and_has_the_engines_settings_last()
    {
        await using IAdminClient client = BuildAdmin(AdminSettings(static b => b
            .WithSaslScramSha256("cb", "cbpw").WithClientId("callback-id").WithMetricsPush(true).WithReconnectBackoff(TimeSpan.FromSeconds(9)).WithConnectionsMaxIdle(TimeSpan.FromHours(1))
            .WithRequestTimeout(TimeSpan.FromMinutes(5)).WithAllowAutoTopicCreation(true).WithMetadataMaxAge(TimeSpan.FromSeconds(1))));

        AdminClientOptions options = DekafBuilt.AdminOptions(client);

        options.SaslMechanism.Should().Be(SaslMechanism.ScramSha256);
        options.SaslUsername.Should().Be("cb");
        options.RequestTimeoutMs.Should().Be(8_000, "the engine's request timeout, which WithRequestTimeout says last since Dekaf 1.31.0");
        options.ClientId.Should().Be("host.data-studio");
        options.EnableMetricsPush.Should().BeFalse();
        options.ReconnectBackoffMs.Should().Be(500);
        options.ConnectionsMaxIdleMs.Should().Be(180_000);
        ((IAdminClientConfigurationInfo) client).AllowAutoTopicCreation.Should().BeFalse("Dekaf's metadata layer creates a topic on a single-topic metadata request by default; WithAllowAutoTopicCreation(false) is the last word");
        DekafBuilt.AdminMetadataOptions(client).MetadataRefreshInterval.Should().Be(TimeSpan.FromMinutes(15), "a callback's shorter refresh interval would make the background refresh poll the broker");
    }

    [Fact]
    public async Task The_admin_clients_client_state_listener_is_the_drivers_own_when_a_callback_sets_one_and_none_otherwise()
    {
        await using IAdminClient hostile = BuildAdmin(AdminSettings(static b => b.WithClientStateListener(new StateListener())));
        await using IAdminClient plain = BuildAdmin(AdminSettings(callback: null));

        DekafBuilt.AdminOptions(hostile).ClientStateListener.Should().BeSameAs(DekafNoClientState.Instance, "the host's listener is replaced last, so none of the host's code runs on the studio's client");
        DekafBuilt.AdminOptions(plain).ClientStateListener.Should().BeNull("a cluster with no callback has none to replace and is built with none");
    }

    [Fact]
    public async Task Anti_vacuity_a_bare_builder_given_the_same_calls_keeps_the_callbacks_listeners()
    {
        // Without the driver's last-word calls the callback's listener stands, so the two tests above are the driver's doing.
        StateListener listener = new();
        await using IAdminClient admin = global::Dekaf.Kafka.CreateAdminClient().WithBootstrapServers("127.0.0.1:1").WithClientStateListener(listener).Build();
        await using IKafkaConsumer<string, byte[]> consumer = global::Dekaf.Kafka.CreateConsumer<string, byte[]>().WithBootstrapServers("127.0.0.1:1").WithClientStateListener(listener).WithMaxDecompressedBatchBytes(int.MaxValue).Build();

        DekafBuilt.AdminOptions(admin).ClientStateListener.Should().BeSameAs(listener);
        DekafBuilt.ConsumerOptions(consumer).ClientStateListener.Should().BeSameAs(listener);
        DekafBuilt.ConsumerOptions(consumer).MaxDecompressedBatchBytes.Should().Be(int.MaxValue);
    }

    [Fact]
    public async Task Anti_vacuity_a_bare_builder_given_the_same_calls_keeps_the_callbacks_metadata_age_and_auto_creation()
    {
        // Without the driver's last-word calls the callback's values stand, so the test above is the driver's doing.
        await using IAdminClient bare = global::Dekaf.Kafka.CreateAdminClient().WithBootstrapServers("127.0.0.1:1").WithAllowAutoTopicCreation(true).WithMetadataMaxAge(TimeSpan.FromSeconds(1)).Build();

        ((IAdminClientConfigurationInfo) bare).AllowAutoTopicCreation.Should().BeTrue();
        DekafBuilt.AdminMetadataOptions(bare).MetadataRefreshInterval.Should().Be(TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData("OtherServers")]
    [InlineData("Threw")]
    public void An_admin_callback_that_names_other_servers_or_throws_is_refused(string expected)
    {
        Action<AdminClientBuilder> callback = expected == "OtherServers"
            ? static b => b.WithBootstrapServers("elsewhere:9092")
            : static _ => throw new InvalidOperationException("boom");

        Action build = () => BuildAdmin(AdminSettings(callback));

        build.Should().Throw<DekafCallbackRefusedException>().Which.Refusal.Kind.ToString().Should().Be(expected);
    }

    [Fact]
    public void An_admin_callback_that_names_bootstrap_controllers_is_refused()
    {
        // Dekaf's own builder throws when controllers are named beside servers, which the driver reports as a callback that threw; the view's BootstrapControllers is the check behind it.
        Action build = () => BuildAdmin(AdminSettings(static b => b.WithBootstrapControllers("controller:9093")));

        build.Should().Throw<DekafCallbackRefusedException>();
    }

    // ---- a client that shows no view is refused closed

    private class Unseen : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.ReturnType.IsValueType == true ? Activator.CreateInstance(targetMethod.ReturnType) : null;
    }

    [Fact]
    public void A_built_consumer_that_does_not_show_its_configuration_is_refused_as_unreadable()
    {
        IKafkaConsumer<string, byte[]> unseen = DispatchProxy.Create<IKafkaConsumer<string, byte[]>, Unseen>();

        DekafCallbackCheck.CheckBuilt(unseen, Settings(callback: null))!.Kind.Should().Be(DekafRefusalKind.Unreadable);
    }

    [Fact]
    public void A_built_admin_client_that_does_not_show_its_configuration_is_refused_as_unreadable()
    {
        IAdminClient unseen = DispatchProxy.Create<IAdminClient, Unseen>();

        DekafRefusal refusal = DekafCallbackCheck.CheckBuilt(unseen, AdminSettings(callback: null))!;

        refusal.Kind.Should().Be(DekafRefusalKind.Unreadable);
        refusal.Code.Should().Be("CallbackRefusedUnreadable");
        DataStudio.Kafka.Dekaf.KafkaDekafText.CallbackRefused("Cluster 'main'", "admin client", DekafRefusalKind.Unreadable, null, "1.31.0")
            .Should().Be("Cluster 'main': this Dekaf (1.31.0) does not show Data Studio what a builder callback of its admin client built, so it could not be checked and it was not listed.");
    }

    [Fact]
    public async Task A_built_admin_client_that_still_allows_auto_creation_is_refused_for_that_and_not_as_unreadable()
    {
        // The driver's last-word override makes this unreachable through its own builder; a client that says otherwise (a Dekaf that ignored the override) is refused for what it did.
        await using IAdminClient bare = global::Dekaf.Kafka.CreateAdminClient().WithBootstrapServers("127.0.0.1:1").WithAllowAutoTopicCreation(true).Build();

        DekafRefusal refusal = DekafCallbackCheck.CheckBuilt(bare, AdminSettings(callback: null))!;

        refusal.Kind.Should().Be(DekafRefusalKind.AutoCreation);
        refusal.Code.Should().Be("CallbackRefusedAutoCreation");
        DataStudio.Kafka.Dekaf.KafkaDekafText.CallbackRefused("Cluster 'main'", "admin client", refusal.Kind, null, "1.31.0")
            .Should().Be("Cluster 'main': a builder callback of its admin client left topic auto-creation on, which Data Studio's read-only clients never carry, so it was not listed.");
    }

    [Fact]
    public void A_probe_whose_disposal_throws_still_yields_the_checks_answer()
    {
        // Validate never throws (360-C): the admin probe is disposed quietly, as the consumer's is, and a client whose disposal fails changes nothing about the answer.
        IAdminClient throwing = DispatchProxy.Create<IAdminClient, ThrowsOnDispose>();

        DekafCallbackCheck.CheckAdmin(() => throwing).Should().BeNull("a callback that is allowed stays allowed");
        DekafCallbackCheck.CheckAdmin(() => throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.OtherServers))).Should().Be(new DekafRefusal(DekafRefusalKind.OtherServers));
    }

    [Fact]
    public void The_admin_probe_of_a_real_callback_is_checked_through_the_view_and_disposed()
    {
        DekafCallbackCheck.CheckAdmin(AdminSettings(static b => b.WithBootstrapServers("elsewhere:9092")), NullLoggerFactory.Instance)!.Kind.Should().Be(DekafRefusalKind.OtherServers);
        DekafCallbackCheck.CheckAdmin(AdminSettings(callback: null), NullLoggerFactory.Instance).Should().BeNull();
    }

    private class ThrowsOnDispose : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(IAsyncDisposable.DisposeAsync)
                ? throw new InvalidOperationException("disposal failed")
                : targetMethod?.ReturnType.IsValueType == true ? Activator.CreateInstance(targetMethod.ReturnType) : null;
    }

    // ---- proxies: allowed, and carried by the built client (decision 5)

    private static ProxyConfig Proxy() => new(new Uri("socks5h://proxy-user:proxy-secret@127.0.0.1:1080"));

    [Fact]
    public async Task A_callbacks_proxy_is_in_the_built_admin_clients_options_and_its_metadata_layer_resolves_names_through_it()
    {
        ProxyConfig proxy = Proxy();

        await using IAdminClient client = BuildAdmin(AdminSettings(b => b.WithProxy(proxy)));

        DekafBuilt.AdminOptions(client).Proxy.Should().BeSameAs(proxy);
        DekafBuilt.ResolvesDnsThroughProxy(client).Should().BeTrue("the built client carries the proxy into its metadata manager's DNS routing, which the driver never did by hand");
    }

    [Fact]
    public async Task A_callbacks_proxy_is_in_the_built_consumers_options_and_the_cluster_is_listed()
    {
        ProxyConfig proxy = Proxy();

        Check(b => b.WithProxy(proxy)).Should().BeNull("a proxy changes who relays the bytes, never which servers: the servers are shown and checked");

        await using IKafkaConsumer<string, byte[]> consumer = Settings(b => b.WithProxy(proxy)).CreateBuilder(NullLoggerFactory.Instance).Build();

        DekafBuilt.ConsumerOptions(consumer).Proxy.Should().BeSameAs(proxy);
    }

    [Fact]
    public void A_proxys_address_and_credentials_are_never_printed_or_worded()
    {
        // The proxy is the callback's secret: the endpoint prints "Callback = set", the check names kinds, and no Settings row says anything of a proxy.
        KafkaNeutralEndpoint side = Side(new Action<DekafBuilder>(static b => b.WithProxy(new ProxyConfig(new Uri("socks5h://proxy-user:proxy-secret@127.0.0.1:1080")))));

        DekafClientSettings.ConsumerProbe(side, null).ToString().Should().NotContain("proxy-secret").And.NotContain("proxy-user").And.NotContain("1080").And.Contain("Callback = set");
        side.ToString().Should().NotContain("proxy-secret");
    }
}
