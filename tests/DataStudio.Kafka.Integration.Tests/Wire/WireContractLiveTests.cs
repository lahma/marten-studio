using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;

namespace DataStudio.Kafka.Integration.Tests.Wire;

/// <summary>
/// <c>WireContract</c> on a real broker (decision 3.5): the same tests the fast suite runs on the fake, here on <c>apache/kafka</c>, so a fast
/// test may rely on a Kafka behaviour only because this proves it. Runs as <c>admin</c>, who could create a topic if the engine asked for one.
/// </summary>
public abstract class WireContractLiveTests(KafkaFixture fixture, KafkaDriverKind driver = KafkaDriverKind.Confluent) : WireContract
{
    internal override Task<IContractCluster> OpenAsync() => Task.FromResult<IContractCluster>(LiveContractCluster.Open(fixture, driver: driver));

    /// <inheritdoc />
    internal override async Task<IAsyncDisposable?> WarmScanAsync(IContractCluster cluster, string topic)
    {
        // R1: the engine is built and has read the topic while it has one partition, before the partition is added, so that the scan below runs on an engine that has something to be stale about.
        LiveScanEngine engine = LiveScanEngine.Create(fixture, "admin", driver: driver);

        try
        {
            (_, KafkaScanResult warm, IReadOnlyList<KafkaMatch> matches) = await engine.RunAsync(LiveScanEngine.Request([topic]), TestContext.Current.CancellationToken);

            warm.StopReason.Should().Be(KafkaScanStopReason.Completed);
            matches.Should().ContainSingle("the topic has one partition with one record when the engine warms");
            return engine;
        }
        catch
        {
            await engine.DisposeAsync();
            throw;
        }
    }

    /// <inheritdoc />
    internal override async Task ScanAfterPartitionAddedAsync(IContractCluster cluster, string topic, IAsyncDisposable? warmed)
    {
        // N10, R1: the scan the engine runs, not only the window it plans: the engine that read the topic with one partition must read the partition that was added after, and say Completed.
        LiveScanEngine engine = (LiveScanEngine) warmed!;

        (_, KafkaScanResult result, IReadOnlyList<KafkaMatch> matches) = await engine.RunAsync(LiveScanEngine.Request([topic]), TestContext.Current.CancellationToken);

        result.StopReason.Should().Be(KafkaScanStopReason.Completed);
        matches.Where(static x => x.Partition == 1).Select(static x => x.Offset).Order().Should().Equal([0L, 1L], "the records of the added partition are matched");
        matches.Should().HaveCount(3, "one record in partition 0 and two in the added partition 1");
    }

    /// <inheritdoc />
    protected override bool SupportsConsumerProtocol => !fixture.Tag.StartsWith('3');

    /// <inheritdoc />
    protected override string RepositionNotAssignedCode => driver == KafkaDriverKind.Dekaf ? "NotAssigned" : base.RepositionNotAssignedCode;
}

/// <summary>
/// <see cref="WireContractLiveTests" /> through the Dekaf driver, on Kafka 4.4.0 only: Dekaf documents Kafka 4.0 as its own floor (the driver reads 3.8 and later, measured on 3.9.2 by `DekafKafka39LiveTests`).
/// The same contract the fake and the Confluent driver meet, so a fast test may rely on a behaviour of Kafka only because the driver shows it too.
/// </summary>
[Collection(KafkaCollections.V4)]
public sealed class WireContractLiveTestsDekaf4(Kafka4Fixture fixture) : WireContractLiveTests(fixture, KafkaDriverKind.Dekaf);

/// <summary><see cref="WireContractLiveTests" /> on Kafka 3.9.2.</summary>
[Collection(KafkaCollections.V39)]
public sealed class WireContractLiveTests39(Kafka39Fixture fixture) : WireContractLiveTests(fixture);

/// <summary>
/// <see cref="WireContractLiveTests" /> on Kafka 4.4.0, which includes the groups on Kafka 4's own consumer protocol (KIP-848): a group whose members joined with <c>group.protocol=consumer</c> is assigned by the
/// broker, described through another request than a classic group, and can hold classic members too (310-E, D50).
/// </summary>
[Collection(KafkaCollections.V4)]
public sealed class WireContractLiveTests4(Kafka4Fixture fixture) : WireContractLiveTests(fixture);
