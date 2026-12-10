using System.Diagnostics;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Integration.Tests.Wire;

/// <summary>
/// The Dekaf driver's admin pool is disposed with the host (#188, the twin of <c>AdminPoolShutdownLiveTests</c> for <see cref="DekafAdminPool" />): a host that stops disposes the container,
/// the container the wire factory and the factory the pool, and no admin client outlives it. The first test reads a real broker, so that the pool holds a client that has connected;
/// the second stops the host during a read against a cluster that does not answer (nothing listens on port 1), where the pool waits for the lease the call holds.
/// </summary>
[Collection(KafkaCollections.V4)]
public sealed class DekafAdminPoolShutdownLiveTests(Kafka4Fixture fixture)
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [KafkaFact]
    public async Task Disposing_the_host_after_a_read_disposes_the_admin_client_within_the_bound_and_logs_no_error()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        EngineHarness harness = EngineHarness.ForDekaf(fixture.Connection("admin"), trustedRoots: fixture.DekafTrust);
        DekafAdminPool pool = PoolOf(harness);
        KafkaClusterDefinition definition = harness.Provider.GetRequiredService<KafkaClusterRegistry>().Get(EngineHarness.ClusterKey);

        (await harness.Wire.GetMetadataAsync(Token)).IsOk.Should().BeTrue("the read connected, so that the pool holds a client that has been used");
        pool.ClientCount.Should().Be(1, "the read rented the cluster's client");

        // The client itself, held through a lease that is released at once: its slot stays in the pool, so this is the pool's own client.
        DekafAdminReads client;

        using (DekafAdminPool.Lease lease = pool.Rent(definition))
        {
            client = lease.Client;
        }

        Stopwatch clock = Stopwatch.StartNew();
        await harness.DisposeAsync().AsTask().WaitAsync(Bound, TimeProvider.System, Token);
        clock.Elapsed.Should().BeLessThan(Bound);

        pool.ClientCount.Should().Be(0, "the pool dropped its clients");

        Func<Task> readOnDisposed = () => client.ReadMetadataAsync(Token);
        await readOnDisposed.Should().ThrowAsync<ObjectDisposedException>("the pool disposed the client it held");

        Action rent = () => pool.Rent(definition);
        rent.Should().Throw<ObjectDisposedException>("a pool that was shut down refuses new leases");

        harness.Logs.Entries.Should().NotContain(static x => x.EventId.Id == 9664, "every client was disposed cleanly");
        harness.Logs.Entries.Should().NotContain(static x => x.Level >= LogLevel.Warning, "disposing the host logs no warning or error");
    }

    [KafkaFact]
    public async Task Disposing_the_host_during_a_blocked_metadata_read_waits_for_the_lease_and_disposes_the_client_cleanly()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        EngineHarness harness = EngineHarness.ForDekaf(
            new KafkaConnection { BootstrapServers = "127.0.0.1:1" },
            configure: static options => options.RequestTimeout = TimeSpan.FromSeconds(5));

        DekafAdminPool pool = PoolOf(harness);
        KafkaClusterDefinition definition = harness.Provider.GetRequiredService<KafkaClusterRegistry>().Get(EngineHarness.ClusterKey);
        using CancellationTokenSource caller = new();

        Task<WireResult<WireMetadata>> read = harness.Wire.GetMetadataAsync(caller.Token);

        // The pool creates the client and the call takes its lease before it blocks: a wait on that condition.
        SpinWait.SpinUntil(() => pool.ClientCount == 1, Bound).Should().BeTrue("the read rented the cluster's client");

        DekafAdminReads client;

        using (DekafAdminPool.Lease lease = pool.Rent(definition))
        {
            client = lease.Client;
        }

        // The visitor leaves the page: the caller's wait ends, the call itself goes on holding its lease until its own deadline.
        await caller.CancelAsync();
        Func<Task> wait = () => read;
        await wait.Should().ThrowAsync<OperationCanceledException>();

        // The host stops while the read is still in flight.
        Task dispose = harness.DisposeAsync().AsTask();
        dispose.IsCompleted.Should().BeFalse("the pool waits for the client a call still holds");

        await dispose.WaitAsync(Bound, TimeProvider.System, Token);

        pool.ClientCount.Should().Be(0);

        // The last lease disposes the retired client off the caller's thread, and the pool's wait ends once it has: no further wait is needed.
        Func<Task> readOnDisposed = () => client.ReadMetadataAsync(Token);
        await readOnDisposed.Should().ThrowAsync<ObjectDisposedException>("the retired client was disposed when its last lease was released");

        harness.Logs.Entries.Should().NotContain(static x => x.EventId.Id == 9664, "the retired client was disposed cleanly");
        harness.Logs.Entries.Should().NotContain(static x => x.Level >= LogLevel.Error, "disposing the host during a read logs no error");
    }

    private static DekafAdminPool PoolOf(EngineHarness harness) =>
        ((DekafWireFactory) harness.Provider.GetRequiredService<IKafkaWireFactory>()).AdminPool;
}
