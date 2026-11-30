using System.Text;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Decoding;
using DataStudio.Kafka.Core.Windows;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Contract;
using DataStudio.Kafka.Tests.Scanning;

namespace DataStudio.Kafka.Tests.Services;

/// <summary>The order of a time column: a record with no timestamp has no place in time, so it is last, whatever the epoch it would sort at.</summary>
public class KafkaMatchOrderTests
{
    [Fact]
    public async Task A_record_with_no_timestamp_sorts_after_every_record_that_has_one_then_by_partition_and_offset()
    {
        await using ScanFixture fixture = ScanFixture.Create();
        string topic = fixture.Topic("order");

        // Offsets 0, 2 and 4 have a time (the later one first), 1 and 3 have none.
        fixture.Cluster.Produce(topic, 0, Encoding.UTF8.GetBytes("k0"), Encoding.UTF8.GetBytes("v"), null, ScanFixture.T0.ToUnixTimeMilliseconds() + 50_000);
        fixture.Cluster.Produce(topic, 0, Encoding.UTF8.GetBytes("k1"), Encoding.UTF8.GetBytes("v"), null, -1);
        fixture.Cluster.Produce(topic, 0, Encoding.UTF8.GetBytes("k2"), Encoding.UTF8.GetBytes("v"), null, ScanFixture.T0.ToUnixTimeMilliseconds() + 10_000);
        fixture.Cluster.Produce(topic, 0, Encoding.UTF8.GetBytes("k3"), Encoding.UTF8.GetBytes("v"), null, -1);
        fixture.Cluster.Produce(topic, 0, Encoding.UTF8.GetBytes("k4"), Encoding.UTF8.GetBytes("v"), null, ScanFixture.T0.ToUnixTimeMilliseconds() + 30_000);

        KafkaRecordRead read = await fixture.Scanner.ReadRecordAsync(
            new KafkaRecordRequest(EngineHarness.ClusterKey, new KafkaTopicName(topic), 0, 2, 5, KafkaReadGrant.Envelope, KafkaIsolation.Committed),
            fixture.Owner,
            TestContext.Current.CancellationToken);

        KafkaMatch[] all = [.. read.Before, read.Record!, .. read.After];
        all.Where(static x => !x.HasTimestamp).Select(static x => x.Offset).Should().Equal([1L, 3L], "two of the five have no timestamp");

        KafkaMatchView.InTimeOrder(all.Reverse()).Select(static x => x.Offset).Should().Equal(
            [2L, 4L, 0L, 1L, 3L],
            "by time first (10 s, 30 s, 50 s), then the two with none by offset");
    }
}
