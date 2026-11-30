using Dekaf.Admin;
using Dekaf.Metadata;

using Microsoft.Extensions.Logging;

using DekafIsolationLevel = Dekaf.Protocol.Messages.IsolationLevel;
using DekafTopicPartition = Dekaf.TopicPartition;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// The only way the driver touches Dekaf's admin client (hard rule 17, D37): a facade with the reads the wire makes and nothing else. Dekaf's <c>IAdminClient</c> carries
/// <c>CreateTopicsAsync</c>, <c>DeleteTopicsAsync</c>, <c>AlterConfigsAsync</c>, <c>CreateAclsAsync</c>, <c>DeleteConsumerGroupsAsync</c> and <c>AlterConsumerGroupOffsetsAsync</c> on the
/// same interface as its reads, so no other type of this assembly holds the client, and <c>ForbiddenDekafCallsTests</c> reads the IL of the whole assembly for any call to one of them.
/// It is built with <see cref="MetadataOptions.AllowAutoTopicCreation" /> off, and it never calls <c>DescribeTopicsAsync</c>, which sends a single-topic metadata request that creates
/// the topic under Dekaf's defaults (SPIKE-310 Q1: measured as a super user). The topics and partitions it reports are never its own cache's but a fresh all-topics answer
/// (<see cref="ReadMetadataAsync" />), and its own cache is kept level with that answer by replacing the client (<see cref="AlignRouting" />), because no public member refreshes it.
/// </summary>
internal sealed class DekafAdminReads : IDisposable
{
    private const int MaxRetired = 4;

    private readonly DekafAdminSettings settings;
    private readonly ILoggerFactory loggerFactory;
    private readonly Lock gate = new();
    private readonly List<AdminClient> retired = [];
    private AdminClient client;
    private readonly DekafFreshMetadata fresh;
    private readonly int timeoutMs;
    private int disposed;

    /// <summary>Builds the client; nothing connects until the first call.</summary>
    /// <param name="settings">The admin settings: the endpoint, the request timeout and no auto-creation.</param>
    /// <param name="loggerFactory">The engine's logger adapter.</param>
    public DekafAdminReads(DekafAdminSettings settings, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
        this.loggerFactory = loggerFactory;
        timeoutMs = settings.RequestTimeoutMs;
        client = new AdminClient(settings.ToOptions(), loggerFactory, settings.ToMetadataOptions());
        fresh = new DekafFreshMetadata(settings, loggerFactory);
    }

    /// <summary>
    /// What an all-topics Metadata request sent now answers: every topic the principal may DESCRIBE (internal ones included), its partitions and leaders, the brokers and the cluster's
    /// identity. Never the admin client's cached metadata, which Dekaf refreshes every 15 minutes and which no public member can force (D38, <see cref="DekafFreshMetadata" />).
    /// </summary>
    /// <param name="cancellationToken">The call's deadline.</param>
    public Task<DekafMetadataView> ReadMetadataAsync(CancellationToken cancellationToken) => fresh.ReadAsync(cancellationToken);

    /// <summary>
    /// Makes the admin client route a list-offsets call by the leaders <paramref name="view" /> shows. Dekaf's <c>ListOffsetsAsync</c> routes by the client's own cache, which no public member
    /// refreshes (<see cref="DekafFreshMetadata" />), so when that cache disagrees with the fresh answer about a partition's leader (a partition added since the client started has none) the
    /// client is replaced by a new one: its first call reads all topics afresh. No single-topic request is ever sent: the replaced client is retired, not disposed under a call that may still use it.
    /// </summary>
    /// <param name="view">The fresh answer.</param>
    /// <param name="partitions">The partitions about to be asked, all of which <paramref name="view" /> lists with a leader.</param>
    /// <returns>Whether the client was replaced, for a test.</returns>
    public bool AlignRouting(DekafMetadataView view, IEnumerable<DekafTopicPartition> partitions)
    {
        AdminClient current = Volatile.Read(ref client);

        // A client that has not made its first call has no cache yet, and that call reads all topics afresh.
        if (current.Metadata.LastRefreshed == default
            || !partitions.Any(x => current.Metadata.GetPartitionLeader(x.Topic, x.Partition)?.NodeId != view.Leader(x.Topic, x.Partition)?.NodeId))
        {
            return false;
        }

        lock (gate)
        {
            if (Volatile.Read(ref disposed) != 0 || !ReferenceEquals(Volatile.Read(ref client), current))
            {
                // Another call replaced it, or the facade is shutting down.
                return false;
            }

            Volatile.Write(ref client, new AdminClient(settings.ToOptions(), loggerFactory, settings.ToMetadataOptions()));
            retired.Add(current);

            // A client replaced long ago has no call left in it (every call has a deadline): the oldest goes once there are more than a few.
            while (retired.Count > MaxRetired)
            {
                DisposeQuietly(retired[0]);
                retired.RemoveAt(0);
            }
        }

        return true;
    }

