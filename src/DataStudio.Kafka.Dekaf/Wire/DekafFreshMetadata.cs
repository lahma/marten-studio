using Dekaf.Admin;
using Dekaf.Metadata;

using DekafErrorCode = Dekaf.Protocol.ErrorCode;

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
/// The driver's own metadata, read afresh for every call (D38). Dekaf's admin client keeps its metadata in a cache that is refreshed in the background every 15 minutes, so a topic or a partition added since
/// would be missing from a window built on the cache alone, and the scan would report a negative that is not true. Since Dekaf 1.31.0 <c>ListTopicsAsync</c> asks the cluster on every call (an all-topics Metadata request,
/// which names no topic and therefore never creates one), and the client's own <see cref="IAdminClient.Metadata" /> is then fresh: the request is that call, and the answer is read from the metadata it refreshed (topics, partitions,
/// leaders, brokers, cluster id and controller), on the admin client's own connection and with its own credentials, so the driver holds one connection pool per cluster. It starts no telemetry (D37): the client the driver builds
/// turns that off (<c>DekafAdminSettings.MetricsPush</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>One request for the calls that wait together.</b> A call takes the answer of a request that <i>began after the call did</i>, so every answer is of a request sent for it (D38) and none
/// is older than the call. A call that arrives while a request is running therefore waits for the next one, and every call that arrives meanwhile shares that next request: a window
/// resolution's concurrent calls cost one or two requests, not one each. A failure is shared by the calls that joined that request, and the next call starts afresh. A call's own cancellation
/// ends its wait and never the request another call is waiting on; the request has its own deadline. The flights also make the first call exact among metadata reads: the first request is the one that initializes the client, and a metadata read that
/// arrives during it waits for the next, which is a forced refresh. Another call of the facade (a description of topics, configs or a group) can start the client's initialization first, and the first metadata read then joins an initialization that began before it did: a window of one request.
/// </para>
/// <para>
/// <b>Not one atomic snapshot.</b> <c>admin.Metadata</c>'s reads (the topics, the brokers, the cluster id, the controller) are separate volatile reads of the client's metadata, so a background refresh between them mixes two
/// fresh answers of the cluster, never a stale one: the answer is at least as new as the request that was sent for the call.
/// </para>
/// </remarks>
internal sealed class DekafFreshMetadata : IDisposable
{
    private readonly Func<CancellationToken, Task<DekafMetadataView>> request;
    private readonly TimeSpan requestTimeout;
    private readonly CancellationTokenSource shutdown = new();
    private readonly Lock gate = new();
    private Flight? running;
    private Flight? next;
    private int disposed;

    /// <summary>Reads the metadata through the cluster's admin client; nothing connects until the first read.</summary>
    /// <param name="admin">The cluster's admin client, which the caller owns and disposes.</param>
    /// <param name="requestTimeout">The engine's request timeout.</param>
    public DekafFreshMetadata(IAdminClient admin, TimeSpan requestTimeout)
        : this(token => SendAsync(admin, token), requestTimeout)
    {
        ArgumentNullException.ThrowIfNull(admin);
    }

    /// <summary>A source of a test's own: what sends one request, for counting them.</summary>
    /// <param name="request">Sends one request and returns what it answered.</param>
    /// <param name="requestTimeout">The deadline of one request.</param>
    internal DekafFreshMetadata(Func<CancellationToken, Task<DekafMetadataView>> request, TimeSpan requestTimeout)
    {
        this.request = request;
        this.requestTimeout = requestTimeout;
    }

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

    /// <summary>Ends the request that is running and refuses new reads; the admin client is its owner's to dispose.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            shutdown.Cancel();
            shutdown.Dispose();
        }
    }

    /// <summary>
    /// One request: <c>ListTopicsAsync</c>, which asks the cluster every call (Dekaf 1.31.0; the first call initializes the client with the same all-topics request), then the client's own metadata, which it refreshed.
    /// A topic the cache keeps only because a call asked for a name that does not exist (<c>UnknownTopicOrPartition</c>) is not a topic; the driver names none, and the filter is Dekaf's own in <c>ListTopicsAsync</c>.
    /// </summary>
    private static async Task<DekafMetadataView> SendAsync(IAdminClient admin, CancellationToken cancellationToken)
    {
        await admin.ListTopicsAsync(new ListTopicsOptions { ListInternal = true }, cancellationToken).ConfigureAwait(false);

        ClusterMetadata metadata = admin.Metadata;
        return new DekafMetadataView([.. metadata.GetTopics().Where(static x => x.ErrorCode != DekafErrorCode.UnknownTopicOrPartition)], metadata.GetBrokers(), metadata.ClusterId, metadata.ControllerId);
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
