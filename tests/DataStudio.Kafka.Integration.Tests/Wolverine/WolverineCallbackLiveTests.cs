using Confluent.Kafka;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Decoding;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Windows;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;

using JasperFx.CodeGeneration;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Wolverine;
using Wolverine.Kafka;

using DekafSaslMechanism = Dekaf.Security.Sasl.SaslMechanism;

namespace DataStudio.Kafka.Integration.Tests.Wolverine;

/// <summary>
/// 360-C on Kafka 4.4: a Wolverine 7 application whose credentials, TLS or hostile settings are only in its builder callbacks, read by the studio's Dekaf driver. The studio runs Wolverine's consumer and admin callbacks on its own
/// clients, the driver's settings last, behind a read-only check (D37): a callback that sets only credentials and TLS lists the cluster and reads and scans it; one that sets a group id, an interceptor or a record filter leaves
/// it unlisted with a sentence that names a kind and no value; one that completes a mechanism (OAuth bearer) is refused by the Confluent driver, which cannot run it. The application is a sender only, so it opens no group of its
/// own and everything the broker shows afterwards is the studio's.
/// </summary>
internal static class WolverineCallbackHost
{
    /// <summary>The application's sender topic: the one endpoint, which the adapter discovers.</summary>
    public const string Service = "wolv-cb";

    /// <summary>Builds and starts a sender-only Wolverine 7 application with the callbacks of <paramref name="configure" />, and the studio's Kafka module beside it on <paramref name="driver" />.</summary>
    public static async Task<WebApplication> StartAsync(
        string bootstrap,
        string topic,
        KafkaDriverKind driver,
        Action<KafkaTransportExpression> configure,
        CancellationToken cancellationToken)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddWolverine(options =>
        {
            options.ServiceName = Service;
            configure(options.UseKafka(bootstrap));
            options.PublishMessage<WolverineLiveFact>().ToKafkaTopic(topic);
            options.Durability.Mode = DurabilityMode.Solo;
            options.Discovery.DisableConventionalDiscovery();
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static;
        });
        builder.Services.AddDataStudio().AddKafka(kafka =>
        {
            _ = driver == KafkaDriverKind.Dekaf ? kafka.UseDekaf() : kafka.UseConfluent();
            kafka.UseWolverineKafka();
        });

        WebApplication app = builder.Build();
        await app.StartAsync(cancellationToken);
        return app;
    }
}

/// <summary>A scan through the registered scanner of a started application, over the whole of one topic.</summary>
internal static class CallbackScan
{
    /// <summary>Plans, starts and waits for a scan of <paramref name="topic" /> and returns its stop reason and the number of matches.</summary>
    /// <param name="services">The application's services.</param>
    /// <param name="topic">The topic.</param>
    /// <param name="cancellationToken">The test's token.</param>
    public static async Task<(KafkaScanStopReason StopReason, int Matches)> RunAsync(IServiceProvider services, string topic, CancellationToken cancellationToken)
    {
        IKafkaScanner scanner = services.GetRequiredService<IKafkaScanner>();
        KafkaScanOwner owner = new("wolverine-callback-live");
        KafkaScanRequest request = new("wolverine", [new KafkaTopicName(topic)], new KafkaWindow(LiveScanEngine.T0.AddHours(-1), LiveScanEngine.Beyond), null, KafkaReadGrant.Envelope);
        KafkaScanPlan plan = await scanner.PlanAsync(request, owner, cancellationToken);

        plan.Errors.Should().BeEmpty();

        KafkaScanStart started = scanner.Start(plan, owner, confirmed: true);
        started.Refusal.Should().BeNull();

        await using KafkaScanHandle handle = started.Handle!;
        KafkaScanResult result = await handle.Result.WaitAsync(TimeSpan.FromMinutes(3), cancellationToken);

        return (result.StopReason, handle.Matches.Count);
    }
}

/// <summary>The topics and groups a broker lists, asked as <c>admin</c> by an admin client that creates nothing.</summary>
internal static class BrokerInventory
{
    /// <summary>Every topic and every group, as text, sorted.</summary>
    /// <param name="fixture">The broker.</param>
    public static string[] Of(KafkaFixture fixture)
    {
        using IAdminClient admin = new AdminClientBuilder(new AdminClientConfig(fixture.Client("admin")) { AllowAutoCreateTopics = false }).Build();
        Metadata metadata = admin.GetMetadata(TimeSpan.FromSeconds(15));

        return
        [
            .. metadata.Topics.Select(static x => "topic " + x.Topic),
            .. admin.ListGroups(TimeSpan.FromSeconds(15)).Select(static x => "group " + x.Group),
        ];
    }
}

