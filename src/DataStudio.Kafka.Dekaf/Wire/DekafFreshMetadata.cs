using Dekaf.Admin;
using Dekaf.Metadata;
using Dekaf.Networking;

using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>What one all-topics Metadata request answered: the topics with their partitions, the brokers and the cluster's identity.</summary>
/// <param name="Topics">Every topic the principal may DESCRIBE, internal ones included.</param>
/// <param name="Brokers">The brokers.</param>
/// <param name="ClusterId">The cluster id, when the broker sent one.</param>
/// <param name="ControllerId">The controller's id, or a negative number.</param>
internal sealed record DekafMetadataView(IReadOnlyList<TopicInfo> Topics, IReadOnlyList<BrokerNode> Brokers, string? ClusterId, int ControllerId)
{
    private readonly Dictionary<string, TopicInfo> byName = Topics.ToDictionary(static x => x.Name, StringComparer.Ordinal);

    /// <summary>The topic, or <see langword="null" /> when the answer does not list it.</summary>
    /// <param name="topic">The topic.</param>
    public TopicInfo? Topic(string topic) => byName.GetValueOrDefault(topic);

    /// <summary>The leader of a partition in this answer, or <see langword="null" /> when the topic or partition is not in it or has no leader.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="partition">The partition.</param>
    public BrokerNode? Leader(string topic, int partition)
    {
        PartitionInfo? info = Topic(topic)?.Partitions.FirstOrDefault(x => x.PartitionIndex == partition);
        return info is null ? null : Brokers.FirstOrDefault(x => x.NodeId == info.LeaderId);
    }
}

/// <summary>
/// The driver's own metadata, read afresh for every call (D38). Dekaf's admin client keeps its metadata in a cache that is filled once and refreshed every 15 minutes, and no public member of
/// it forces a refresh of every topic, so a topic or a partition added since the client started would be missing from a window built on it, and the scan would report a negative that is not
/// true. Dekaf's <see cref="MetadataManager" /> is public, and <see cref="MetadataManager.RefreshMetadataAsync(CancellationToken)" /> sends an all-topics Metadata request, which names
/// no topic and therefore never creates one; this class owns one over a connection pool of its own (the client's settings, no background refresh, auto-creation off) and sends that request
/// for each read. It starts no telemetry: only Dekaf's admin client does.
/// </summary>
internal sealed class DekafFreshMetadata : IDisposable
{
    private readonly ConnectionPool pool;
    private readonly MetadataManager manager;
    private int disposed;

    /// <summary>Builds the pool and the manager; nothing connects until the first read.</summary>
    /// <param name="settings">The admin settings the cluster's admin client is built from.</param>
    /// <param name="loggerFactory">The engine's logger adapter.</param>
    public DekafFreshMetadata(DekafAdminSettings settings, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(settings);
        AdminClientOptions options = settings.ToOptions();

        pool = new ConnectionPool(
            options.ClientId,
            new ConnectionOptions
            {
                UseTls = options.UseTls,
                TlsConfig = options.TlsConfig,
                RemoteCertificateValidationCallback = options.RemoteCertificateValidationCallback,
                ConnectionTimeout = options.ConnectionTimeout,
                ConnectionTimeoutMax = options.ConnectionTimeoutMax,
                EnableTcpKeepAlive = options.EnableTcpKeepAlive,
                TcpKeepAliveTime = options.TcpKeepAliveTime,
                TcpKeepAliveInterval = options.TcpKeepAliveInterval,
                TcpKeepAliveRetryCount = options.TcpKeepAliveRetryCount,
                RequestTimeout = TimeSpan.FromMilliseconds(options.RequestTimeoutMs),
                ReconnectBackoff = TimeSpan.FromMilliseconds(options.ReconnectBackoffMs),
                ReconnectBackoffMax = TimeSpan.FromMilliseconds(options.ReconnectBackoffMaxMs),
                ConnectionsMaxIdleMs = options.ConnectionsMaxIdleMs,
                SaslMechanism = options.SaslMechanism,
                SaslUsername = options.SaslUsername,
                SaslPassword = options.SaslPassword,
            },
            loggerFactory);

        manager = new MetadataManager(pool, options.BootstrapServers, settings.ToFreshMetadataOptions(), loggerFactory.CreateLogger<MetadataManager>());
    }

    /// <summary>Sends an all-topics Metadata request and returns what it answered.</summary>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<DekafMetadataView> ReadAsync(CancellationToken cancellationToken)
    {
        // The first read initializes the manager, which is itself an all-topics request; every later one forces one.
        if (manager.Metadata.LastRefreshed == default)
        {
            await manager.InitializeAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await manager.RefreshMetadataAsync(topics: null, forceRefresh: true, cancellationToken).ConfigureAwait(false);
        }

        ClusterMetadata metadata = manager.Metadata;
        return new DekafMetadataView(metadata.GetTopics(), metadata.GetBrokers(), metadata.ClusterId, metadata.ControllerId);
    }

    /// <summary>Disposes the manager and the pool; a failing dispose is the caller's to log.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            manager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            pool.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
