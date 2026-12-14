using System.Reflection;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;

using DekafAutoOffsetReset = Dekaf.Consumer.AutoOffsetReset;
using DekafIsolationLevel = Dekaf.Protocol.Messages.IsolationLevel;
using DekafSaslMechanism = Dekaf.Security.Sasl.SaslMechanism;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// D37's table in Dekaf's terms, key by key (the twin of <c>ConfluentOverridesTests</c>): what the driver's own construction seam hands Dekaf's builders - no group id, no topic
/// auto-creation on the consumer or on the admin client's metadata layer, <c>AutoOffsetReset.None</c>, an explicit isolation level, partition end, the engine's fetch and queue sizes always,
/// the engine's timeouts - read from the settings records the builders are applied from, so no client is built and nothing connects.
/// </summary>
public class DekafOverridesTests
{
    private static readonly Guid ScanId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static KafkaClusterDefinition Definition(KafkaConnection connection)
    {
        KafkaEngineOptions options = new();
        options.UseDekaf();
        options.AddCluster("main", connection);
        return new KafkaClusterRegistry(options).Get("main");
    }

    private static KafkaConnection Host() => new()
    {
        BootstrapServers = "broker-1:9092, broker-2:9092",
        ClientId = "my app/1",
        UseTls = true,
        SaslMechanism = KafkaSaslMechanism.ScramSha512,
        SaslUsername = "app",
        SaslPassword = "s3cr3t-pa55",
    };

    private static DekafConsumerSettings Consumer(KafkaScanLimits? limits = null, WireIsolation isolation = WireIsolation.ReadCommitted, TimeSpan? timeout = null) =>
        DekafClientSettings.Consumer(Definition(Host()), new WireReaderOptions(ScanId, isolation, limits ?? new KafkaScanLimits()), timeout ?? TimeSpan.FromSeconds(10));

    [Fact]
    public void The_scan_consumer_has_no_group_id_and_creates_no_topic()
    {
        DekafConsumerSettings settings = Consumer();

        DekafConsumerSettings.GroupId.Should().BeNull("no group id at all: nothing to commit, no coordinator asked, a principal with no group ACL scans");
        DekafConsumerSettings.AllowAutoCreateTopics.Should().BeFalse();
    }

    [Fact]
    public void Every_client_kind_turns_client_telemetry_off()
    {
        // D37 "no metrics push" (310-F, Dekaf 1.30.0's WithMetricsPush(false), thomhurst/Dekaf#4221): the settings say it for each client kind (the admin client's options and the scan consumer's builder). The two tests
        // below read the built clients themselves.
        DekafConsumerSettings.MetricsPush.Should().BeFalse();
        DekafAdminSettings.MetricsPush.Should().BeFalse();
        BuiltAdminOptions(DekafClientSettings.Admin(Definition(Host()), TimeSpan.FromSeconds(10))).EnableMetricsPush.Should().BeFalse("the admin client's options, as the builder built them");
    }

    [Fact]
    public async Task The_scan_consumer_the_driver_builds_has_its_telemetry_manager_disabled_and_one_built_from_Dekafs_defaults_does_not()
    {
        // The consumer half of the proof, as the admin half below: no broker can show it (testing.md), so the built client is read. ConsumerBuilder.Build() constructs the consumer, and its constructor builds the
        // ClientTelemetryManager from options.EnableMetricsPush; nothing connects until InitializeAsync (which BuildAsync adds and this test never calls). IsDisabled is what the loop reads before it requests a
        // subscription. The control is a consumer built from Dekaf's defaults, so the reading can tell the two apart.
        global::Dekaf.Consumer.IKafkaConsumer<string, byte[]> studio = Consumer().CreateBuilder(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).Build();
        global::Dekaf.Consumer.IKafkaConsumer<byte[], byte[]> control = global::Dekaf.Kafka.CreateConsumer<byte[], byte[]>().WithBootstrapServers("127.0.0.1:1").Build();

        try
        {
            TelemetryDisabled(studio).Should().BeTrue("the scan consumer the driver builds never requests a telemetry subscription");
            TelemetryDisabled(control).Should().BeFalse("anti-vacuity: a consumer built from Dekaf's defaults has telemetry on");
        }
        finally
        {
            await studio.DisposeAsync();
            await control.DisposeAsync();
        }
    }

