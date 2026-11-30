using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Tests.Contract;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// What the Dekaf wire says when a cluster does not answer within the engine's request timeout (nothing listens on the port, so nothing is reached and nothing is sent): <c>TimedOut</c>, and
/// <c>TimedOutTls</c> on a cluster whose connection is TLS, the one case the sentence about a listener without TLS was measured for.
/// </summary>
public class DekafWireDeadlineTests
{
    private static async Task<WireError?> DeadlineOf(bool useTls)
    {
        await using EngineHarness engine = EngineHarness.ForDekaf(
            new KafkaConnection { BootstrapServers = "127.0.0.1:1", UseTls = useTls },
            catalogTimeToLive: null,
            configure: options => options.RequestTimeout = TimeSpan.FromMilliseconds(1_500));

        return (await engine.Wire.GetMetadataAsync(TestContext.Current.CancellationToken)).Error;
    }

    [Fact]
    public async Task A_deadline_on_a_cluster_that_is_not_tls_is_timed_out()
    {
        WireError? error = await DeadlineOf(useTls: false);

        error.Should().Be(new WireError.Unavailable("TimedOut", Retriable: true));
    }

    [Fact]
    public async Task A_deadline_on_a_tls_cluster_is_timed_out_tls()
    {
        WireError? error = await DeadlineOf(useTls: true);

        error.Should().Be(new WireError.Unavailable("TimedOutTls", Retriable: true));
    }
}