    /// <summary>Partitions, replicas, ISR and the authorized operations (Kafka 3.8 and later). Never <c>DescribeTopicsAsync</c>.</summary>
    /// <param name="topics">The topic names.</param>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyDictionary<string, TopicDescription>> DescribeTopicPartitionsAsync(IEnumerable<string> topics, CancellationToken cancellationToken) =>
        await Volatile.Read(ref client).DescribeTopicPartitionsAsync(topics, options: null, cancellationToken).ConfigureAwait(false);

    /// <summary>A topic's configuration.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyDictionary<ConfigResource, IReadOnlyList<ConfigEntry>>> DescribeConfigsAsync(string topic, CancellationToken cancellationToken) =>
        await Volatile.Read(ref client).DescribeConfigsAsync([ConfigResource.Topic(topic)], options: null, cancellationToken).ConfigureAwait(false);

    /// <summary>List offsets of partitions that exist, one spec kind for all.</summary>
    /// <param name="requests">The partitions with their specs.</param>
    /// <param name="isolation">The isolation level.</param>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyDictionary<DekafTopicPartition, ListOffsetsResultInfo>> ListOffsetsAsync(
        IEnumerable<TopicPartitionOffsetSpec> requests, DekafIsolationLevel isolation, CancellationToken cancellationToken) =>
        await Volatile.Read(ref client).ListOffsetsAsync(requests, new ListOffsetsOptions { IsolationLevel = isolation, TimeoutMs = timeoutMs }, cancellationToken).ConfigureAwait(false);

    /// <summary>A group's description.</summary>
    /// <param name="groupId">The group.</param>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyDictionary<string, GroupDescription>> DescribeConsumerGroupsAsync(string groupId, CancellationToken cancellationToken) =>
        await Volatile.Read(ref client).DescribeConsumerGroupsAsync([groupId], cancellationToken).ConfigureAwait(false);

    /// <summary>A group's committed offsets for the partitions asked for (the spec overload, filtered on the wire).</summary>
    /// <param name="groupId">The group.</param>
    /// <param name="partitions">The partitions, which the caller has checked against the metadata (an unknown topic costs 700 ms of Dekaf's retries).</param>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyDictionary<string, ConsumerGroupOffsetsResult>> ListConsumerGroupOffsetsAsync(
        string groupId, IReadOnlyList<DekafTopicPartition> partitions, CancellationToken cancellationToken) =>
        await Volatile.Read(ref client)
            .ListConsumerGroupOffsetsAsync(
                new Dictionary<string, ListConsumerGroupOffsetsSpec> { [groupId] = new() { TopicPartitions = partitions } },
                new ListConsumerGroupOffsetsOptions { TimeoutMs = timeoutMs },
                cancellationToken)
            .ConfigureAwait(false);

    /// <summary>Disposes the client and every one it replaced, and the fresh metadata's connection; a failing dispose is the pool's to log.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            AdminClient[] replaced;
            AdminClient current;

            lock (gate)
            {
                replaced = [.. retired];
                current = client;
                retired.Clear();
            }

            foreach (AdminClient each in replaced)
            {
                DisposeQuietly(each);
            }

            try
            {
                // IAdminClient is IAsyncDisposable only; the pool disposes off the caller's thread and never under its lock, and Dekaf's disposal does not block on native code.
                current.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            finally
            {
                fresh.Dispose();
            }
        }
    }

    private static void DisposeQuietly(AdminClient each)
    {
        try
        {
            each.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // A client that was replaced has nothing more to say.
        }
    }
}