    /// <summary>The <c>IsDisabled</c> of the <c>ClientTelemetryManager</c> a Dekaf client holds in <c>_telemetryManager</c>, by reflection: neither is public, and the floor moving fails here with a sentence.</summary>
    /// <param name="client">An admin client or a consumer.</param>
    private static bool TelemetryDisabled(object client)
    {
        object manager = client.GetType().GetField("_telemetryManager", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(client)
            ?? throw new InvalidOperationException($"Dekaf's {client.GetType().Name} has no _telemetryManager: the floor moved, so read its source again.");

        return (bool) (manager.GetType().GetProperty("IsDisabled", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(manager)
            ?? throw new InvalidOperationException("Dekaf's ClientTelemetryManager has no IsDisabled: the floor moved, so read its source again."));
    }

    [Fact]
    public async Task The_admin_client_the_driver_builds_has_its_telemetry_manager_disabled_and_one_built_from_Dekafs_defaults_does_not()
    {
        // No broker can show this (310-F, measured on Kafka 4.4.0): a stock broker advertises neither GetTelemetrySubscriptions nor PushTelemetry in ApiVersions without a ClientTelemetry plugin, and Dekaf then
        // disables its own telemetry, so a client left on defaults sends nothing there either and a live count of zero would prove nothing (testing.md). So the client is read: the constructor builds its
        // ClientTelemetryManager from options.EnableMetricsPush, nothing connects until the first call, and the manager's IsDisabled is what the loop reads before it requests a subscription. The second client,
        // built from Dekaf's defaults, is the positive control: the reading can tell the two apart (the consumer's twin is above).
        global::Dekaf.Admin.AdminClientOptions defaults = new() { BootstrapServers = ["127.0.0.1:1"] };

        await using (global::Dekaf.Admin.IAdminClient built = DekafClientSettings.Admin(Definition(Host()), TimeSpan.FromSeconds(10)).CreateBuilder(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).Build())
        {
            TelemetryDisabled(built).Should().BeTrue("the admin client the driver builds never requests a telemetry subscription");
        }

        await using (global::Dekaf.Admin.AdminClient control = new(defaults))
        {
            TelemetryDisabled(control).Should().BeFalse("anti-vacuity: a client built from Dekaf's defaults has telemetry on");
        }
    }

    /// <summary>The options of the admin client the driver builds from these settings, read from the built client (nothing connects).</summary>
    private static global::Dekaf.Admin.AdminClientOptions BuiltAdminOptions(DekafAdminSettings settings)
    {
        using DekafAdminReads reads = new(settings, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

        return DekafBuilt.AdminOptions(reads.Current);
    }

    [Fact]
    public void An_offset_that_is_gone_is_reported_never_skipped()
    {
        DekafConsumerSettings.AutoOffsetReset.Should().Be(DekafAutoOffsetReset.None, "Earliest and Latest reposition silently, which D38 forbids");
    }

    [Theory]
    [InlineData("ReadCommitted", DekafIsolationLevel.ReadCommitted)]
    [InlineData("ReadUncommitted", DekafIsolationLevel.ReadUncommitted)]
    public void The_isolation_level_is_always_explicit(string isolation, DekafIsolationLevel expected)
    {
        Consumer(isolation: Enum.Parse<WireIsolation>(isolation)).DekafIsolation.Should().Be(expected);
    }

    [Fact]
    public void Partition_end_is_on_so_the_engine_knows_a_partition_ran_out()
    {
        DekafConsumerSettings.PartitionEof.Should().BeTrue();
    }

    [Fact]
    public void The_engines_fetch_and_queue_sizes_are_always_set()
    {
        DekafConsumerSettings defaults = Consumer();

        defaults.QueuedMaxMessagesKbytes.Should().Be(8192);
        defaults.FetchMaxBytes.Should().Be(8 * 1024 * 1024);
        defaults.MaxPartitionFetchBytes.Should().Be(1024 * 1024);

        DekafConsumerSettings small = Consumer(new KafkaScanLimits { QueueKilobytes = 1024, FetchBytes = 256 * 1024 });

        small.QueuedMaxMessagesKbytes.Should().Be(1024);
        small.FetchMaxBytes.Should().Be(256 * 1024);
        small.MaxPartitionFetchBytes.Should().Be(256 * 1024, "a partition's share is never above the whole fetch");
    }

    [Fact]
    public void A_cluster_with_a_callback_gets_adaptive_fetch_sizing_bounded_by_the_engines_own_sizes_and_dekafs_metadata_age()
    {
        // REVIEW-360-C: adaptive sizing cannot be turned off by a builder call, so a callback's is replaced last with bounds that are the engine's sizes (D41), and the metadata age, which never reaches the options the
        // check reads, is put back at Dekaf's default (15 minutes, read from its builder's `_metadataMaxAge ?? TimeSpan.FromMinutes(15)`).
        DekafConsumerSettings settings = Consumer(new KafkaScanLimits { FetchBytes = 4 * 1024 * 1024 });
        global::Dekaf.Consumer.AdaptiveFetchSizingOptions sizing = settings.AdaptiveFetchSizing;

        (sizing.MinPartitionFetchBytes, sizing.InitialPartitionFetchBytes, sizing.MaxPartitionFetchBytes).Should().Be((1024 * 1024, 1024 * 1024, 1024 * 1024));
        (sizing.MinFetchMaxBytes, sizing.InitialFetchMaxBytes, sizing.MaxFetchMaxBytes).Should().Be((4 * 1024 * 1024, 4 * 1024 * 1024, 4 * 1024 * 1024));
        DekafConsumerSettings.MetadataMaxAge.Should().Be(TimeSpan.FromMinutes(15));
        settings.FetchBufferMemoryBytes.Should().Be(100L * 1024 * 1024, "Dekaf's default, or one fetch when the engine's is larger");
        Consumer(new KafkaScanLimits { FetchBytes = 200 * 1024 * 1024 }).FetchBufferMemoryBytes.Should().Be(200L * 1024 * 1024);
    }

    [Fact]
    public void A_callbacks_metadata_max_age_is_put_back_at_dekafs_default_and_the_control_shows_the_callback_would_have_won()
    {
        // The metadata refresh interval never reaches ConsumerOptions (the builder hands it to the metadata options), so the check cannot see a callback's: the driver sets Dekaf's own default last, and the builder's
        // private field, read here by name as the other tests read Dekaf's builders, shows it. The control is a bare Dekaf builder given the same callback.
        static TimeSpan MetadataMaxAge(object builder) =>
            (TimeSpan) (builder.GetType().GetField("_metadataMaxAge", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(builder)
                ?? throw new InvalidOperationException("Dekaf's ConsumerBuilder has no set _metadataMaxAge: the floor moved, so read its source again."));

        Action<global::Dekaf.ConsumerBuilder<string, byte[]>> callback = static b => b.WithMetadataMaxAge(TimeSpan.FromSeconds(1));
        DekafConsumerSettings settings = DekafClientSettings.ConsumerProbe(new KafkaNeutralEndpoint("127.0.0.1:1") { ClientCallback = callback }, null);

        MetadataMaxAge(settings.CreateBuilder(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance)).Should().Be(TimeSpan.FromMinutes(15));

        global::Dekaf.ConsumerBuilder<string, byte[]> control = global::Dekaf.Kafka.CreateConsumer<string, byte[]>().WithBootstrapServers("127.0.0.1:1");
        callback(control);

        MetadataMaxAge(control).Should().Be(TimeSpan.FromSeconds(1), "anti-vacuity: the callback alone leaves its 1 s, so the 15 minutes above is the driver's doing");
    }

    [Fact]
    public void Both_timeouts_of_a_consumer_are_the_engines_request_timeout()
    {
        DekafConsumerSettings settings = Consumer(timeout: TimeSpan.FromSeconds(7));

        settings.ApiTimeout.Should().Be(TimeSpan.FromSeconds(7), "Dekaf's own default is 60 s, which a connection that never opens would wait out");
        settings.BootstrapResolveTimeout.Should().Be(TimeSpan.FromSeconds(7));
    }

    [Fact]
    public void The_admin_client_creates_no_topic_and_has_the_engines_request_timeout()
    {
        DekafAdminSettings admin = DekafClientSettings.Admin(Definition(Host()), TimeSpan.FromSeconds(10));

        DekafAdminSettings.AllowAutoTopicCreation.Should().BeFalse("Dekaf's metadata layer creates a topic on a single-topic metadata request by default (SPIKE-310 Q1)");
        admin.RequestTimeoutMs.Should().Be(10_000);
        admin.RequestTimeout.Should().Be(TimeSpan.FromSeconds(10));
        BuiltAdminOptions(admin).RequestTimeoutMs.Should().Be(10_000);
    }

    [Fact]
    public void The_connection_reaches_both_clients_as_the_host_wrote_it()
    {
        KafkaClusterDefinition definition = Definition(Host());

        foreach (DekafEndpoint endpoint in new[] { DekafClientSettings.ConsumerEndpoint(definition), DekafClientSettings.AdminEndpoint(definition) })
        {
            endpoint.BootstrapServers.Should().Equal("broker-1:9092", "broker-2:9092");
            endpoint.UseTls.Should().BeTrue();
            endpoint.DekafSasl.Should().Be(DekafSaslMechanism.ScramSha512);
            endpoint.Username.Should().Be("app");
            endpoint.Password.Should().Be("s3cr3t-pa55");
        }

        BuiltAdminOptions(DekafClientSettings.Admin(definition, TimeSpan.FromSeconds(1))).SaslMechanism.Should().Be(DekafSaslMechanism.ScramSha512);
    }

    [Fact]
    public void The_client_id_ends_in_data_studio_and_is_made_of_safe_characters()
    {
        KafkaClusterDefinition definition = Definition(Host());

        DekafClientSettings.ConsumerEndpoint(definition).ClientId.Should().Be("my-app-1.data-studio");
        DekafClientSettings.AdminEndpoint(definition).ClientId.Should().Be("my-app-1.data-studio");
        DekafClientSettings.ClientId(null).Should().Be("dekaf.data-studio");
        DekafClientSettings.ClientId(new string('a', 400)).Should().HaveLength(255).And.EndWith(".data-studio");
    }

    [Fact]
    public void A_connection_with_no_mechanism_carries_no_credentials()
    {
        KafkaClusterDefinition definition = Definition(new KafkaConnection
        {
            BootstrapServers = "broker:9092",
            SaslMechanism = KafkaSaslMechanism.None,
            SaslUsername = "ignored",
            SaslPassword = "ignored",
        });

        DekafEndpoint endpoint = DekafClientSettings.ConsumerEndpoint(definition);

        endpoint.Username.Should().BeNull();
        endpoint.Password.Should().BeNull();
        endpoint.UseTls.Should().BeFalse();
        BuiltAdminOptions(DekafClientSettings.Admin(definition, TimeSpan.FromSeconds(1))).SaslPassword.Should().BeNull();
    }

    [Fact]
    public void The_password_is_never_printed()
    {
        KafkaClusterDefinition definition = Definition(Host());
        DekafConsumerSettings consumer = Consumer();

        DekafClientSettings.ConsumerEndpoint(definition).ToString().Should().NotContain("s3cr3t-pa55").And.Contain("Password = set");
        consumer.ToString().Should().NotContain("s3cr3t-pa55");
        DekafClientSettings.Admin(definition, TimeSpan.FromSeconds(1)).ToString().Should().NotContain("s3cr3t-pa55");
    }

    [Fact]
    public void Every_client_closes_an_idle_connection_after_three_minutes_and_reconnects_from_500_ms_to_10_s()
    {
        // 310-E (#109 7): below the four minutes some managed services cut an idle connection at, and a backoff that is patient and never longer than a call's deadline. The admin client is the driver's only
        // connection pool of that kind since 370-D (the fresh-metadata pool is gone); the scan consumer's builder is given the same three, which the IL test below pins as the only calls it makes.
        DekafAdminSettings admin = DekafClientSettings.Admin(Definition(Host()), TimeSpan.FromSeconds(10));
        global::Dekaf.Admin.AdminClientOptions adminOptions = BuiltAdminOptions(admin);
        DekafConsumerSettings consumer = Consumer(timeout: TimeSpan.FromSeconds(10));

        adminOptions.ConnectionsMaxIdleMs.Should().Be(180_000);
        adminOptions.ReconnectBackoffMs.Should().Be(500);
        adminOptions.ReconnectBackoffMaxMs.Should().Be(10_000);
        DekafConsumerSettings.ConnectionsMaxIdle.Should().Be(TimeSpan.FromMinutes(3));
        consumer.ReconnectBackoff.Should().Be(TimeSpan.FromMilliseconds(500));
        consumer.ReconnectBackoffMax.Should().Be(TimeSpan.FromSeconds(10));
        DekafConnectionSettings.IdleClose.Should().BeLessThan(TimeSpan.FromMinutes(4));
    }

    [Theory]
    [InlineData(10_000, 500, 10_000)]
    [InlineData(30_000, 500, 10_000)]
    [InlineData(4_000, 500, 4_000)]
    [InlineData(300, 300, 300)]
    public void The_reconnect_backoff_is_never_longer_than_a_calls_deadline(int requestTimeoutMs, int expectedStartMs, int expectedMaxMs)
    {
        TimeSpan deadline = TimeSpan.FromMilliseconds(requestTimeoutMs);
        DekafAdminSettings admin = DekafClientSettings.Admin(Definition(Host()), deadline);

        admin.ReconnectBackoff.Should().Be(TimeSpan.FromMilliseconds(expectedStartMs));
        admin.ReconnectBackoffMax.Should().Be(TimeSpan.FromMilliseconds(expectedMaxMs));
        admin.ReconnectBackoffMax.Should().BeLessThanOrEqualTo(deadline);
        admin.ReconnectBackoff.Should().BeLessThanOrEqualTo(admin.ReconnectBackoffMax, "Dekaf refuses a maximum below the first backoff");
        BuiltAdminOptions(admin).ReconnectBackoffMaxMs.Should().Be(expectedMaxMs);
        Consumer(timeout: deadline).ReconnectBackoffMax.Should().Be(TimeSpan.FromMilliseconds(expectedMaxMs));
    }

    [Fact]
    public void The_consumer_builder_made_from_the_settings_carries_the_connection_settings()
    {
        // The builder's own state, read back by reflection at the floor Dekaf (v1.31.0: _connectionsMaxIdleMs, _reconnectBackoffMs, _reconnectBackoffMaxMs): the three calls are made with the settings' values.
        global::Dekaf.ConsumerBuilder<string, byte[]> builder = Consumer(timeout: TimeSpan.FromSeconds(10)).CreateBuilder(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

        static int Field(object target, string name) =>
            (int) (target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(target)
                ?? throw new InvalidOperationException($"Dekaf's ConsumerBuilder has no field {name}: the floor moved, so read its source again."));

        Field(builder, "_connectionsMaxIdleMs").Should().Be(180_000);
        Field(builder, "_reconnectBackoffMs").Should().Be(500);
        Field(builder, "_reconnectBackoffMaxMs").Should().Be(10_000);
    }

    [Fact]
    public void The_builder_is_given_exactly_these_settings_and_no_others_so_no_group_no_interceptor_and_no_offset_commit_is_among_them()
    {
        // The builder cannot be read back, so the compiled method that applies the settings is read: the full set of ConsumerBuilder members it calls is compared with the expected set, not a
        // subset of it. A call added (WithGroupId, WithEnableAutoCommit, RegisterMetricForSubscription...) or removed (WithAllowAutoCreateTopics) fails here.
        MethodInfo create = typeof(DekafConsumerSettings).GetMethod(nameof(DekafConsumerSettings.CreateBuilder))!;
        List<string> unresolved = [];
        MethodBase[] calls = [.. ForbiddenDekafCallsTests.CalledMethods(create, unresolved).Where(static x => x.DeclaringType?.Assembly.GetName().Name == "Dekaf")];

        unresolved.Should().BeEmpty();
        calls.Where(static x => x.DeclaringType!.Name.StartsWith("ConsumerBuilder", StringComparison.Ordinal) && !x.IsConstructor).Select(static x => x.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Should().Equal(
                "UseTls",
                "WithAdaptiveConnections",
                "WithAdaptiveFetchSizing",
                "WithAllowAutoCreateTopics",
                "WithAutoOffsetReset",
                "WithBootstrapResolveTimeout",
                "WithBootstrapServers",
                "WithCheckCrcs",
                "WithClientId",
                "WithClientStateListener",
                "WithConnectionsMaxIdle",
                "WithConnectionsPerBroker",
                "WithDefaultApiTimeout",
                "WithFetchBufferMemory",
                "WithFetchMaxBytes",
                "WithGroupInstanceId",
                "WithIsolationLevel",
                "WithLoggerFactory",
                "WithMaxDecompressedBatchBytes",
                "WithMaxPartitionFetchBytes",
                "WithMetadataMaxAge",
                "WithMetricsPush",
                "WithPartitionEof",
                "WithPrefetchPipelineDepth",
                "WithQueuedMaxMessagesKbytes",
                "WithQueuedMinMessages",
                "WithRebalanceListener",
                "WithReconnectBackoff",
                "WithReconnectBackoffMax",
                "WithSaslPlain",
                "WithSaslScramSha256",
                "WithSaslScramSha512");
        calls.Select(static x => x.DeclaringType!.Name + "." + x.Name).Where(static x => x.StartsWith("Kafka.", StringComparison.Ordinal)).Should().Equal("Kafka.CreateConsumer");
    }

    [Fact]
    public void The_admin_builder_is_given_exactly_these_settings_and_no_others_so_nothing_can_write_through_it()
    {
        // The admin client has no group at all, and its builder is given the connection, the callback, then the overrides and nothing else: the compiled method is read, as the consumer's above.
        MethodInfo create = typeof(DekafAdminSettings).GetMethod(nameof(DekafAdminSettings.CreateBuilder))!;
        List<string> unresolved = [];
        MethodBase[] calls = [.. ForbiddenDekafCallsTests.CalledMethods(create, unresolved).Where(static x => x.DeclaringType?.Assembly.GetName().Name == "Dekaf")];

        unresolved.Should().BeEmpty();
        calls.Where(static x => x.DeclaringType!.Name.StartsWith("AdminClientBuilder", StringComparison.Ordinal) && !x.IsConstructor).Select(static x => x.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Should().Equal(
                "UseTls",
                "WithAllowAutoTopicCreation",
                "WithBootstrapServers",
                "WithClientId",
                "WithClientStateListener",
                "WithConnectionsMaxIdle",
                "WithLoggerFactory",
                "WithMetadataMaxAge",
                "WithMetricsPush",
                "WithReconnectBackoff",
                "WithReconnectBackoffMax",
                "WithRequestTimeout",
                "WithSaslPlain",
                "WithSaslScramSha256",
                "WithSaslScramSha512");
    }

    [Fact]
    public async Task The_driver_copies_of_dekafs_two_internal_defaults_equal_the_ones_a_bare_consumer_is_built_with()
    {
        // Dekaf keeps DefaultMaxDecompressedBatchBytes (100 MiB) and DefaultQueuedMinMessages (100,000) in internal constants, so the driver holds its own copies and a callback cannot move them (D41). A consumer built straight
        // from Dekaf's builder, with none of the driver's overrides, shows the defaults; a Dekaf that changes one fails here, at the floor and at the latest.
        await using global::Dekaf.Consumer.IKafkaConsumer<string, byte[]> bare = global::Dekaf.Kafka.CreateConsumer<string, byte[]>().WithBootstrapServers("127.0.0.1:1").Build();
        global::Dekaf.Consumer.ConsumerOptions options = DekafBuilt.ConsumerOptions(bare);

        DekafConsumerSettings.MaxDecompressedBatchBytes.Should().Be(options.MaxDecompressedBatchBytes);
        DekafConsumerSettings.QueuedMinMessages.Should().Be(options.QueuedMinMessages);
        DekafConsumerSettings.MaxDecompressedBatchBytes.Should().Be(100 * 1024 * 1024);
    }

    [Fact]
    public void The_decompression_bound_is_above_the_engines_own_fetch_sizes()
    {
        // The bound is on a batch after decompression, and a batch is never larger than a fetch compressed: with the bound above the engine's own fetch sizes, a batch that is not hugely compressible is never refused.
        DekafConsumerSettings settings = Consumer();

        settings.FetchMaxBytes.Should().BeLessThan(DekafConsumerSettings.MaxDecompressedBatchBytes);
        settings.MaxPartitionFetchBytes.Should().BeLessThan(DekafConsumerSettings.MaxDecompressedBatchBytes);
    }

    [Fact]
    public async Task The_consumer_is_built_with_the_bound_and_the_prefetch_floor_of_the_driver_with_a_callback_or_without_one()
    {
        foreach (bool withCallback in new[] { false, true })
        {
            DekafEndpoint endpoint = Consumer().Endpoint with { Callback = withCallback ? new Action<global::Dekaf.ConsumerBuilder<string, byte[]>>(static b => b.WithMaxDecompressedBatchBytes(1).WithQueuedMinMessages(1)) : null };
            await using global::Dekaf.Consumer.IKafkaConsumer<string, byte[]> consumer = (Consumer() with { Endpoint = endpoint }).CreateBuilder(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).Build();
            global::Dekaf.Consumer.ConsumerOptions options = DekafBuilt.ConsumerOptions(consumer);

            options.MaxDecompressedBatchBytes.Should().Be(DekafConsumerSettings.MaxDecompressedBatchBytes, "callback: " + withCallback);
            options.QueuedMinMessages.Should().Be(DekafConsumerSettings.QueuedMinMessages, "callback: " + withCallback);
        }
    }
}
