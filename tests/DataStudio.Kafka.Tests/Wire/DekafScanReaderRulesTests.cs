using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;

using DataStudio.Kafka.Tests.Scanning;
using DataStudio.Kafka.Tests.Support;

using Microsoft.Extensions.Logging.Abstractions;

using DekafTimestampType = Dekaf.Consumer.TimestampType;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// The rules of the Dekaf scan reader that do not need a broker (SPIKE-310 decisions 4 to 7, 9 and 10): who a failure is about (W1), what a pause holds and a resume gives back, when a
/// partition end may be passed on (W2) and what a <c>LogAppendTime</c> record's timestamp is reported as (B1). The live suites prove the same on Kafka 4.4.
/// </summary>
public class DekafScanReaderRulesTests
{
    private static WireReadOutcome.Record Record(string topic, int partition, long offset) =>
        new(new WireRecord(topic, partition, offset, null, [1], [], 1000, WireTimestampType.CreateTime, null));

    private static long OffsetOf(WireReadOutcome? outcome) => ((WireReadOutcome.Record) outcome!).Value.Offset;

    // ---- W1: the partition a failure is about is in its message only

    [Theory]
    [InlineData("No committed offset for orders-3 and auto.offset.reset is 'none'", "orders", 3)]
    [InlineData("Fetch failed for orders-0: TopicAuthorizationFailed", "orders", 0)]
    [InlineData("Fetch failed for spk.ro-0: TopicAuthorizationFailed", "spk.ro", 0)]
    [InlineData("No committed offset for a-1-12 and auto.offset.reset is 'none'", "a-1", 12)]
    [InlineData("Fetch position 10 is out of range for orders-3 and auto.offset.reset is 'none'", "orders", 3)] // Dekaf 1.32.0's message for a position the broker no longer has
    public void A_failure_names_the_assigned_partition_it_is_about(string message, string topic, int partition)
    {
        WirePartition[] assigned = [new("orders", 3), new("orders", 0), new("spk.ro", 0), new("a-1", 12), new("a", 1), new("b", 12)];

        DekafPartitionNames.Find(message, assigned).Should().Be(new WirePartition(topic, partition));
    }

    [Fact]
    public void The_longest_topic_that_matches_at_a_token_boundary_wins()
    {
        // "a-1-0" is partition 0 of topic "a-1", and also text a topic "a" with partition "1-0" would never be: the longer assigned name is the one named.
        DekafPartitionNames.Find("Fetch failed for a-1-0: x", [new WirePartition("a-1", 0), new WirePartition("a", 1)]).Should().Be(new WirePartition("a-1", 0));
    }

    [Theory]
    [InlineData("No committed offset for orders-31 and auto.offset.reset is 'none'")]
    [InlineData("No committed offset for myorders-3 and auto.offset.reset is 'none'")]
    [InlineData("something unrelated")]
    [InlineData("")]
    [InlineData(null)]
    public void A_message_that_names_no_assigned_partition_names_none(string? message)
    {
        // Partition 31 is not partition 3, and a topic whose name only ends in an assigned one is not that topic.
        DekafPartitionNames.Find(message, [new WirePartition("orders", 3), new WirePartition("orders", 0)]).Should().BeNull();
    }

    [Fact]
    public void The_same_partition_listed_twice_is_one_answer()
    {
        DekafPartitionNames.Find("Fetch failed for t-1-1: x", [new WirePartition("t-1", 1), new WirePartition("t-1", 1)]).Should().Be(new WirePartition("t-1", 1));
    }

    // ---- Q7 rule 3: what a pause holds

