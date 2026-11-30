using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// The production factory: one <see cref="DekafWire" /> per cluster, over the admin pool it owns. It is made by the driver, so the container that holds it disposes it, and with it
/// the pool (D36).
/// </summary>
internal sealed class DekafWireFactory(DekafAdminPool pool, KafkaEngineSnapshot settings, DekafClientLoggers clientLoggers, KafkaEngineLoggers loggers)
    : IKafkaWireFactory, IDisposable, IAsyncDisposable
{
    /// <summary>The admin pool: one client per cluster, disposed when idle.</summary>
    public DekafAdminPool AdminPool => pool;

    /// <inheritdoc />
    public IKafkaWire Create(KafkaClusterDefinition cluster) => new DekafWire(cluster, pool, settings, clientLoggers, loggers);

    /// <summary>Disposes the pool.</summary>
    public void Dispose() => pool.Dispose();

    /// <summary>Disposes the pool, waiting for the clients a call still holds.</summary>
    public ValueTask DisposeAsync() => pool.DisposeAsync();

    /// <summary>Builds the admin facade of a cluster: Dekaf's client with the engine's overrides and the engine's own logger, and nothing else of the host's (D37).</summary>
    /// <param name="cluster">The cluster.</param>
    /// <param name="requestTimeout">The engine's request timeout.</param>
    /// <param name="clientLoggers">The engine's logger adapter.</param>
    /// <param name="time">The clock a replaced client's age is read from: the engine's.</param>
    public static DekafAdminReads BuildAdmin(KafkaClusterDefinition cluster, TimeSpan requestTimeout, DekafClientLoggers clientLoggers, TimeProvider? time = null) =>
        new(DekafClientSettings.Admin(cluster, requestTimeout), clientLoggers.For(cluster.Key, "admin"), time);
}
