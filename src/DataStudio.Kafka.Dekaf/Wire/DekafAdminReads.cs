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
/// the topic under Dekaf's defaults (SPIKE-310 Q1: measured as a super user).
/// </summary>
internal sealed class DekafAdminReads : IDisposable
{
    private readonly AdminClient client;
    private readonly int timeoutMs;
    private int disposed;

    /// <summary>Builds the client; nothing connects until the first call.</summary>
    /// <param name="settings">The admin settings: the endpoint, the request timeout and no auto-creation.</param>
    /// <param name="loggerFactory">The engine's logger adapter.</param>
    public DekafAdminReads(DekafAdminSettings settings, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(settings);
        timeoutMs = settings.RequestTimeoutMs;
        client = new AdminClient(settings.ToOptions(), loggerFactory, settings.ToMetadataOptions());
    }

    /// <summary>Every topic the principal may DESCRIBE, internal ones included; it also refreshes the cached metadata the rest of the facade reads.</summary>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyList<TopicListing>> ListTopicsAsync(CancellationToken cancellationToken) =>
        await client.ListTopicsAsync(new ListTopicsOptions { ListInternal = true, TimeoutMs = timeoutMs }, cancellationToken).ConfigureAwait(false);

    /// <summary>The cached metadata's topic, or <see langword="null" /> when the principal's metadata does not list it. Call <see cref="ListTopicsAsync" /> first.</summary>
    /// <param name="topic">The topic.</param>
    public TopicInfo? CachedTopic(string topic) => client.Metadata.GetTopic(topic);

    /// <summary>The cached brokers.</summary>
    public IReadOnlyList<BrokerNode> CachedBrokers() => client.Metadata.GetBrokers();

    /// <summary>The leader of a partition in the cached metadata, or <see langword="null" />.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="partition">The partition.</param>
    public BrokerNode? CachedLeader(string topic, int partition) => client.Metadata.GetPartitionLeader(topic, partition);

    /// <summary>Partitions, replicas, ISR and the authorized operations (Kafka 4.0 or later). Never <c>DescribeTopicsAsync</c>.</summary>
    /// <param name="topics">The topic names.</param>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyDictionary<string, TopicDescription>> DescribeTopicPartitionsAsync(IEnumerable<string> topics, CancellationToken cancellationToken) =>
        await client.DescribeTopicPartitionsAsync(topics, options: null, cancellationToken).ConfigureAwait(false);

    /// <summary>The cluster id, controller and brokers.</summary>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<ClusterDescription> DescribeClusterAsync(CancellationToken cancellationToken) =>
        await client.DescribeClusterAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>A topic's configuration.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyDictionary<ConfigResource, IReadOnlyList<ConfigEntry>>> DescribeConfigsAsync(string topic, CancellationToken cancellationToken) =>
        await client.DescribeConfigsAsync([ConfigResource.Topic(topic)], options: null, cancellationToken).ConfigureAwait(false);

    /// <summary>List offsets of partitions that exist, one spec kind for all.</summary>
    /// <param name="requests">The partitions with their specs.</param>
    /// <param name="isolation">The isolation level.</param>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyDictionary<DekafTopicPartition, ListOffsetsResultInfo>> ListOffsetsAsync(
        IEnumerable<TopicPartitionOffsetSpec> requests, DekafIsolationLevel isolation, CancellationToken cancellationToken) =>
        await client.ListOffsetsAsync(requests, new ListOffsetsOptions { IsolationLevel = isolation, TimeoutMs = timeoutMs }, cancellationToken).ConfigureAwait(false);

    /// <summary>A group's description.</summary>
    /// <param name="groupId">The group.</param>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyDictionary<string, GroupDescription>> DescribeConsumerGroupsAsync(string groupId, CancellationToken cancellationToken) =>
        await client.DescribeConsumerGroupsAsync([groupId], cancellationToken).ConfigureAwait(false);

    /// <summary>A group's committed offsets for the partitions asked for (the spec overload, filtered on the wire).</summary>
    /// <param name="groupId">The group.</param>
    /// <param name="partitions">The partitions, which the caller has checked against the metadata (an unknown topic costs 700 ms of Dekaf's retries).</param>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyDictionary<string, ConsumerGroupOffsetsResult>> ListConsumerGroupOffsetsAsync(
        string groupId, IReadOnlyList<DekafTopicPartition> partitions, CancellationToken cancellationToken) =>
        await client
            .ListConsumerGroupOffsetsAsync(
                new Dictionary<string, ListConsumerGroupOffsetsSpec> { [groupId] = new() { TopicPartitions = partitions } },
                new ListConsumerGroupOffsetsOptions { TimeoutMs = timeoutMs },
                cancellationToken)
            .ConfigureAwait(false);

    /// <summary>Disposes the client; a failing dispose is the pool's to log.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            // IAdminClient is IAsyncDisposable only; the pool disposes off the caller's thread and never under its lock, and Dekaf's disposal does not block on native code.
            client.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