/// <summary>
/// The positive proof (decision 11): the cluster's SCRAM credentials are only in <c>ConfigureConsumerBuilders</c>, <c>ConfigureAdminClientBuilders</c> and <c>ConfigureProducerBuilders</c>; the curated connection names the servers
/// and nothing else. The Dekaf driver lists the cluster, reads its metadata (the admin client and the fresh-metadata pool, both with the callback's credentials), scans its topic, and the broker, asked as a principal that could have
/// created anything, shows that no topic and no group appeared.
/// </summary>
[Collection(KafkaCollections.V4Scram)]
public sealed class WolverineCallbackScramLiveTests(ScramKafka4Fixture broker)
{
    private const int Records = 30;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class ThrowingKeyDeserializer : global::Dekaf.Serialization.IDeserializer<string>
    {
        public string Deserialize(ReadOnlyMemory<byte> data, global::Dekaf.Serialization.SerializationContext context) => throw new InvalidOperationException("a key deserializer ran in a raw scan");
    }

    [KafkaFact]
    public async Task A_cluster_whose_scram_credentials_are_only_in_builder_callbacks_is_listed_read_and_scanned_by_the_dekaf_driver_and_nothing_is_created()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await using LiveContractCluster seed = LiveContractCluster.Open(broker);
        string topic = seed.NewTopic("wolvcb");
        await seed.CreateTopicAsync(topic, 3);

        for (int i = 0; i < Records; i++)
        {
            await seed.ProduceAsync(topic, i % 3, [LiveRecords.At(i, "k-" + i, "v-" + i)]);
        }

        string[] before = BrokerInventory.Of(broker);
        string ghost = seed.NewTopic("wolvcb-ghost");

        before.Should().NotContain("topic " + ghost);

        await using WebApplication app = await WolverineCallbackHost.StartAsync(
            broker.Bootstrap,
            topic,
            KafkaDriverKind.Dekaf,
            static expression => expression
                // The consumer's callback also sets a key deserializer that throws: the scan reads raw batches and never deserializes, so it must not affect the scan (decision 2).
                .ConfigureConsumerBuilders(static b => b.WithSaslScramSha256(ScramKafka4Fixture.ScramUser, ScramKafka4Fixture.ScramPassword).WithKeyDeserializer(new ThrowingKeyDeserializer()))
                .ConfigureAdminClientBuilders(static b => b.WithSaslScramSha256(ScramKafka4Fixture.ScramUser, ScramKafka4Fixture.ScramPassword))
                .ConfigureProducerBuilders(static b => b.WithSaslScramSha256(ScramKafka4Fixture.ScramUser, ScramKafka4Fixture.ScramPassword)),
            Token);

        try
        {
            KafkaClusterRegistry registry = app.Services.GetRequiredService<KafkaClusterRegistry>();

            registry.Notes.Should().BeEmpty();
            KafkaNeutralConnection neutral = registry.Get("wolverine").Connection.Should().BeOfType<KafkaNeutralConnection>().Subject;
            neutral.Consumer.SaslMechanism.Should().Be(KafkaSaslMechanism.None, "the curated options carry no credentials: they are only in the callbacks");
            neutral.Consumer.ClientCallback.Should().NotBeNull();
            neutral.Admin.ClientCallback.Should().NotBeNull();

            // The metadata reads: the admin client and the fresh-metadata pool both authenticate with what the callback set.
            IKafkaDiagnostics diagnostics = app.Services.GetRequiredService<IKafkaDiagnostics>();
            KafkaClusterStatus status = await diagnostics.GetClusterAsync("wolverine", [topic, ghost], Token);

            status.Problem.Should().BeNull();
            status.BrokerCount.Should().BeGreaterThan(0);
            status.Topics.Should().HaveCount(2);
            status.Topics.Single(x => x.Topic == topic).Listed.Should().BeTrue();

            // A topic that does not exist, asked about through the diagnostics: the driver reads metadata only with all-topics requests, so this read never reaches the callback-built admin client's metadata layer.
            // The answer is "not listed", and the broker inventory below, taken as a super user, shows the engine created nothing. The flag itself (AllowAutoTopicCreation = false) is pinned by DekafCallbackCheckTests.
            status.Topics.Single(x => x.Topic == ghost).Listed.Should().BeFalse();
            (await diagnostics.GetTopicAsync("wolverine", ghost, Token)).Problem.Should().NotBeNull("a missing topic is a value, never a topic");

            KafkaTopicStatus offsets = await diagnostics.GetTopicAsync("wolverine", topic, Token);

            offsets.Problem.Should().BeNull();
            offsets.OffsetsProblem.Should().BeNull();
            offsets.Partitions.Should().HaveCount(3);

            // The scan: the callback's credentials reach the scan consumer, which reads every record.
            (KafkaScanStopReason stopReason, int matches) = await CallbackScan.RunAsync(app.Services, topic, Token);

            stopReason.Should().Be(KafkaScanStopReason.Completed);
            matches.Should().Be(Records);
        }
        finally
        {
            await app.StopAsync(Token);
        }

