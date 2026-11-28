using Confluent.Kafka;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Confluent.Wire;

/// <summary>
/// The production factory: one <see cref="ConfluentWire" /> per cluster, over the admin and offsets-reader pools it owns. It is made by the driver, so the
/// container that holds it disposes it, and with it the pools (D36).
/// </summary>
internal sealed class ConfluentWireFactory(
    KafkaAdminPool<IAdminClient> pool,
    KafkaAdminPool<ConfluentOffsetsReader> offsetsPool,
    KafkaEngineSnapshot settings,
    string groupIdPrefix,
    ConfluentClientEvents events,
    KafkaEngineLoggers loggers) : IKafkaWireFactory, IDisposable, IAsyncDisposable
{
    /// <summary>The admin client pool: one client per cluster, disposed when idle.</summary>
    public KafkaAdminPool<IAdminClient> AdminPool => pool;

    /// <summary>The offsets-reader pool of the group-offsets read (librdkafka #5040).</summary>
    public KafkaAdminPool<ConfluentOffsetsReader> OffsetsPool => offsetsPool;

    /// <summary>The handlers of the engine's own clients.</summary>
    public ConfluentClientEvents Events => events;

    /// <inheritdoc />
    public IKafkaWire Create(KafkaClusterDefinition cluster) => new ConfluentWire(cluster, pool, offsetsPool, settings, groupIdPrefix, events, loggers);

    /// <summary>Disposes the pools, the offsets reader's first (the order they were made in, reversed).</summary>
    public void Dispose()
    {
        offsetsPool.Dispose();
        pool.Dispose();
    }

    /// <summary>Disposes the pools, waiting for the clients a call still holds.</summary>
    public async ValueTask DisposeAsync()
    {
        await offsetsPool.DisposeAsync().ConfigureAwait(false);
        await pool.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Builds the admin client of a cluster: the host's configuration with the engine's overrides, the engine's own log and error
    /// handlers, and the host's OAuth hook when it declared one. Nothing else of the host's is applied (D37).
    /// </summary>
    /// <param name="cluster">The cluster.</param>
    /// <param name="events">The engine's handlers.</param>
    public static IAdminClient BuildAdminClient(KafkaClusterDefinition cluster, ConfluentClientEvents events)
    {
        AdminClientConfig config = ConfluentClientSettings.BuildAdminConfig(cluster, events.Overridden(cluster, "admin"));
        string key = cluster.Key;

        AdminClientBuilder builder = new AdminClientBuilder(config)
            .SetLogHandler((_, message) => events.OnLog(key, "admin", message))
            .SetErrorHandler((_, error) => events.OnError(key, "admin", error));

        if (ConfluentCluster.TokenRefresh(cluster) is { } refresh)
        {
            builder.SetOAuthBearerTokenRefreshHandler((client, text) => RefreshToken(refresh, client, text, key, "admin", events));
        }

        return builder.Build();
    }

    /// <summary>Runs the host's token hook; a hook that throws is reported to librdkafka as a failed refresh, so that it retries.</summary>
    /// <param name="refresh">The host's hook.</param>
    /// <param name="client">The engine's client.</param>
    /// <param name="config">The text librdkafka passes.</param>
    /// <param name="cluster">The cluster's key.</param>
    /// <param name="kind">The kind of client.</param>
    /// <param name="events">Where the failure is logged.</param>
    internal static void RefreshToken(
        Action<IClient, string> refresh,
        IClient client,
        string config,
        string cluster,
        string kind,
        ConfluentClientEvents events)
    {
        try
        {
            refresh(client, config);
        }
        catch (Exception exception)
        {
            events.OnTokenRefreshFailed(cluster, kind, exception);
            client.OAuthBearerSetTokenFailure("token refresh failed");
        }
    }
}