    [Fact]
    public void A_pause_pulls_the_partitions_copied_outcomes_out_of_the_queue_in_order_and_a_resume_gives_them_back_first()
    {
        DekafOutcomeQueue queue = new();
        WirePartition p0 = new("t", 0);
        WirePartition p1 = new("t", 1);
        queue.Admit(p0, Record("t", 0, 0));
        queue.Admit(p1, Record("t", 1, 0));
        queue.Admit(p0, Record("t", 0, 1));

        queue.Pause(p0).Should().BeTrue();
        queue.Pause(p0).Should().BeFalse("a second pause changes nothing");

        queue.Count.Should().Be(1);
        queue.HeldCount.Should().Be(2);
        OffsetOf(queue.Next()).Should().Be(0);
        queue.Next().Should().BeNull();

        // A record Dekaf still delivers for the paused partition goes to the hold, after the ones already held.
        queue.Admit(p0, Record("t", 0, 2));
        queue.Strays.Should().Be(1);
        queue.Admit(p1, Record("t", 1, 1));

        queue.Resume(p0).Should().BeTrue();

        // The hold is at the front, in order, before the newer record of the other partition.
        List<(int Partition, long Offset)> order = [];

        while (queue.Next() is WireReadOutcome.Record record)
        {
            order.Add((record.Value.Partition, record.Value.Offset));
        }

        order.Should().Equal([(0, 0L), (0, 1L), (0, 2L), (1, 1L)]);
    }

    [Fact]
    public void A_paused_partitions_end_is_held_with_its_records()
    {
        DekafOutcomeQueue queue = new();
        WirePartition p0 = new("t", 0);
        queue.Pause(p0);

        queue.Admit(p0, new WireReadOutcome.PartitionEnd(p0, 5));

        queue.Count.Should().Be(0);
        queue.Resume(p0);
        queue.Next().Should().Be(new WireReadOutcome.PartitionEnd(p0, 5));
    }

    [Fact]
    public void A_purge_forgets_what_was_queued_and_held_for_one_partition_only()
    {
        DekafOutcomeQueue queue = new();
        WirePartition p0 = new("t", 0);
        WirePartition p1 = new("t", 1);
        queue.Admit(p0, Record("t", 0, 7));
        queue.Admit(p1, Record("t", 1, 3));
        queue.Pause(p1);
        queue.Admit(p1, Record("t", 1, 4));

        queue.Purge(p0);
        queue.Purge(p1);

        queue.Count.Should().Be(0);
        queue.HeldCount.Should().Be(0);
        queue.Resume(p1).Should().BeTrue();
        queue.Next().Should().BeNull();
    }

    [Fact]
    public void An_outcome_that_is_about_no_partition_is_never_pulled_out_by_a_pause()
    {
        DekafOutcomeQueue.PartitionOf(WireReadOutcome.Idle).Should().BeNull();
        DekafOutcomeQueue.PartitionOf(new WireReadOutcome.Failure(new WireError.Failed("x", false), null)).Should().BeNull();
        DekafOutcomeQueue.PartitionOf(Record("t", 2, 0)).Should().Be(new WirePartition("t", 2));
    }

    // ---- W2: a partition end is held until the partition is read up to it

    [Fact]
    public void An_end_that_arrives_ahead_of_the_records_is_held_until_the_position_catches_up()
    {
        DekafEndHolds holds = new();
        WirePartition p1 = new("t", 1);
        Dictionary<WirePartition, long> position = new() { [p1] = 1008 };

        // The measured case: EOF at 5000 after only 1008 records were delivered.
        holds.Hold(p1, 5000);

        holds.Released(x => position[x]).Should().BeEmpty();
        holds.Count.Should().Be(1);

        position[p1] = 4999;
        holds.Released(x => position[x]).Should().BeEmpty("one short of the end is still short of it");

        position[p1] = 5000;
        holds.Released(x => position[x]).Should().ContainSingle().Which.Should().Be(new WireReadOutcome.PartitionEnd(p1, 5000));
        holds.Count.Should().Be(0);
        holds.Released(x => position[x]).Should().BeEmpty("an end is passed on once");
    }