        // As a super user, the studio's clients could have created a topic or a group. The broker lists exactly what it listed before.
        BrokerInventory.Of(broker).Should().BeEquivalentTo(before, "the metadata reads and the scan created no topic and no group, as a principal that could have");
    }

    [KafkaFact]
    public async Task The_control_without_the_callbacks_cannot_read_the_listener_so_the_proof_above_means_something()
    {
        // Anti-vacuity: the same application and the same listener with the callbacks left out. The broker demands SASL, so the admin read fails: it is the callbacks' credentials that made the read above work.
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await using LiveContractCluster seed = LiveContractCluster.Open(broker);
        string topic = seed.NewTopic("wolvcb-control");
        await seed.CreateTopicAsync(topic, 1);

        await using WebApplication app = await WolverineCallbackHost.StartAsync(broker.Bootstrap, topic, KafkaDriverKind.Dekaf, static _ => { }, Token);

        try
        {
            KafkaClusterStatus status = await app.Services.GetRequiredService<IKafkaDiagnostics>().GetClusterAsync("wolverine", [topic], Token);

            status.Problem.Should().NotBeNull("a client with no credentials is refused by a SASL listener");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    [KafkaFact]
    public async Task The_same_cluster_through_the_Confluent_driver_is_listed_as_today_because_it_ignores_the_callbacks()
    {
        // The Confluent driver cannot run Dekaf's builders, so it ignores the callbacks, as it always did, and lists the cluster: the neutral connection reaches the SASL listener with no credentials, which the broker refuses.
        // Refusing the cluster instead would regress a Wolverine 7 host whose callbacks only tune timeouts.
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await using LiveContractCluster seed = LiveContractCluster.Open(broker);
        string topic = seed.NewTopic("wolvcb-confluent");
        await seed.CreateTopicAsync(topic, 1);

        await using WebApplication app = await WolverineCallbackHost.StartAsync(
            broker.Bootstrap,
            topic,
            KafkaDriverKind.Confluent,
            static expression => expression.ConfigureAdminClientBuilders(static b => b.WithSaslScramSha256(ScramKafka4Fixture.ScramUser, ScramKafka4Fixture.ScramPassword))
                .ConfigureConsumerBuilders(static b => b.WithSaslScramSha256(ScramKafka4Fixture.ScramUser, ScramKafka4Fixture.ScramPassword))
                .ConfigureProducerBuilders(static b => b.WithSaslScramSha256(ScramKafka4Fixture.ScramUser, ScramKafka4Fixture.ScramPassword)),
            Token);

        try
        {
            KafkaClusterRegistry registry = app.Services.GetRequiredService<KafkaClusterRegistry>();

            registry.Notes.Should().BeEmpty();
            registry.TryGet("wolverine", out _).Should().BeTrue("a callback beside curated options is ignored by the Confluent driver, never refused");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }
}

/// <summary>
/// The hostile matrix and the mechanism a callback completes, on the plain Kafka 4.4 broker: each callback leaves the cluster unlisted with a sentence that names a kind and never a value, and the Confluent driver, which cannot run
/// a builder, refuses a cluster whose mechanism only a callback completes with the sentence that says so.
/// </summary>
[Collection(KafkaCollections.V4)]
public sealed class WolverineCallbackHostileLiveTests(Kafka4Fixture broker)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class Interceptor : global::Dekaf.Consumer.IConsumerInterceptor<string, byte[]>
    {
        public global::Dekaf.Consumer.ConsumeResult<string, byte[]> OnConsume(global::Dekaf.Consumer.ConsumeResult<string, byte[]> result) => result;

        public void OnCommit(IReadOnlyList<global::Dekaf.TopicPartitionOffset> offsets)
        {
        }
    }

    private sealed class DropAll : global::Dekaf.Consumer.IConsumerRecordFilter
    {
        public bool ShouldDeserialize(scoped in global::Dekaf.Consumer.ConsumerRecordFilterContext context) => false;
    }

    private static void Plain(KafkaTransportExpression expression) =>
        expression.ConfigureClient(static client =>
        {
            client.SaslMechanism = DekafSaslMechanism.Plain;
            client.SaslUsername = "admin";
            client.SaslPassword = KafkaFixture.Password("admin");
        });

    private async Task<(string[] Notes, bool Listed)> RunAsync(string label, Action<KafkaTransportExpression> hostile)
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await using LiveContractCluster seed = LiveContractCluster.Open(broker);
        string topic = seed.NewTopic(label);
        await seed.CreateTopicAsync(topic, 1);

        await using WebApplication app = await WolverineCallbackHost.StartAsync(
            broker.Bootstrap,
            topic,
            KafkaDriverKind.Dekaf,
            expression =>
            {
                Plain(expression);
                hostile(expression);
            },
            Token);

        try
        {
            KafkaClusterRegistry registry = app.Services.GetRequiredService<KafkaClusterRegistry>();

            return ([.. registry.Notes.Select(static x => x.Text)], registry.TryGet("wolverine", out _));
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    [KafkaFact]
    public async Task A_callback_that_sets_a_group_id_leaves_the_cluster_unlisted_with_a_sentence_that_names_no_value()
    {
        (string[] notes, bool listed) = await RunAsync("hostile-group", static e => e.ConfigureConsumerBuilders(static b => b.WithGroupId("secret-group-id")));

        listed.Should().BeFalse();
        notes.Should().ContainSingle().Which.Should().Contain("a builder callback of its consumer sets a consumer group id").And.Contain("so it was not listed").And.NotContain("secret-group-id");
        BrokerInventory.Of(broker).Should().NotContain("group secret-group-id", "the check ran before the consumer connected");
    }

    [KafkaFact]
    public async Task A_callback_that_registers_an_interceptor_leaves_the_cluster_unlisted()
    {
        (string[] notes, bool listed) = await RunAsync("hostile-interceptor", static e => e.ConfigureConsumerBuilders(static b => b.AddInterceptor(new Interceptor())));

        listed.Should().BeFalse();
        notes.Should().ContainSingle().Which.Should().Contain("registers an interceptor");
    }

    [KafkaFact]
    public async Task A_callback_that_sets_a_record_filter_leaves_the_cluster_unlisted()
    {
        (string[] notes, bool listed) = await RunAsync("hostile-filter", static e => e.ConfigureConsumerBuilders(static b => b.WithRecordFilter(new DropAll())));

        listed.Should().BeFalse();
        notes.Should().ContainSingle().Which.Should().Contain("sets a record filter");
    }

    [KafkaFact]
    public async Task An_admin_callback_that_names_other_servers_leaves_the_cluster_unlisted()
    {
        (string[] notes, bool listed) = await RunAsync("hostile-servers", static e => e.ConfigureAdminClientBuilders(static b => b.WithBootstrapServers("elsewhere.invalid:9092")));

        listed.Should().BeFalse();
        notes.Should().ContainSingle().Which.Should().Contain("its admin client").And.Contain("connects to other servers than the cluster's options name");
    }

    [KafkaFact]
    public void A_mechanism_kept_in_callbacks_is_listed_through_the_dekaf_driver_and_refused_by_the_confluent_driver()
    {
        // Wolverine 7 itself refuses a curated SaslMechanism of OAuthBearer, GSSAPI or MSK IAM when its transport connects ("Leave SaslMechanism unset and configure it on the client builders"), so a started host never has one: its
        // callbacks carry the whole mechanism and the curated options say none. A mechanism named in the options is what a host that has not connected yet, or hand-built options, show, and the adapter carries its name for the drivers to
        // judge. This test therefore never starts Wolverine: the real WolverineOptions, the real adapter and both real drivers, no broker.
        static KafkaClusterRegistry Registry(KafkaDriverKind driver)
        {
            WolverineOptions wolverine = new() { ServiceName = WolverineCallbackHost.Service };
            wolverine.UseKafka("broker.invalid:9092")
                .ConfigureClient(static client => client.SaslMechanism = DekafSaslMechanism.OAuthBearer)
                .ConfigureConsumerBuilders(static b => b.WithOAuthBearer(static _ => throw new NotSupportedException("no token in this test")))
                .ConfigureAdminClientBuilders(static b => b.WithOAuthBearer(static _ => throw new NotSupportedException("no token in this test")));

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Services.AddSingleton(wolverine);
            builder.Services.AddDataStudio().AddKafka(kafka =>
            {
                _ = driver == KafkaDriverKind.Dekaf ? kafka.UseDekaf() : kafka.UseConfluent();
                kafka.UseWolverineKafka();
            });

            return builder.Build().Services.GetRequiredService<KafkaClusterRegistry>();
        }

        KafkaClusterRegistry dekaf = Registry(KafkaDriverKind.Dekaf);

        dekaf.Notes.Should().NotContain(static x => x.Text.Contains("builder callback", StringComparison.Ordinal), "the host has not started, so the only note is the tenants' (they are listed once it has)");
        dekaf.TryGet("wolverine", out _).Should().BeTrue("a mechanism kept in callbacks is listed through the Dekaf driver, which runs them behind its check");

        KafkaClusterRegistry confluent = Registry(KafkaDriverKind.Confluent);

        confluent.TryGet("wolverine", out _).Should().BeFalse();
        confluent.Notes.Where(static x => x.Text.Contains("builder callback", StringComparison.Ordinal)).Should().ContainSingle().Which.Text.Should().Contain("authenticates with OAuthBearer, which only a builder callback completes").And.Contain("the Confluent driver runs none, so it was not listed");
    }
}

/// <summary>
/// TLS (decision 11), with the fixture's own CA: the curated connection is plain SASL with no TLS and the callbacks turn it on with <c>UseTls(TlsConfig)</c> and a custom CA. The Dekaf driver runs them on its clients: the cluster reaches
/// the TLS listener, and the fresh-metadata pool takes the callback's TLS configuration as the admin client does.
/// </summary>
[Collection(KafkaCollections.V4Tls)]
public sealed class WolverineCallbackTlsLiveTests(TlsKafka4Fixture broker)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [KafkaFact]
    public async Task A_callback_that_sets_a_custom_ca_through_UseTls_reaches_the_tls_listener_through_the_dekaf_driver()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        System.Security.Cryptography.X509Certificates.X509Certificate2Collection roots = broker.DekafTrust!;

        await using LiveContractCluster seed = LiveContractCluster.Open(broker);
        string topic = seed.NewTopic("wolvcb-tls");
        await seed.CreateTopicAsync(topic, 2);
        await seed.ProduceAsync(topic, 0, [LiveRecords.At(0, "k", "v")]);

        await using WebApplication app = await WolverineCallbackHost.StartAsync(
            broker.Bootstrap,
            topic,
            KafkaDriverKind.Dekaf,
            expression => expression
                .ConfigureClient(static client =>
                {
                    client.SaslMechanism = DekafSaslMechanism.Plain;
                    client.SaslUsername = "admin";
                    client.SaslPassword = KafkaFixture.Password("admin");
                })
                .ConfigureConsumerBuilders(b => b.UseTls(new global::Dekaf.Security.TlsConfig { CaCertificateCollection = roots }))
                .ConfigureAdminClientBuilders(b => b.UseTls(new global::Dekaf.Security.TlsConfig { CaCertificateCollection = roots }))
                .ConfigureProducerBuilders(b => b.UseTls(new global::Dekaf.Security.TlsConfig { CaCertificateCollection = roots })),
            Token);

        try
        {
            KafkaClusterRegistry registry = app.Services.GetRequiredService<KafkaClusterRegistry>();

            registry.Notes.Should().BeEmpty();
            registry.Get("wolverine").Connection.Should().BeOfType<KafkaNeutralConnection>().Which.Admin.UseTls.Should().BeFalse("the curated connection says no TLS: the callback turns it on");

            IKafkaDiagnostics diagnostics = app.Services.GetRequiredService<IKafkaDiagnostics>();
            KafkaClusterStatus status = await diagnostics.GetClusterAsync("wolverine", [topic], Token);

            status.Problem.Should().BeNull("the admin client and the fresh-metadata pool reached the TLS listener with the callback's CA");
            status.Topics.Should().ContainSingle().Which.Listed.Should().BeTrue();

            KafkaTopicStatus offsets = await diagnostics.GetTopicAsync("wolverine", topic, Token);

            offsets.Problem.Should().BeNull();
            offsets.Partitions.Should().HaveCount(2);

            // The scan consumer reaches the TLS listener through its own callback's CA, which no metadata read proves.
            (KafkaScanStopReason stopReason, int matches) = await CallbackScan.RunAsync(app.Services, topic, Token);

            stopReason.Should().Be(KafkaScanStopReason.Completed);
            matches.Should().Be(1);
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }
}
