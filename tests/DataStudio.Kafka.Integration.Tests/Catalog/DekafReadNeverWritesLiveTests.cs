using Confluent.Kafka;
using Confluent.Kafka.Admin;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;

using Microsoft.Extensions.Logging.Abstractions;

using DekafAdminClient = Dekaf.Admin.AdminClient;
using DekafAdminClientOptions = Dekaf.Admin.AdminClientOptions;
using DekafErrorCode = Dekaf.Protocol.ErrorCode;
using DekafTopicPartition = Dekaf.TopicPartition;
using DekafSaslMechanism = Dekaf.Security.Sasl.SaslMechanism;

namespace DataStudio.Kafka.Integration.Tests.Catalog;

/// <summary>
/// AGENTS.md hard rule 17 on the broker, for the Dekaf driver's metadata and admin reads (the twin of <c>ReadNeverWritesMetadataLiveTests</c>), on Kafka 4.4 as <c>admin</c>, who may create
/// topics on a broker that auto-creates them. SPIKE-310 Q1: Dekaf's <c>DescribeTopicsAsync</c> sends a single-topic metadata request that creates the topic under the default
/// <c>MetadataOptions</c>; the driver builds its admin client with <c>AllowAutoTopicCreation = false</c>, asks about topics with <c>DescribeTopicPartitionsAsync</c>, never calls
/// <c>DescribeTopicsAsync</c>, and replaces the admin client when its cached leaders disagree with the fresh answer (<c>AlignRouting</c>, D38).
/// </summary>
[Collection(KafkaCollections.V4)]
public sealed class DekafReadNeverWritesLiveTests(Kafka4Fixture fixture)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static bool Exists(KafkaFixture fixture, string topic) => LiveContractCluster.TopicExists(fixture, topic);

    private KafkaClusterDefinition Definition()
    {
        KafkaEngineOptions options = new();
        options.UseDekaf();
        options.AddCluster("live", fixture.Connection("admin"));
        return new KafkaClusterRegistry(options).Get("live");
    }

    [Fact]
    public async Task The_control_proves_this_broker_would_have_created_the_topic_for_a_default_Dekaf_admin_client()
    {
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("dekaf-control");

        await using (DekafAdminClient plain = new(new DekafAdminClientOptions
        {
            BootstrapServers = [fixture.Bootstrap],
            SaslMechanism = DekafSaslMechanism.Plain,
            SaslUsername = "admin",
            SaslPassword = KafkaFixture.Password("admin"),
        }))
        {
            await plain.DescribeTopicsAsync([topic], Token);
        }

        // The broker creates the topic as it answers, and lists it a moment later: a wait on that condition, bounded.
        SpinWait.SpinUntil(() => Exists(fixture, topic), TimeSpan.FromSeconds(15)).Should().BeTrue("Dekaf's DescribeTopicsAsync creates the topic under its defaults here: the tests below mean something");

        using IAdminClient delete = new AdminClientBuilder(fixture.Client("admin")).Build();
        await delete.DeleteTopicsAsync([topic]);
    }

    [Fact]
    public async Task The_drivers_admin_settings_make_the_same_call_the_control_makes_create_nothing()
    {
        // The true twin of the control: the same client and the same DescribeTopicsAsync call, built from the driver's own settings. Remove AllowAutoTopicCreation = false from them and this fails.
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("dekaf-override");
        KafkaClusterDefinition definition = Definition();
        DekafAdminSettings settings = DekafClientSettings.Admin(definition, TimeSpan.FromSeconds(10));

        settings.AllowAutoTopicCreation.Should().BeFalse();

        await using (DekafAdminClient twin = new(settings.ToOptions(), loggerFactory: null, settings.ToMetadataOptions()))
        {
            await twin.DescribeTopicsAsync([topic], Token);
        }

        Exists(fixture, topic).Should().BeFalse("the driver's admin client is built with AllowAutoTopicCreation = false, so the call the control shows creating a topic creates none");
    }

    [Fact]
    public async Task The_drivers_admin_facade_reads_create_nothing_for_a_topic_that_is_not_there()
    {
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("dekaf-facade");

        using (DekafAdminReads admin = DekafWireFactory.BuildAdmin(Definition(), TimeSpan.FromSeconds(10), new DekafClientLoggers(new KafkaEngineLoggers(NullLoggerFactory.Instance))))
        {
            DekafMetadataView view = await admin.ReadMetadataAsync(Token);
            view.Topic(topic).Should().BeNull();
            (await admin.DescribeTopicPartitionsAsync([topic], Token)).Should().ContainKey(topic).WhoseValue.ErrorCode.Should().NotBe(DekafErrorCode.None);
            await admin.DescribeConfigsAsync(topic, Token).ContinueWith(static _ => { }, TaskScheduler.Default);
        }

        Exists(fixture, topic).Should().BeFalse();
    }

    [Fact]
    public async Task A_partition_added_after_the_admin_client_started_replaces_the_client_and_is_then_asked_for_its_offsets()
    {
        // D38: Dekaf's ListOffsets routes by the client's own cache. The facade replaces the client when the fresh answer and that cache disagree, and sends no single-topic request to do so.
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("dekaf-align");
        await cluster.CreateTopicAsync(topic, 1);
        await cluster.ProduceAsync(topic, 0, [LiveRecords.At(0, "k", "v")]);

        using DekafAdminReads admin = DekafWireFactory.BuildAdmin(Definition(), TimeSpan.FromSeconds(10), new DekafClientLoggers(new KafkaEngineLoggers(NullLoggerFactory.Instance)));

        // The first call starts the client and fills its cache.
        (await admin.DescribeTopicPartitionsAsync([topic], Token)).Should().ContainKey(topic);
        admin.AlignRouting(await admin.ReadMetadataAsync(Token), [new DekafTopicPartition(topic, 0)]).Should().BeFalse("the client's cache and the fresh answer agree");

        await cluster.AddPartitionsAsync(topic, 2);
        await cluster.ProduceAsync(topic, 1, [LiveRecords.At(0, "k", "v"), LiveRecords.At(1, "k", "v")]);

        DekafMetadataView view = await admin.ReadMetadataAsync(Token);

        admin.AlignRouting(view, [new DekafTopicPartition(topic, 1)]).Should().BeTrue("the client's cache has no leader for the new partition");

        IReadOnlyDictionary<DekafTopicPartition, global::Dekaf.Admin.ListOffsetsResultInfo> offsets = await admin.ListOffsetsAsync(
            [new global::Dekaf.Admin.TopicPartitionOffsetSpec { TopicPartition = new DekafTopicPartition(topic, 1), Spec = global::Dekaf.Admin.OffsetSpec.Latest }],
            global::Dekaf.Protocol.Messages.IsolationLevel.ReadUncommitted,
            Token);

        offsets[new DekafTopicPartition(topic, 1)].Offset.Should().Be(2);
        admin.AlignRouting(view, [new DekafTopicPartition(topic, 1)]).Should().BeFalse("the new client knows the partition");
    }

    [Fact]
    public async Task Every_wire_call_the_engine_makes_about_a_missing_topic_creates_nothing_through_the_drivers_own_wire()
    {
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("dekaf-wire");
        IKafkaWire wire = cluster.Wire;

        await wire.DescribeTopicsAsync([new KafkaTopicName(topic)], Token);
        await wire.DescribeTopicConfigAsync(new KafkaTopicName(topic), Token);
        await wire.ListOffsetsAsync([new WirePartition(topic, 0)], WireOffsetSpec.Latest, WireIsolation.ReadCommitted, Token);
        await wire.ListGroupOffsetsAsync("data-studio-absent-" + fixture.RunId, [new WirePartition(topic, 0)], Token);
        await wire.GetMetadataAsync(Token);

        Exists(fixture, topic).Should().BeFalse();
    }

    [Fact]
    public async Task A_group_read_joins_no_group_and_creates_none()
    {
        // D50: Dekaf's group offsets read is an admin call with no consumer under it, so there is no handle to join anything with.
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("dekaf-lag");
        await cluster.CreateTopicAsync(topic, 1);
        await cluster.ProduceAsync(topic, 0, [LiveRecords.At(0, "k", "v")]);
        string asked = "data-studio-never-joined-" + Guid.NewGuid().ToString("N")[..8];

        WireResult<IReadOnlyList<WireGroupOffset>> read = await cluster.Wire.ListGroupOffsetsAsync(asked, [new WirePartition(topic, 0)], Token);
        read.IsOk.Should().BeTrue("a group that does not exist has no committed offsets, which is an answer");
        read.Value.Should().ContainSingle().Which.Committed.Should().BeNull();

        using IAdminClient client = new AdminClientBuilder(fixture.Client("admin")).Build();
        ListConsumerGroupsResult groups = await client.ListConsumerGroupsAsync();
        (groups.Valid ?? []).Select(static x => x.GroupId).Should().NotContain(asked, "the asked group was never joined");
    }
}