    [Fact]
    public void An_end_beyond_the_last_record_is_released_by_a_position_that_counts_the_control_records_too()
    {
        DekafEndHolds holds = new();
        WirePartition partition = new("t", 0);

        // 20 records and 4 control markers: the end is at 24 and the last record is 19.
        holds.Hold(partition, 24);

        holds.Released(_ => 20).Should().BeEmpty();
        holds.Released(_ => 24).Should().ContainSingle();
    }

    [Fact]
    public void A_forgotten_or_cleared_end_is_never_released_and_a_later_end_replaces_an_earlier_one()
    {
        DekafEndHolds holds = new();
        WirePartition p0 = new("t", 0);
        WirePartition p1 = new("t", 1);

        holds.Hold(p0, 10);
        holds.Hold(p1, 10);
        holds.Forget(p0);

        holds.Released(_ => 100).Should().ContainSingle().Which.Partition.Should().Be(p1);

        holds.Hold(p0, 10);
        holds.Hold(p0, 50);
        holds.Released(_ => 20).Should().BeEmpty();
        holds.Clear();
        holds.Released(_ => 100).Should().BeEmpty();
    }

    // ---- B1: a LogAppendTime record has the broker's timestamp (Dekaf 1.30.0, thomhurst/Dekaf#4220)

    [Theory]
    [InlineData(DekafTimestampType.CreateTime, 1000L, "CreateTime", 1000L)]
    [InlineData(DekafTimestampType.LogAppendTime, 1000L, "LogAppendTime", 1000L)]
    [InlineData(DekafTimestampType.NotAvailable, -1L, "NotAvailable", -1L)]
    public void A_timestamp_is_reported_with_the_kind_Dekaf_gives_it_and_a_record_with_none_has_none(DekafTimestampType type, long milliseconds, string expectedType, long expectedMilliseconds)
    {
        // Dekaf 1.25 to 1.29 returned the producer's CreateTime under the broker's label (thomhurst/Dekaf#4209), which the driver reported as no timestamp; 1.30.0 (#4220) reads the batch's maximum
        // timestamp, the broker's, so the record is reported as it is and the engine judges it against the window.
        (WireTimestampType reported, long ms) = DekafScanReader.Timestamp(type, milliseconds);

        reported.Should().Be(Enum.Parse<WireTimestampType>(expectedType));
        ms.Should().Be(expectedMilliseconds);
    }

    // ---- W1: a failure with no partition ends the scan truthfully

    [Fact]
    public void An_offset_out_of_range_that_names_no_assigned_partition_is_a_fatal_failure_and_never_a_silent_stall()
    {
        WirePartition[] assigned = [new("orders", 0)];

        WireReadOutcome.Failure failure = DekafScanReader.Classify(
            new global::Dekaf.Errors.KafkaException(global::Dekaf.Protocol.ErrorCode.OffsetOutOfRange, "No committed offset for ghost-9 and auto.offset.reset is 'none'"), assigned);

        failure.Partition.Should().BeNull();
        failure.Error.Should().Be(new WireError.Failed("OffsetOutOfRange", IsFatal: true));
    }

    [Fact]
    public void A_topic_the_principal_may_not_read_that_names_no_assigned_partition_is_a_fatal_failure_too()
    {
        WireReadOutcome.Failure failure = DekafScanReader.Classify(
            new global::Dekaf.Errors.AuthorizationException(global::Dekaf.Protocol.ErrorCode.TopicAuthorizationFailed, "Fetch failed for somewhere: TopicAuthorizationFailed"), [new WirePartition("orders", 0)]);

        failure.Partition.Should().BeNull();
        failure.Error.Should().BeOfType<WireError.Failed>().Which.IsFatal.Should().BeTrue();
    }

