using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;

namespace DataStudio.Kafka.Integration.Tests.Wire;

/// <summary>
/// What the Dekaf driver does against a Kafka 3.x broker (310-D decision 4), measured on <c>apache/kafka:3.9.2</c> with the Confluent driver as the seed. The packet expected Dekaf to need Kafka 4.0
/// and the driver to say so; measured, it does not: <c>DescribeTopicPartitions</c> arrived in Kafka 3.8, so on 3.9.2 a topic is described with its authorized operations (3576 for <c>admin</c>), and metadata,
/// list offsets and a scan all work (metadata 250 ms, a description 30 ms, a scan of one record and its end 460 ms). Dekaf's own documented floor is Kafka 4.0 and Data Studio tests it on 4.4 only; a broker
/// older than 3.8 has no <c>DescribeTopicPartitions</c>, which Dekaf raises as <c>BrokerVersionException</c> and the driver maps to one <c>Unsupported</c> value that says what the driver needs
/// (<c>DekafErrorMappingTests</c>; not measured on a 3.7 broker). This class pins what was measured, so the day Dekaf changes it the pin says so.
/// </summary>
[Collection(KafkaCollections.V39)]
public sealed class DekafKafka39LiveTests(Kafka39Fixture fixture)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task On_Kafka_3_9_the_driver_describes_topics_lists_offsets_and_scans_and_nothing_hangs()
    {
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, requestTimeout: TimeSpan.FromSeconds(10), driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("k39");
        await cluster.CreateTopicAsync(topic, 1);
        await cluster.ProduceAsync(topic, 0, [LiveRecords.At(0, "k", "v")]);

        WireResult<WireMetadata> metadata = await cluster.Wire.GetMetadataAsync(Token);
        metadata.Error.Should().BeNull();
        metadata.Value.Topics.Should().Contain(x => x.Name == topic);

        WireResult<IReadOnlyList<WireTopicDescription>> described = await cluster.Wire.DescribeTopicsAsync([new KafkaTopicName(topic)], Token);
        described.Error.Should().BeNull("DescribeTopicPartitions is in Kafka 3.8 and later");
        described.Value.Single().AuthorizedOperations.Should().Contain(["Read", "Describe"], "admin may read and describe it");

        WireResult<IReadOnlyList<WireOffset>> offsets = await cluster.Wire.ListOffsetsAsync([new WirePartition(topic, 0)], WireOffsetSpec.Latest, WireIsolation.ReadCommitted, Token);
        offsets.Error.Should().BeNull();
        offsets.Value.Single().Offset.Should().Be(1);

        using IWireScanReader reader = cluster.Wire.OpenReader(new WireReaderOptions(Guid.NewGuid(), WireIsolation.ReadCommitted, new KafkaScanLimits()));
        reader.Assign([new WirePartitionOffset(topic, 0, 0)]);
        List<WireReadOutcome> seen = [];
        DateTime until = DateTime.UtcNow.AddSeconds(30);

        while (DateTime.UtcNow < until && !seen.OfType<WireReadOutcome.PartitionEnd>().Any())
        {
            WireReadOutcome outcome = reader.Read(TimeSpan.FromMilliseconds(200));

            if (outcome is not WireReadOutcome.IdleOutcome)
            {
                seen.Add(outcome);
            }
        }

        seen.OfType<WireReadOutcome.Record>().Select(static x => x.Value.Offset).Should().Equal(0L);
        seen.OfType<WireReadOutcome.PartitionEnd>().Should().ContainSingle().Which.Offset.Should().Be(1);
    }
}
