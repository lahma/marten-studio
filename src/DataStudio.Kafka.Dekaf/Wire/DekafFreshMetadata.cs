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
/// for each read. It starts no telemetry (D37): a connection pool and a metadata manager send no <c>GetTelemetrySubscriptions</c> request, only a Dekaf client does, and the clients the driver builds turn that off (<c>DekafAdminSettings.MetricsPush</c>).
/// </summary>
/// <remarks>
/// <b>One request for the calls that wait together.</b> A call takes the answer of a request that <i>began after the call did</i>, so every answer is of a request sent for it (D38) and none
/// is older than the call. A call that arrives while a request is running therefore waits for the next one, and every call that arrives meanwhile shares that next request: a window
/// resolution's concurrent calls cost one or two requests, not one each. A failure is shared by the calls that joined that request, and the next call starts afresh. A call's own cancellation
/// ends its wait and never the request another call is waiting on; the request has its own deadline.
/// </remarks>
internal sealed class DekafFreshMetadata : IDisposable
{
    private readonly ConnectionPool? pool;
    private readonly MetadataManager? manager;
    private readonly Func<CancellationToken, Task<DekafMetadataView>> request;
    private readonly TimeSpan requestTimeout;
    private readonly CancellationTokenSource shutdown = new();
    private readonly Lock gate = new();
    private Flight? running;
    private Flight? next;
    private int disposed;

    /// <summary>Builds the pool and the manager; nothing connects until the first read.</summary>
    /// <param name="build">What the cluster's admin client is built from: today's options, or a callback's (the callback's credentials and TLS reach this connection as they reach the client's).</param>
    /// <param name="requestTimeout">The engine's request timeout.</param>
    /// <param name="loggerFactory">The engine's logger adapter.</param>
    public DekafFreshMetadata(DekafAdminBuild build, TimeSpan requestTimeout, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(build);
        AdminClientOptions options = build.Options;

        pool = new ConnectionPool(options.ClientId, ConnectionOptionsOf(options), loggerFactory);
        manager = new MetadataManager(pool, options.BootstrapServers, build.FreshMetadata, loggerFactory.CreateLogger<MetadataManager>());
        this.requestTimeout = requestTimeout;
        request = SendAsync;
    }

    /// <summary>A source of a test's own: what sends one request, for counting them.</summary>
    /// <param name="request">Sends one request and returns what it answered.</param>
    /// <param name="requestTimeout">The deadline of one request.</param>
    internal DekafFreshMetadata(Func<CancellationToken, Task<DekafMetadataView>> request, TimeSpan requestTimeout)
    {
        this.request = request;
        this.requestTimeout = requestTimeout;
    }

    /// <summary>
    /// The connection options the fresh connection is built with, from the admin client's own options: every setting Dekaf's <c>AdminClient</c> maps to its connection, authentication included
    /// (a callback sets a credential provider, an OAuth bearer provider, an MSK IAM configuration or a GSSAPI one, and a fresh connection that lacked it would hang until its deadline).
    /// <c>DekafFreshMetadataTests</c> compares this with what <c>AdminClient</c>'s own constructor maps and fails on a <c>ConnectionOptions</c> property that is in neither.
    /// </summary>
    /// <param name="options">The admin client's options.</param>
    internal static ConnectionOptions ConnectionOptionsOf(AdminClientOptions options) => new()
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
        SaslCredentialProvider = options.SaslCredentialProvider,
        SaslScramTokenAuth = options.SaslScramTokenAuth,
        SaslScramMaxIterations = options.SaslScramMaxIterations,
        GssapiConfig = options.GssapiConfig,
        OAuthBearerConfig = options.OAuthBearerConfig,
        OAuthBearerTokenProvider = options.OAuthBearerTokenProvider,
        OAuthBearerToken = options.OAuthBearerToken,
        AwsMskIamConfig = options.AwsMskIamConfig,
        ClientDnsLookup = options.ClientDnsLookup,
    };

    /// <summary>Returns what an all-topics Metadata request, sent after this call began, answered.</summary>
    /// <param name="cancellationToken">The call's deadline: it ends this call's wait only.</param>
    public Task<DekafMetadataView> ReadAsync(CancellationToken cancellationToken)
    {
        Flight flight;

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);

            if (running is null)
            {
                flight = running = new Flight();
                Start(flight);
            }
            else
            {
                // A request is already running and began before this call: this call waits for the next one, which the calls that arrive meanwhile share.
                flight = next ??= new Flight();
            }
        }

        return flight.Source.Task.WaitAsync(cancellationToken);
    }

    /// <summary>Disposes the manager and the pool; a failing dispose is the caller's to log.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            shutdown.Cancel();

            if (manager is not null && pool is not null)
            {
                manager.DisposeAsync().AsTask().GetAwaiter().GetResult();
                pool.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }

            shutdown.Dispose();
        }
    }

    private async Task<DekafMetadataView> SendAsync(CancellationToken cancellationToken)
    {
        // The first read initializes the manager, which is itself an all-topics request; every later one forces one.
        if (manager!.Metadata.LastRefreshed == default)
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

    /// <summary>Starts a request off the caller's thread; when it ends, the next one starts if calls are waiting for it.</summary>
    private void Start(Flight flight) => _ = Task.Run(() => RunAsync(flight));

    private async Task RunAsync(Flight flight)
    {
        try
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
            deadline.CancelAfter(requestTimeout);
            flight.Source.TrySetResult(await request(deadline.Token).ConfigureAwait(false));
        }
        catch (Exception exception)
        {
            flight.Source.TrySetException(exception);
        }
        finally
        {
            lock (gate)
            {
                running = next;
                next = null;

                if (running is not null)
                {
                    if (Volatile.Read(ref disposed) == 0)
                    {
                        Start(running);
                    }
                    else
                    {
                        // Shut down: the calls waiting for a request that will never be sent are told so.
                        running.Source.TrySetException(new ObjectDisposedException(nameof(DekafFreshMetadata)));
                        running = null;
                    }
                }
            }
        }
    }

    /// <summary>One request and the calls that take its answer.</summary>
    private sealed class Flight
    {
        public TaskCompletionSource<DekafMetadataView> Source { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
