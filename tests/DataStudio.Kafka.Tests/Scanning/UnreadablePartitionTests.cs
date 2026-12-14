using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Tests.Contract;
using DataStudio.Kafka.Tests.Support;

using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Tests.Scanning;

/// <summary>
/// A partition the driver stopped reading for good (D38, 940-K): a non-fatal failure that names the partition and says it was abandoned ends that partition as <see cref="PartitionEndState.Unreadable" /> at once, so that a
/// scan does not report it as one that "made no progress" after the stall timeout, and logs event 9683 once. A non-fatal failure that does not say it, or names no partition, changes nothing.
/// </summary>
public class UnreadablePartitionTests
{
    private static WireReadOutcome.Failure Quiet() => new(new WireError.Failed("Local_Other", IsFatal: false), null);

    /// <summary>Lets the scan's thread take everything scripted before it: the last action runs inside the read that follows the earlier outcomes' accounting.</summary>
    private static void Settle(ScanEngineTests.ScriptedScan scan)
    {
        int passed = 0;
        scan.Reader.Enqueue(Quiet());
        scan.Reader.EnqueueAction(() => Volatile.Write(ref passed, 1));
        ScanFixture.Until(() => Volatile.Read(ref passed) == 1, "the scan took what was scripted");
    }

    [Fact]
    public async Task A_failure_that_says_the_partition_was_abandoned_ends_it_unreadable_at_once_and_not_after_the_stall_timeout()
    {
        ScanEngineTests.ScriptedScan scan = await ScanEngineTests.ScriptedScan.StartAsync();
        await using ScanEngineTests.ScriptedScan guard = scan;

        scan.Reader.Enqueue(ScanEngineTests.UnreadableFailure(scan.Topic, 0));
        KafkaScanResult result = await scan.Handle.Result.Bounded();

        scan.Fixture.Clock.GetUtcNow().Should().Be(new DateTimeOffset(2026, 11, 8, 18, 0, 0, TimeSpan.Zero), "no clock was advanced: the stall timeout (15 s) did not pass");
        result.Partitions.Single().State.Should().Be(PartitionEndState.Unreadable);
        result.StopReason.Should().Be(KafkaScanStopReason.Completed, "every partition has ended, and the partition's state says what was not read");
        scan.Reader.Paused.Should().Contain(new WirePartition(scan.Topic, 0));
    }

    [Fact]
    public async Task Two_failures_of_one_partition_log_event_9683_once_at_warning_with_the_partition_and_the_code()
    {
        ScanEngineTests.ScriptedScan scan = await ScanEngineTests.ScriptedScan.StartAsync();
        await using ScanEngineTests.ScriptedScan guard = scan;

        scan.Reader.Enqueue(ScanEngineTests.UnreadableFailure(scan.Topic, 0));
        scan.Reader.Enqueue(ScanEngineTests.UnreadableFailure(scan.Topic, 0));
        await scan.Handle.Result.Bounded();

        CapturedLogEntry line = scan.Fixture.Logs.Entries.Where(static x => x.EventId.Id == 9683).Should().ContainSingle().Subject;

        line.Level.Should().Be(LogLevel.Warning);
        line.Message.Should().Be($"Data Studio stopped reading {scan.Topic}[0] of Kafka cluster {EngineHarness.ClusterKey}: BatchTooLarge");
    }

    [Fact]
    public async Task The_line_is_throttled_by_cluster_topic_partition_and_code_for_ten_minutes()
    {
        ScanEngineTests.ScriptedScan first = await ScanEngineTests.ScriptedScan.StartAsync();
        await using ScanEngineTests.ScriptedScan guardOne = first;
        first.Reader.Enqueue(ScanEngineTests.UnreadableFailure(first.Topic, 0));
        await first.Handle.Result.Bounded();

        KafkaLogOnce once = first.Fixture.Provider.GetRequiredService<KafkaLogOnce>();

        once.ShouldLog($"unreadable|{EngineHarness.ClusterKey}|{first.Topic}|0|BatchTooLarge", KafkaLogKeyKind.Resource).Should().BeFalse("the key of the first scan's line is held for ten minutes, so the next scan's line is Debug");
        once.ShouldLog($"unreadable|{EngineHarness.ClusterKey}|{first.Topic}|1|BatchTooLarge", KafkaLogKeyKind.Resource).Should().BeTrue("another partition has its own key");
        first.Fixture.Logs.Entries.Where(static x => x.EventId.Id == 9683).Select(static x => x.Level).Should().Equal(LogLevel.Warning);
    }

    [Fact]
    public async Task A_non_fatal_failure_that_does_not_say_the_partition_was_abandoned_changes_nothing()
    {
        ScanEngineTests.ScriptedScan scan = await ScanEngineTests.ScriptedScan.StartAsync();
        await using ScanEngineTests.ScriptedScan guard = scan;

        scan.Reader.Enqueue(new WireReadOutcome.Failure(new WireError.Failed("Local_Other", IsFatal: false), new WirePartition(scan.Topic, 0)));
        Settle(scan);

        scan.Handle.IsRunning.Should().BeTrue();
        scan.Handle.Progress.Partitions.Single().State.Should().BeNull("a driver that keeps the partition readable must not lose it");
        scan.Fixture.Logs.Entries.Should().NotContain(static x => x.EventId.Id == 9683);

        scan.Handle.Stop();
        await scan.Handle.Result.Bounded();
    }

    [Fact]
    public async Task A_failure_that_says_abandoned_and_names_no_partition_changes_nothing()
    {
        ScanEngineTests.ScriptedScan scan = await ScanEngineTests.ScriptedScan.StartAsync();
        await using ScanEngineTests.ScriptedScan guard = scan;

        scan.Reader.Enqueue(new WireReadOutcome.Failure(new WireError.Failed("BatchTooLarge", IsFatal: false, PartitionAbandoned: true), null));
        Settle(scan);

        scan.Handle.IsRunning.Should().BeTrue();
        scan.Handle.Progress.Partitions.Single().State.Should().BeNull("there is no partition to end, and a guess would end the wrong one");
        scan.Fixture.Logs.Entries.Should().NotContain(static x => x.EventId.Id == 9683);

        scan.Handle.Stop();
        await scan.Handle.Result.Bounded();
    }

    [Fact]
    public async Task A_fatal_failure_is_not_taken_for_an_abandoned_partition()
    {
        ScanEngineTests.ScriptedScan scan = await ScanEngineTests.ScriptedScan.StartAsync();
        await using ScanEngineTests.ScriptedScan guard = scan;

        scan.Reader.Enqueue(new WireReadOutcome.Failure(new WireError.Failed("Local_Fatal", IsFatal: true, PartitionAbandoned: true), new WirePartition(scan.Topic, 0)));
        KafkaScanResult result = await scan.Handle.Result.Bounded();

        result.StopReason.Should().Be(KafkaScanStopReason.Failed, "a fatal failure ends the scan as before");
        result.Partitions.Single().State.Should().NotBe(PartitionEndState.Unreadable);
    }
}
