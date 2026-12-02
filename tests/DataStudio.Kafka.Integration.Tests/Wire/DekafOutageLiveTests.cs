using System.Diagnostics;
using System.Globalization;

using DataStudio.Kafka.Core.Catalog;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Integration.Tests.Wire;

/// <summary>
/// A metadata read after the first one, while the broker is away, through the Dekaf driver (370-D2, review F1 of 370-D). Since Dekaf 1.31.0 the driver reads fresh metadata with
/// <c>ListTopicsAsync</c>, which retries a failed refresh until its deadline, so an outage costs the whole request timeout and is reported as <c>Unavailable</c> with the code of the deadline,
/// not at once as <c>MetadataRefreshFailed</c>. The test pins what a host sees: the outcome, the reason the engine records (event 9654) and that the read ends within the request timeout and a margin.
/// </summary>
[Collection(KafkaCollections.Restart)]
public sealed class DekafOutageLiveTests
{
    /// <summary>The request timeout the engine is given: shorter than the default, so that the test is quick, and long enough that a connect that is refused at once cannot be mistaken for it.</summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(6);

    /// <summary>How long past the request timeout a call may take: the scheduling of a loaded host.</summary>
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(5);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A metadata read while the broker is away, after one that answered, ends within the request timeout as <c>Unavailable</c>, and the engine records the code of the deadline.</summary>
    [KafkaFact]
    public async Task A_metadata_read_after_the_first_ends_unavailable_within_the_request_timeout_when_the_broker_is_away()
    {
        await using RestartableKafkaFixture broker = new(KafkaFixture.Image4);
        await broker.InitializeAsync();
        await using LiveContractCluster cluster = LiveContractCluster.Open(broker, requestTimeout: RequestTimeout, driver: KafkaDriverKind.Dekaf);

        KafkaWireReads reads = cluster.Engine.Provider.GetRequiredService<KafkaWireReads>();
        string key = EngineHarness.ClusterKey;

        (await reads.MetadataAsync(key, Token)).IsOk.Should().BeTrue("the first read answers, so that the client has a connection to lose");

        await DockerCli.StopAsync(broker.ContainerId);

        Stopwatch clock = Stopwatch.StartNew();
        WireResult<WireMetadata> outage = await reads.MetadataAsync(key, Token).WaitAsync(RequestTimeout + Margin + Margin, Token);
        TimeSpan took = clock.Elapsed;

        CapturedLogEntry[] unreachable = [.. cluster.Engine.Logs.Entries.Where(static x => x.EventId.Id == 9654)];
        string seen = string.Create(
            CultureInfo.InvariantCulture,
            $"the read took {took.TotalSeconds:F1}s (request timeout {RequestTimeout.TotalSeconds:F0}s) and ended {outage.Error?.Kind}:{outage.Error?.Code}; the engine recorded: {string.Join(" | ", unreachable.Select(static x => x.Level + " " + x.Message))}");

        TestContext.Current.SendDiagnosticMessage(seen);

        outage.IsOk.Should().BeFalse(seen);
        outage.Error.Should().BeOfType<WireError.Unavailable>(seen);
        outage.Error!.Code.Should().Be("TimedOut", "Dekaf retries the refresh until the request timeout, and the deadline is what ends it: " + seen);
        took.Should().BeLessThan(RequestTimeout + Margin, seen);
        unreachable.Should().NotBeEmpty("the engine says a cluster could not be reached: " + seen);
        unreachable[0].Message.Should().Contain(outage.Error!.Code, seen);
        unreachable[0].Level.Should().Be(LogLevel.Warning, seen);
    }
}
