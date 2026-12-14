using Confluent.Kafka;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;
using DataStudio.Kafka.Tests.Support;

using Dekaf.Compression;
using Dekaf.Compression.Zstd;

using Microsoft.Extensions.Logging.Abstractions;

using DekafCompressionType = Dekaf.Protocol.Records.CompressionType;

namespace DataStudio.Kafka.Integration.Tests.Wire;

/// <summary>
/// The Dekaf scan reader on a real broker, Kafka 4.4 only (310-D decisions 7 and 8; SPIKE-310 W1, W2 and B1): a deleted offset kills Dekaf's consumer and the reader rebuilds it at its own
/// tracked offsets, a partition end follows every record of its partition for a slow consumer, a reposition delivers nothing from before the new offset, and a <c>LogAppendTime</c> record has the broker's timestamp (Dekaf 1.30.0). The wire
/// contract on the same driver is <c>WireContractLiveTestsDekaf4</c>.
/// </summary>
[Collection(KafkaCollections.V4)]
public sealed class DekafScanReaderLiveTests(Kafka4Fixture fixture)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DekafScanReader Open(LiveContractCluster cluster, KafkaScanLimits? limits = null) =>
        (DekafScanReader) cluster.Wire.OpenReader(new WireReaderOptions(Guid.NewGuid(), WireIsolation.ReadCommitted, limits ?? new KafkaScanLimits()));

    /// <summary>Reads until the condition holds or the deadline passes; every outcome is kept. Waiting on a condition, never a delay.</summary>
    private static List<WireReadOutcome> ReadUntil(DekafScanReader reader, Func<List<WireReadOutcome>, bool> done, TimeSpan? within = null)
    {
        List<WireReadOutcome> outcomes = [];
        DateTime end = DateTime.UtcNow + (within ?? TimeSpan.FromSeconds(60));

        while (!done(outcomes) && DateTime.UtcNow < end)
        {
            WireReadOutcome outcome = reader.Read(TimeSpan.FromMilliseconds(200));

            if (outcome is not WireReadOutcome.IdleOutcome)
            {
                outcomes.Add(outcome);
            }
        }

        return outcomes;
    }

    private static IEnumerable<WireRecord> Records(IEnumerable<WireReadOutcome> outcomes) => outcomes.OfType<WireReadOutcome.Record>().Select(static x => x.Value);

    [Fact]
    public async Task A_codec_the_host_registered_first_is_the_one_that_decompresses_the_scan()
    {
        // The registry is Dekaf's, process-wide and the host's too: registering the studio's codecs replaced a codec of the host's before. The host's codec here wraps the real Zstd one and
        // counts; the driver is started after it was registered, and a scan of a Zstd topic must decompress through it.
        CompressionCodecRegistry registry = CompressionCodecRegistry.Default;
        registry.AddZstd();
        ICompressionCodec real = registry.GetCodec(DekafCompressionType.Zstd);
        CountingCodec host = new(real);
        registry.Register(host);

        try
        {
            await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
            string topic = cluster.NewTopic("codec");
            await cluster.CreateTopicAsync(topic, 1);

            using (IProducer<byte[], byte[]> producer = new ProducerBuilder<byte[], byte[]>(new ProducerConfig(fixture.Client("admin")) { CompressionType = global::Confluent.Kafka.CompressionType.Zstd, LingerMs = 5 }).Build())
            {
                for (int i = 0; i < 50; i++)
                {
                    producer.Produce(new TopicPartition(topic, 0), new Message<byte[], byte[]> { Key = [1], Value = new byte[512], Timestamp = new Timestamp(LiveScanEngine.T0.ToUnixTimeMilliseconds(), TimestampType.CreateTime) });
                }

                producer.Flush(TimeSpan.FromSeconds(30));
            }

            using DekafScanReader reader = Open(cluster);
            reader.Assign([new WirePartitionOffset(topic, 0, 0)]);

            List<WireReadOutcome> outcomes = ReadUntil(reader, static x => x.OfType<WireReadOutcome.PartitionEnd>().Any());

            Records(outcomes).Should().HaveCount(50);
            host.Decompressions.Should().BeGreaterThan(0, "the scan decompressed through the host's codec");
            registry.GetCodec(DekafCompressionType.Zstd).Should().BeSameAs(host);
        }
        finally
        {
            registry.Register(real);
        }
    }

    [Fact]
    public async Task A_record_of_a_LogAppendTime_topic_has_the_brokers_timestamp_and_one_of_a_CreateTime_topic_keeps_its_own()
    {
        // B1 (D38): since Dekaf 1.30.0 (thomhurst/Dekaf#4220) a LogAppendTime record carries the broker's time. Produced with CreateTime 1000 ms on a LogAppendTime topic, the broker stamps its own
        // clock on the batch (about now) and the driver reports exactly that, as LogAppendTime; under Dekaf 1.25 to 1.29 it read 1000, the producer's, under the broker's label. The window allows the
        // container's clock to differ from this machine's by half a minute.
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string append = cluster.NewTopic("b1-append");
        string create = cluster.NewTopic("b1-create");
        await cluster.CreateTopicAsync(append, 1, new Dictionary<string, string> { ["message.timestamp.type"] = "LogAppendTime" });
        await cluster.CreateTopicAsync(create, 1);
        long before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await cluster.ProduceAsync(append, 0, [new ContractRecord("k", "v", 1000), new ContractRecord("k2", "v2", 2000)]);
        long after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await cluster.ProduceAsync(create, 0, [new ContractRecord("k", "v", LiveScanEngine.T0.ToUnixTimeMilliseconds())]);

        using DekafScanReader reader = Open(cluster);
        reader.Assign([new WirePartitionOffset(append, 0, 0), new WirePartitionOffset(create, 0, 0)]);

        List<WireReadOutcome> outcomes = ReadUntil(reader, static x => x.OfType<WireReadOutcome.PartitionEnd>().Count() == 2);

        WireRecord[] appended = [.. Records(outcomes).Where(x => x.Topic == append)];
        appended.Should().HaveCount(2);
        appended.Should().OnlyContain(x => x.TimestampType == WireTimestampType.LogAppendTime && x.TimestampMs >= before - 30_000 && x.TimestampMs <= after + 30_000,
            "a LogAppendTime record carries the broker's time, inside the window the produce happened in, and not the producer's 1000 or 2000 ms (Dekaf 1.30.0, thomhurst/Dekaf#4220)");
        Records(outcomes).Single(x => x.Topic == create).Should().Match<WireRecord>(static x => x.TimestampType == WireTimestampType.CreateTime && x.TimestampMs == LiveScanEngine.T0.ToUnixTimeMilliseconds());
    }

    private DekafConsumerSettings ConsumerSettings()
    {
        KafkaEngineOptions options = new();
        options.UseDekaf();
        options.AddCluster("live", fixture.Connection("admin"));
        KafkaClusterDefinition definition = new KafkaClusterRegistry(options).Get("live");

        return DekafClientSettings.Consumer(definition, new WireReaderOptions(Guid.NewGuid(), WireIsolation.ReadCommitted, new KafkaScanLimits()), TimeSpan.FromSeconds(10));
    }

    /// <summary>Reads for a bounded window and says whether any read reported a failure; the window is the time the consumer needs to ask about a topic that is gone, which no condition marks.</summary>
    private static bool ReadFor(DekafScanReader reader, TimeSpan window)
    {
        bool failed = false;
        DateTime end = DateTime.UtcNow + window;

        while (DateTime.UtcNow < end)
        {
            failed |= reader.Read(TimeSpan.FromMilliseconds(200)) is WireReadOutcome.Failure;
        }

        return failed;
    }

    [Fact]
    public async Task A_scan_assigned_to_a_topic_that_is_not_there_or_is_deleted_while_it_reads_creates_nothing_on_a_broker_that_auto_creates_topics()
    {
        // D37 on Dekaf 1.32.0 (thomhurst/Dekaf#4309): a consumer names its topics in its metadata requests, and by default asks the broker to create a missing one; Wolverine's own consumer created a topic that way.
        // The scan reader's consumer is built with WithAllowAutoCreateTopics(false), set last. This broker auto-creates topics (KAFKA_AUTO_CREATE_TOPICS_ENABLE), and the control is the same consumer built with it on.
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string missing = cluster.NewTopic("dekaf-gone-never");
        string deleted = cluster.NewTopic("dekaf-gone-mid-scan");
        string control = cluster.NewTopic("dekaf-gone-control");
        await cluster.CreateTopicAsync(deleted, 1);
        await cluster.ProduceAsync(deleted, 0, [.. Enumerable.Range(0, 50).Select(static i => LiveRecords.At(i, "k" + i, "v" + i))]);

        using (DekafScanReader reader = Open(cluster))
        {
            reader.Assign([new WirePartitionOffset(deleted, 0, 0), new WirePartitionOffset(missing, 0, 0)]);

            ReadUntil(reader, static x => Records(x).Count() >= 50).Where(static x => x is WireReadOutcome.Record).Should().HaveCount(50, "the topic that exists was read before it was deleted");

            using (IAdminClient admin = new AdminClientBuilder(fixture.Client("admin")).Build())
            {
                await admin.DeleteTopicsAsync([deleted]);
            }

            reader.Assign([new WirePartitionOffset(deleted, 0, 50)]);
            ReadFor(reader, TimeSpan.FromSeconds(20));
        }

        LiveContractCluster.TopicExists(fixture, missing).Should().BeFalse("a consumer assigned to a topic that never existed creates nothing");
        LiveContractCluster.TopicExists(fixture, deleted).Should().BeFalse("a consumer that was reading a topic when it was deleted does not bring it back");

        // The control: the same consumer, built the way Dekaf builds one by default. Dekaf scoped a consumer's metadata to its topics in 1.32.0, which is when it first asks for one by name, so the control is asked only there.
        if (LoadedDekaf.IsAtLeast(1, 32, 0))
        {
            DekafConsumerSettings settings = ConsumerSettings();
            DekafClientLoggers loggers = new(new KafkaEngineLoggers(NullLoggerFactory.Instance));

            using DekafScanReader plain = new(settings, "live", loggers, () =>
            {
                global::Dekaf.Consumer.IKafkaConsumer<string, byte[]> consumer = settings.CreateBuilder(NullLoggerFactory.Instance).WithAllowAutoCreateTopics(true).Build();
                consumer.InitializeAsync().AsTask().GetAwaiter().GetResult();
                return consumer;
            });

            plain.Assign([new WirePartitionOffset(control, 0, 0)]);
            ReadFor(plain, TimeSpan.FromSeconds(20));

            LiveContractCluster.TopicExists(fixture, control).Should().BeTrue("with auto-creation on, Dekaf 1.32.0's consumer creates the topic it names: the assertions above mean something");

            using IAdminClient cleanup = new AdminClientBuilder(fixture.Client("admin")).Build();
            await cleanup.DeleteTopicsAsync([control]);
        }
    }

    [Fact]
    public async Task A_deleted_offset_kills_the_consumer_and_the_reader_rebuilds_it_at_its_own_offsets_with_no_gap_and_no_duplicate()
    {
        // W1: assigned below the log start, Dekaf's enumerator throws OffsetOutOfRange naming the partition only in its message, and nothing recovers that consumer. The reader reports the
        // failure with the partition it parsed, Reposition builds a new consumer, and the healthy partition of the same scan goes on from where the reader had read it.
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("w1");
        await cluster.CreateTopicAsync(topic, 2);
        await cluster.ProduceAsync(topic, 0, [.. Enumerable.Range(0, 100).Select(static i => LiveRecords.At(i, "k" + i, "v" + i))]);
        await cluster.ProduceAsync(topic, 1, [.. Enumerable.Range(0, 100).Select(static i => LiveRecords.At(i, "k" + i, "v" + i))]);
        await cluster.DeleteRecordsAsync(topic, 0, 40);

        WirePartition gone = new(topic, 0);

        using DekafScanReader reader = Open(cluster);
        reader.Assign([new WirePartitionOffset(topic, 0, 10), new WirePartitionOffset(topic, 1, 0)]);

        List<WireReadOutcome> before = ReadUntil(reader, static x => x.OfType<WireReadOutcome.Failure>().Any());

        WireReadOutcome.Failure failure = before.OfType<WireReadOutcome.Failure>().Should().ContainSingle().Subject;
        failure.Error.Should().BeOfType<WireError.OffsetOutOfRange>().Which.Partition.Should().Be(gone);
        failure.Partition.Should().Be(gone, "the partition is parsed from the exception's message against the assigned set");

        reader.Reposition(new WirePartitionOffset(topic, 0, 40));
        reader.Rebuilds.Should().Be(1);

        List<WireReadOutcome> after = ReadUntil(reader, static x => x.OfType<WireReadOutcome.PartitionEnd>().Count() == 2);

        WireReadOutcome[] all = [.. before, .. after];
        all.OfType<WireReadOutcome.Failure>().Should().ContainSingle("no second failure after the rebuild");
        Records(all).Where(x => x.Partition == 0).Select(static x => x.Offset).Should().Equal(Enumerable.Range(40, 60).Select(static x => (long) x), "partition 0 continues at the position the engine gave it");
        Records(all).Where(x => x.Partition == 1).Select(static x => x.Offset).Should().Equal(Enumerable.Range(0, 100).Select(static x => (long) x), "the healthy partition lost nothing and read nothing twice across the rebuild");
        after.OfType<WireReadOutcome.PartitionEnd>().Select(static x => (x.Partition.Partition, x.Offset)).Should().BeEquivalentTo([(0, 100L), (1, 100L)]);
    }

    [Fact]
    public async Task An_offset_above_the_end_of_the_log_is_reported_the_same_way()
    {
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("w1-above");
        await cluster.CreateTopicAsync(topic, 1);
        await cluster.ProduceAsync(topic, 0, [.. Enumerable.Range(0, 10).Select(static i => LiveRecords.At(i, "k", "v"))]);

        using DekafScanReader reader = Open(cluster);
        reader.Assign([new WirePartitionOffset(topic, 0, 100_000)]);

        List<WireReadOutcome> outcomes = ReadUntil(reader, static x => x.OfType<WireReadOutcome.Failure>().Any());

        outcomes.OfType<WireReadOutcome.Failure>().Should().ContainSingle().Which.Error.Should().BeOfType<WireError.OffsetOutOfRange>();
    }

    [Fact]
    public async Task A_partition_end_comes_after_every_record_of_that_partition_for_a_slow_consumer()
    {
        // W2: with a queue that can hold a partition's tail and a consumer slower than the fetch, the end is raised while records of the partition are still prefetched; Dekaf delivers it only after the
        // consumer reached it (thomhurst/Dekaf#4279, from 1.32.0), and the reader passes it on as it comes. The pacing is the subject of this test, so it sleeps between small reads; the assertion
        // is a condition: at the end of each partition, every record of it was returned.
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("w2");
        await cluster.CreateTopicAsync(topic, 2);
        const int Count = 3000;
        string value = new('x', 512);

        for (int partition = 0; partition < 2; partition++)
        {
            for (int block = 0; block < Count; block += 500)
            {
                await cluster.ProduceAsync(topic, partition, [.. Enumerable.Range(block, 500).Select(i => LiveRecords.At(i % 1000, "k", value))]);
            }
        }

        using DekafScanReader reader = Open(cluster);
        reader.Assign([new WirePartitionOffset(topic, 0, 0), new WirePartitionOffset(topic, 1, 0)]);

        Dictionary<int, int> delivered = new() { [0] = 0, [1] = 0 };
        Dictionary<int, int> deliveredAtEnd = [];
        int reads = 0;
        DateTime end = DateTime.UtcNow.AddSeconds(90);

        while (deliveredAtEnd.Count < 2 && DateTime.UtcNow < end)
        {
            switch (reader.Read(TimeSpan.FromMilliseconds(200)))
            {
                case WireReadOutcome.Record record:
                    delivered[record.Value.Partition]++;

                    // A consumer that is slower than the fetch: a pause every few records. 16 ms, not 1: Windows rounds a 1 ms sleep up to its timer tick (about
                    // 15.6 ms) and Linux does not, and on Linux a consumer that pauses 1 ms keeps up with the fetch.
                    if (++reads % 25 == 0)
                    {
                        Thread.Sleep(16);
                    }

                    break;
                case WireReadOutcome.PartitionEnd partitionEnd:
                    deliveredAtEnd[partitionEnd.Partition.Partition] = delivered[partitionEnd.Partition.Partition];
                    break;
            }
        }

        deliveredAtEnd.Should().HaveCount(2, "both partitions ended");
        deliveredAtEnd[0].Should().Be(Count, "the end of partition 0 came after all its records");
        deliveredAtEnd[1].Should().Be(Count, "the end of partition 1 came after all its records");
    }

    [Fact]
    public async Task A_reposition_delivers_nothing_from_before_the_new_offset_and_everything_from_it_once_in_order()
    {
        // After a reposition, backwards or forwards, nothing below the new offset reaches the scan, everything from it does once and in order, and the end is the new range's own, when the old range was already
        // delivered. It cannot catch a prefetch that starts while Dekaf moves the partition: that window is closed by the unassign before the assign, and no test here can aim at it.
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("reposition");
        await cluster.CreateTopicAsync(topic, 1);
        const int Count = 3000;
        string value = new('x', 512);

        for (int block = 0; block < Count; block += 500)
        {
            await cluster.ProduceAsync(topic, 0, [.. Enumerable.Range(block, 500).Select(i => LiveRecords.At(i % 1000, "k", value))]);
        }

        using DekafScanReader reader = Open(cluster);
        reader.Assign([new WirePartitionOffset(topic, 0, 0)]);

        // Far enough that the prefetch holds more of the partition behind the consumer.
        List<WireReadOutcome> first = ReadUntil(reader, static x => Records(x).Any(static r => r.Offset >= 2000));
        Records(first).Should().Contain(static x => x.Offset >= 2000, "the partition was read well into its log before the first reposition");

        reader.Reposition(new WirePartitionOffset(topic, 0, 1000));
        List<WireReadOutcome> backwards = ReadUntil(reader, static x => Records(x).Any(static r => r.Offset >= 1100));

        Records(backwards).First().Offset.Should().Be(1000, "the first record after a reposition is the one it names, never one fetched for the old position");
        Records(backwards).Select(static x => x.Offset).Should().Equal(Enumerable.Range(1000, Records(backwards).Count()).Select(static x => (long) x), "no record from before the new offset, none skipped and none twice");
        backwards.OfType<WireReadOutcome.PartitionEnd>().Should().BeEmpty("the end of the old range was not carried over");

        reader.Reposition(new WirePartitionOffset(topic, 0, 2900));
        List<WireReadOutcome> forwards = ReadUntil(reader, static x => x.OfType<WireReadOutcome.PartitionEnd>().Any());

        Records(forwards).Select(static x => x.Offset).Should().Equal(Enumerable.Range(2900, 100).Select(static x => (long) x), "the records from the new offset to the end, once, in order");
        forwards.OfType<WireReadOutcome.PartitionEnd>().Should().ContainSingle().Which.Offset.Should().Be(Count);
    }

    [Fact]
    public async Task A_paused_partition_delivers_nothing_until_it_is_resumed_and_then_everything_once_in_order()
    {
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("pause");
        await cluster.CreateTopicAsync(topic, 2);
        await cluster.ProduceAsync(topic, 0, [.. Enumerable.Range(0, 200).Select(static i => LiveRecords.At(i, "k", "v"))]);
        await cluster.ProduceAsync(topic, 1, [.. Enumerable.Range(0, 200).Select(static i => LiveRecords.At(i, "k", "v"))]);

        using DekafScanReader reader = Open(cluster);
        reader.Assign([new WirePartitionOffset(topic, 0, 0), new WirePartitionOffset(topic, 1, 0)]);

        List<WireReadOutcome> first = ReadUntil(reader, static x => Records(x).Count(static r => r.Partition == 0) >= 5);
        reader.Pause([new WirePartition(topic, 0)]);
        int seenWhenPaused = Records(first).Count(static x => x.Partition == 0);

        // Everything of partition 1 arrives; nothing of partition 0 does while it is paused.
        List<WireReadOutcome> during = ReadUntil(reader, x => Records(x).Count(static r => r.Partition == 1) + Records(first).Count(static r => r.Partition == 1) >= 200, TimeSpan.FromSeconds(60));
        Records(during).Should().NotContain(static x => x.Partition == 0, "a paused partition delivers nothing");

        reader.Resume([new WirePartition(topic, 0)]);
        List<WireReadOutcome> rest = ReadUntil(reader, x => Records(x).Count(static r => r.Partition == 0) + seenWhenPaused >= 200);

        long[] offsets = [.. Records(first).Where(static x => x.Partition == 0).Concat(Records(rest).Where(static x => x.Partition == 0)).Select(static x => x.Offset)];
        offsets.Should().Equal(Enumerable.Range(0, 200).Select(static x => (long) x), "no record lost and none twice across the pause");
    }

    [Fact]
    public async Task A_partition_paused_before_anything_was_fetched_delivers_nothing_and_holds_no_stray()
    {
        // A pause that does not race a delivery is exact: no record of the partition reaches the reader while it is paused, so the hold of strays stays at zero, and the resume gives it all.
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("pause-first");
        await cluster.CreateTopicAsync(topic, 2);
        await cluster.ProduceAsync(topic, 0, [.. Enumerable.Range(0, 100).Select(static i => LiveRecords.At(i, "k", "v"))]);
        await cluster.ProduceAsync(topic, 1, [.. Enumerable.Range(0, 100).Select(static i => LiveRecords.At(i, "k", "v"))]);

        using DekafScanReader reader = Open(cluster);
        reader.Assign([new WirePartitionOffset(topic, 0, 0), new WirePartitionOffset(topic, 1, 0)]);
        reader.Pause([new WirePartition(topic, 0)]);

        List<WireReadOutcome> during = ReadUntil(reader, static x => Records(x).Count(static r => r.Partition == 1) >= 100, TimeSpan.FromSeconds(60));
        Records(during).Should().OnlyContain(static x => x.Partition == 1);
        reader.HeldStrays.Should().Be(0);

        reader.Resume([new WirePartition(topic, 0)]);
        List<WireReadOutcome> rest = ReadUntil(reader, static x => Records(x).Count(static r => r.Partition == 0) >= 100);

        Records(rest).Where(static x => x.Partition == 0).Select(static x => x.Offset).Should().Equal(Enumerable.Range(0, 100).Select(static x => (long) x));
        reader.HeldStrays.Should().Be(0);
    }

    [Fact]
    public async Task An_unknown_topic_neither_delivers_nor_is_created()
    {
        // Dekaf's consumer with the default allow-auto-create creates a topic it is assigned (SPIKE-310 Q2); the reader turns it off, as admin, who could create it.
        await using LiveContractCluster cluster = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = cluster.NewTopic("ghost");

        using DekafScanReader reader = Open(cluster);
        reader.Assign([new WirePartitionOffset(topic, 0, 0)]);

        ReadUntil(reader, static x => x.Count > 0, TimeSpan.FromSeconds(5)).Should().BeEmpty("an unknown topic produces neither a record nor an error: the engine's stall guard ends it");
        (await cluster.TopicExistsAsync(topic)).Should().BeFalse();
    }
}
