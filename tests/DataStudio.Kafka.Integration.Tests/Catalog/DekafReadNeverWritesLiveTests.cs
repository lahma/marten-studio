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
using DekafSaslMechanism = Dekaf.Security.Sasl.SaslMechanism;

namespace DataStudio.Kafka.Integration.Tests.Catalog;

/// <summary>
/// AGENTS.md hard rule 17 on the broker, for the Dekaf driver's metadata and admin reads (the twin of <c>ReadNeverWritesMetadataLiveTests</c>), on Kafka 4.4 as <c>admin</c>, who may create
/// topics on a broker that auto-creates them. SPIKE-310 Q1: Dekaf's <c>DescribeTopicsAsync</c> sends a single-topic metadata request that creates the topic under the default
/// <c>MetadataOptions</c>; the driver never calls it, builds its admin client with <c>AllowAutoTopicCreation = false</c>, and asks about topics with <c>DescribeTopicPartitionsAsync</c>.
/// </summary>
[Collection(KafkaCollections.V4)]
public sealed class DekafReadNeverWritesLiveTests(Kafka4Fixture fixture)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static bool Exists(KafkaFixture fixture, string topic) => LiveContractCluster.TopicExists(fixture, topic);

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

        Exists(fixture, topic).Should().BeTrue("Dekaf's DescribeTopicsAsync creates the topic under its defaults here: the tests below mean something");

        using IAdminClient delete = new AdminClientBuilder(fixture.Client("admin")).Build();
        await delete.DeleteTopicsAsync([topic]);
    }

    [Fact]
    public async Task The_drivers_admin_client_does_not_create_a_topic_when_asked_about_it_by_name()
    {
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("dekaf-override");

        KafkaEngineOptions options = new();
        options.UseDekaf();
        options.AddCluster("live", fixture.Connection("admin"));
        KafkaClusterDefinition definition = new KafkaClusterRegistry(options).Get("live");

        using (DekafAdminReads admin = DekafWireFactory.BuildAdmin(definition, TimeSpan.FromSeconds(10), new DekafClientLoggers(new KafkaEngineLoggers(NullLoggerFactory.Instance))))
        {
            await admin.ListTopicsAsync(Token);
            (await admin.DescribeTopicPartitionsAsync([topic], Token)).Should().ContainKey(topic).WhoseValue.ErrorCode.Should().NotBe(DekafErrorCode.None);
            await admin.DescribeConfigsAsync(topic, Token).ContinueWith(static _ => { }, TaskScheduler.Default);
        }

        Exists(fixture, topic).Should().BeFalse("the driver's admin client is built with AllowAutoTopicCreation = false");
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