    [Fact]
    public void A_failure_that_names_an_assigned_partition_keeps_it_and_is_the_engines_to_act_on()
    {
        WireReadOutcome.Failure failure = DekafScanReader.Classify(
            new global::Dekaf.Errors.KafkaException(global::Dekaf.Protocol.ErrorCode.OffsetOutOfRange, "No committed offset for orders-3 and auto.offset.reset is 'none'"), [new WirePartition("orders", 3)]);

        failure.Partition.Should().Be(new WirePartition("orders", 3));
        failure.Error.Should().BeOfType<WireError.OffsetOutOfRange>();
    }

    [Fact]
    public void A_batch_over_the_decompression_bound_is_a_failure_of_the_partition_it_is_in_and_is_not_fatal()
    {
        // The partition comes from the exception's own SkipOffset, so it is named even when the message names none of the assigned partitions, and the other partition is not touched.
        WireReadOutcome.Failure failure = DekafScanReader.Classify(DekafBuilt.BatchTooLarge("orders", 3, 100, 164), [new WirePartition("orders", 0), new WirePartition("orders", 3)]);

        failure.Partition.Should().Be(new WirePartition("orders", 3));
        failure.Error.Should().Be(new WireError.Failed("BatchTooLarge", IsFatal: false, PartitionAbandoned: true));
    }

    [Fact]
    public async Task A_partition_less_failure_of_the_reader_ends_the_scan_with_the_failed_stop_reason()
    {
        ScanEngineTests.ScriptedScan scan = await ScanEngineTests.ScriptedScan.StartAsync();
        await using ScanEngineTests.ScriptedScan guard = scan;

        scan.Reader.Enqueue(DekafScanReader.Classify(
            new global::Dekaf.Errors.KafkaException(global::Dekaf.Protocol.ErrorCode.OffsetOutOfRange, "No committed offset for ghost-9 and auto.offset.reset is 'none'"), [new WirePartition("orders", 0)]));

        KafkaScanResult result = await scan.Handle.Result.Bounded();

        result.StopReason.Should().Be(KafkaScanStopReason.Failed, "the engine ends the scan with the failure it knows, and says so, instead of reading on past what it cannot place");
    }

    // ---- W1: a rebuild that fails leaves the reader dead

    [Fact]
    public void A_rebuild_that_fails_leaves_the_reader_dead_so_the_next_read_tries_again_and_never_reads_a_disposed_consumer()
    {
        DekafConsumerSettings settings = DekafClientSettings.Consumer(
            new KafkaClusterRegistry(Registered()).Get("c"), new WireReaderOptions(Guid.NewGuid(), WireIsolation.ReadCommitted, new KafkaScanLimits()), TimeSpan.FromSeconds(5));
        int builds = 0;

        using DekafScanReader reader = new(
            settings,
            "c",
            new DekafClientLoggers(new KafkaEngineLoggers(NullLoggerFactory.Instance)),
            () => ++builds == 1 ? settings.CreateBuilder(NullLoggerFactory.Instance).Build() : throw new InvalidOperationException("no consumer"));

        reader.Failed(new global::Dekaf.Errors.KafkaException(global::Dekaf.Protocol.ErrorCode.UnknownServerError, "dead"));
        reader.IsDead.Should().BeTrue();

        WireReadOutcome first = reader.Read(TimeSpan.FromMilliseconds(10));

        first.Should().BeOfType<WireReadOutcome.Failure>("the rebuild failed and the failure is reported");
        reader.IsDead.Should().BeTrue("a reader is alive again only when its new consumer exists");
        reader.Rebuilds.Should().Be(0);
        builds.Should().Be(2);

        reader.Read(TimeSpan.FromMilliseconds(10)).Should().BeOfType<WireReadOutcome.Failure>();
        builds.Should().Be(3, "the next read builds again, as it must, and does not touch the consumer that was disposed");
    }

    private static KafkaEngineOptions Registered()
    {
        KafkaEngineOptions options = new();
        options.UseDekaf();
        options.AddCluster("c", new KafkaConnection { BootstrapServers = "127.0.0.1:1" });
        return options;
    }
}
