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
/// read-only check refuses what would make a read write (a group id, an interceptor, a record filter, other servers, a subscription), what cannot be undone and costs more than D41 bounds (adaptive fetch sizing),
/// a callback that throws and a Dekaf whose options cannot be read. A callback that only sets credentials, TLS and timeouts, or deserializers the raw scan never calls, is allowed.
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
            .Should().BeNull("credentials, TLS, timeouts, rebalance listeners and deserializers cannot make the raw, groupless scan write or read more");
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
        { "adaptive fetch sizing, which a builder cannot turn off", static b => b.WithAdaptiveFetchSizing(), "Setting" },
        { "the high-throughput preset, which turns adaptive fetch sizing on", static b => b.ForHighThroughput(), "Setting" },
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
            .WithReconnectBackoff(TimeSpan.FromSeconds(30)).WithReconnectBackoffMax(TimeSpan.FromMinutes(5)));

        IKafkaConsumer<string, byte[]> expected = plain.CreateBuilder(NullLoggerFactory.Instance).Build();
        IKafkaConsumer<string, byte[]> actual = hostile.CreateBuilder(NullLoggerFactory.Instance).Build();

        try
        {
            DekafBuiltOptions.TryReadConsumer(expected, out DekafConsumerView? reference).Should().BeTrue();
            DekafBuiltOptions.TryReadConsumer(actual, out DekafConsumerView? view).Should().BeTrue();

            List<string> notOverridden = [];

            foreach (PropertyInfo property in typeof(ConsumerOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (DekafCallbackCheck.ConsumerClasses[property.Name] == DekafPropertyClass.Override
                    && DekafCallbackCheck.Differs(property.GetValue(reference!.Options), property.GetValue(view!.Options)))
                {
                    notOverridden.Add(property.Name);
                }
            }

            notOverridden.Should().BeEmpty("every setting classified as an override is the driver's last word, whatever the callback said. Not overridden: " + string.Join(", ", notOverridden));
        }
        finally
        {
            await expected.DisposeAsync();
            await actual.DisposeAsync();
        }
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
    public void A_cluster_without_a_callback_is_built_with_no_probe_and_no_private_read()
    {
        // Decision 1: a cluster without a callback is built as it always was. The admin side returns today's options without a builder; the consumer check is not asked for a scan consumer with no callback.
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
