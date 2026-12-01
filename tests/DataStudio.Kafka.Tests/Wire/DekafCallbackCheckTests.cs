using System.Reflection;

using Dekaf;
using Dekaf.Admin;
using Dekaf.Consumer;
using Dekaf.Security.Sasl;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Dekaf.Wire;

using Microsoft.Extensions.Logging.Abstractions;

using DekafBuilder = Dekaf.ConsumerBuilder<string, byte[]>;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// 360-C decisions 2, 3, 4 and 6 on the Dekaf driver's builders, with no broker: a cluster's builder callback runs after the neutral connection and before the driver's overrides, so every override wins, and the
/// read-only check refuses what would make a read write (a group id, an interceptor, a record filter, other servers, a subscription, an offset reset for new partitions), a callback that throws and a Dekaf
/// whose options cannot be read. A callback that only sets credentials, TLS and timeouts, deserializers the raw scan never calls, a rebalance listener or adaptive fetch sizing is allowed, because the driver
/// replaces the listener and bounds the sizing last (REVIEW-360-C).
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
        { "a group instance id", static b => b.WithGroupInstanceId("static-member"), "Group" },
        { "an interceptor", static b => b.AddInterceptor(new Noop()), "Interceptor" },
        { "a record filter", static b => b.WithRecordFilter(new DropAll()), "RecordFilter" },
        { "other servers", static b => b.WithBootstrapServers("elsewhere:9092"), "OtherServers" },
        { "a subscription", static b => b.SubscribeTo("orders"), "Subscription" },
        { "an offset reset for new partitions, which Dekaf 1.30.0 refuses at Build() for a consumer with no group", static b => b.WithAutoOffsetResetNewPartitions(AutoOffsetReset.Earliest), "BuildRefused" },
        { "a callback that throws", static _ => throw new InvalidOperationException("secret-in-the-message"), "Threw" },
    };

    [Theory]
    [InlineData("AutoOffsetResetNewPartitions")]
    [InlineData("AutoOffsetResetNewPartitionsDuration")]
    public void An_offset_reset_for_new_partitions_is_refused_by_its_own_kind_when_a_dekaf_builds_it(string setting)
    {
        // Dekaf 1.30.0's Build() throws for it on a consumer with no group (above, as BuildRefused), so a built consumer never carries it today; were a later Dekaf to build it, every manual assign would throw
        // (KafkaConsumer.ThrowIfNewPartitionResetUsesManualAssignment), and the check names it rather than listing a cluster whose every scan fails.
        DekafCallbackCheck.Refusal(setting).Kind.Should().Be(DekafRefusalKind.NewPartitionsReset);
        DekafCallbackCheck.ConsumerClasses[setting].Should().Be(DekafPropertyClass.Refuse);
    }

    [Fact]
    public void A_throwing_callback_is_named_by_its_type_and_never_by_its_message()
    {
        DekafRefusal? refusal = Check(static _ => throw new InvalidOperationException("secret-in-the-message"));

        refusal!.Detail.Should().Be(nameof(InvalidOperationException));
        refusal.ToString().Should().NotContain("secret-in-the-message");
        KafkaDekafTextOf(refusal).Should().NotContain("secret-in-the-message");
    }

    private static string KafkaDekafTextOf(DekafRefusal refusal) =>
        DataStudio.Kafka.Dekaf.KafkaDekafText.CallbackRefused("Cluster 'main'", "consumer", refusal.Kind, refusal.Detail, "1.30.0");

    [Fact]
    public void A_callback_of_another_builders_type_is_refused_as_the_wrong_type()
    {
        DekafConsumerSettings settings = DekafClientSettings.ConsumerProbe(Side(new Action<AdminClientBuilder>(static _ => { })), null);

        DekafCallbackCheck.CheckConsumer(settings, NullLoggerFactory.Instance)!.Kind.Should().Be(DekafRefusalKind.WrongType);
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
            .WithReconnectBackoff(TimeSpan.FromSeconds(30)).WithReconnectBackoffMax(TimeSpan.FromMinutes(5))
            .WithRebalanceListener(new StopListener()).ForHighThroughput().WithMetadataMaxAge(TimeSpan.FromSeconds(1)));

        IKafkaConsumer<string, byte[]> expected = plain.CreateBuilder(NullLoggerFactory.Instance).Build();
        IKafkaConsumer<string, byte[]> actual = hostile.CreateBuilder(NullLoggerFactory.Instance).Build();

        try
        {
            DekafBuiltOptions.TryReadConsumer(expected, out DekafConsumerView? reference).Should().BeTrue();
            DekafBuiltOptions.TryReadConsumer(actual, out DekafConsumerView? view).Should().BeTrue();

            List<string> notOverridden = [];

            // Four settings are overridden on a cluster with a callback only, to values a cluster without one never has (checked by name below): the listeners, the adaptive sizing switch and its options.
            string[] byName = [nameof(ConsumerOptions.RebalanceListener), nameof(ConsumerOptions.ConsumerAwareRebalanceListener), nameof(ConsumerOptions.EnableAdaptiveFetchSizing), nameof(ConsumerOptions.AdaptiveFetchSizingOptions)];

            foreach (PropertyInfo property in typeof(ConsumerOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (DekafCallbackCheck.ConsumerClasses[property.Name] == DekafPropertyClass.Override
                    && !byName.Contains(property.Name)
                    && DekafCallbackCheck.Differs(property.GetValue(reference!.Options), property.GetValue(view!.Options)))
                {
                    notOverridden.Add(property.Name);
                }
            }

            notOverridden.Should().BeEmpty("every setting classified as an override is the driver's last word, whatever the callback said. Not overridden: " + string.Join(", ", notOverridden));

            view!.Options.RebalanceListener.Should().BeSameAs(DekafNoRebalance.Instance, "the host's listener is replaced, whatever it implements");
            view.Options.ConsumerAwareRebalanceListener.Should().BeNull();
            view.Options.EnableAdaptiveFetchSizing.Should().BeTrue("ForHighThroughput turns it on and no builder call turns it off: the driver bounds it instead");
            AssertSizingIsTheEngines(view.Options.AdaptiveFetchSizingOptions, hostile);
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
            DekafBuiltOptions.TryReadConsumer(consumer, out DekafConsumerView? view).Should().BeTrue();

            view!.Options.EnableAdaptiveFetchSizing.Should().BeTrue();
            AssertSizingIsTheEngines(view.Options.AdaptiveFetchSizingOptions, settings);
            view.Options.FetchMaxBytes.Should().Be(settings.FetchMaxBytes);
            view.Options.MaxPartitionFetchBytes.Should().Be(settings.MaxPartitionFetchBytes);
            view.Options.CheckCrcs.Should().BeTrue("the preset turns CRC checks off, and the driver puts them back");

            // ForHighThroughput() alone recomputes the fetch buffer (and deepens the pipeline) from its own sizes; the driver's explicit settings replace both.
            view.Options.FetchBufferMemoryBytes.Should().Be(settings.FetchBufferMemoryBytes);
            view.Options.PrefetchPipelineDepth.Should().Be(DekafConsumerSettings.PrefetchPipelineDepth);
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
            DekafBuiltOptions.TryReadConsumer(consumer, out DekafConsumerView? view).Should().BeTrue();

            view!.Options.RebalanceListener.Should().BeNull();
            view.Options.EnableAdaptiveFetchSizing.Should().BeFalse();
            view.Options.AdaptiveFetchSizingOptions.Should().BeNull();
        }
        finally
        {
            await consumer.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_listener_that_wants_to_be_told_when_partitions_stop_is_never_called_by_a_scan_consumers_close()
    {
        // REVIEW-360-C B1. Dekaf 1.30.0 calls a listener that also implements IPartitionStopListener from the close of ANY consumer, groupless too, with the partitions it was manually assigned. A host's listener is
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

        listener.Stopped.Should().Be(1, "Dekaf 1.30.0 calls the stop listener from the close of a groupless consumer: the hazard is real");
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
            DekafBuiltOptions.TryReadConsumer(consumer, out DekafConsumerView? view).Should().BeTrue();

            view!.Options.SaslMechanism.Should().Be(SaslMechanism.ScramSha512);
            view.Options.SaslUsername.Should().Be("cb");
            view.Options.SaslPassword.Should().Be("cbpw");
        }
        finally
        {
            await consumer.DisposeAsync();
        }
    }

    [Fact]
    public void A_cluster_without_a_callback_has_the_admin_options_its_settings_alone_make()
    {
        // Decision 1: a cluster without a callback is built as it always was: today's options, the same as the settings' own. That no probe is built and nothing private is read is not shown here: each private read sits
        // behind a callback test at its call site (DekafAdminSettings.Build, DekafScanReader.BuildChecked, DekafCallbackCheck.CheckConsumer's callers), and ForbiddenDekafCallsTests names the accessors.
        DekafAdminSettings admin = DekafClientSettings.AdminProbe(Side(callback: null), null);

        DekafAdminBuild build = admin.Build(NullLoggerFactory.Instance);

        build.Options.Should().BeEquivalentTo(admin.ToOptions());
        build.Metadata.AllowAutoTopicCreation.Should().BeFalse();
    }

    // ---- the admin client (decision 4)

    private static DekafAdminSettings AdminSettings(Action<AdminClientBuilder>? callback, int timeoutMs = 8_000) =>
        DekafClientSettings.AdminProbe(Side(callback), null) with { RequestTimeoutMs = timeoutMs };

    [Fact]
    public void The_admin_client_with_a_callback_is_made_from_a_copy_with_the_engines_settings_last()
    {
        DekafAdminBuild build = AdminSettings(static b => b.WithSaslScramSha256("cb", "cbpw").WithClientId("callback-id").WithMetricsPush(true).WithReconnectBackoff(TimeSpan.FromSeconds(9)).WithConnectionsMaxIdle(TimeSpan.FromHours(1)))
            .Build(NullLoggerFactory.Instance);

        build.Options.SaslMechanism.Should().Be(SaslMechanism.ScramSha256);
        build.Options.SaslUsername.Should().Be("cb");
        build.Options.RequestTimeoutMs.Should().Be(8_000, "the builder cannot say it, so the copy does: the engine's request timeout");
        build.Options.ClientId.Should().Be("host.data-studio");
        build.Options.EnableMetricsPush.Should().BeFalse();
        build.Options.ReconnectBackoffMs.Should().Be(500);
        build.Options.ConnectionsMaxIdleMs.Should().Be(180_000);
        build.Metadata.AllowAutoTopicCreation.Should().BeFalse("the other thing the builder cannot say: Dekaf's metadata layer creates a topic on a single-topic metadata request by default");
        build.FreshMetadata.AllowAutoTopicCreation.Should().BeFalse();
        build.FreshMetadata.EnableBackgroundRefresh.Should().BeFalse();
    }

    [Fact]
    public void The_fresh_metadata_pool_carries_what_the_callback_set()
    {
        DekafAdminBuild build = AdminSettings(static b => b.WithSaslScramSha256(static _ => ValueTask.FromResult(new SaslCredentials("cb", "cbpw")))).Build(NullLoggerFactory.Instance);

        build.Options.SaslCredentialProvider.Should().NotBeNull();
        DekafFreshMetadata.ConnectionOptionsOf(build.Options).SaslCredentialProvider.Should().BeSameAs(build.Options.SaslCredentialProvider);
    }

    [Theory]
    [InlineData("OtherServers")]
    [InlineData("Threw")]
    public void An_admin_callback_that_names_other_servers_or_throws_is_refused(string expected)
    {
        Action<AdminClientBuilder> callback = expected == "OtherServers"
            ? static b => b.WithBootstrapServers("elsewhere:9092")
            : static _ => throw new InvalidOperationException("boom");

        Action build = () => AdminSettings(callback).Build(NullLoggerFactory.Instance);

        build.Should().Throw<DekafCallbackRefusedException>().Which.Refusal.Kind.ToString().Should().Be(expected);
    }

    [Fact]
    public void An_admin_callback_that_names_bootstrap_controllers_is_refused()
    {
        Action build = () => AdminSettings(static b => b.WithBootstrapControllers("controller:9093")).Build(NullLoggerFactory.Instance);

        build.Should().Throw<DekafCallbackRefusedException>();
    }

    [Fact]
    public void The_readers_that_cannot_read_return_a_value_and_never_throw()
    {
        DekafBuiltOptions.TryReadAdmin(new object(), out _).Should().BeFalse();
        DekafBuiltOptions.TryReadAdmin(null, out _).Should().BeFalse();
        DekafBuiltOptions.TryReadConsumer(null, out _).Should().BeFalse();
    }

    [Fact]
    public void The_accessors_name_the_fields_of_the_floor_dekaf()
    {
        // The three private members the driver reaches, by name: the day Dekaf renames one, this fails with the name and the read says "cannot read" in production (the cluster is not listed).
        typeof(AdminClient).GetField(DekafBuiltOptions.OptionsField, BindingFlags.Instance | BindingFlags.NonPublic).Should().NotBeNull();
        typeof(KafkaConsumer<string, byte[]>).GetField(DekafBuiltOptions.OptionsField, BindingFlags.Instance | BindingFlags.NonPublic).Should().NotBeNull();
        typeof(ConsumerOptions).GetMethod(DekafBuiltOptions.InterceptorsGetter, BindingFlags.Instance | BindingFlags.NonPublic).Should().NotBeNull();
    }
}
