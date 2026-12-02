using Dekaf.Admin;

using Microsoft.Extensions.Logging;

using DekafIsolationLevel = Dekaf.Protocol.Messages.IsolationLevel;
using DekafTopicPartition = Dekaf.TopicPartition;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// The only way the driver touches Dekaf's admin client (hard rule 17, D37): a facade with the reads the wire makes and nothing else. Dekaf's <c>IAdminClient</c> carries
/// <c>CreateTopicsAsync</c>, <c>DeleteTopicsAsync</c>, <c>AlterConfigsAsync</c>, <c>CreateAclsAsync</c>, <c>DeleteConsumerGroupsAsync</c> and <c>AlterConsumerGroupOffsetsAsync</c> on the
/// same interface as its reads, so no other type of this assembly holds the client, and <c>ForbiddenDekafCallsTests</c> reads the IL of the whole assembly for any call to one of them.
/// It is built with auto-creation off (<c>WithAllowAutoTopicCreation(false)</c>, last), and it never calls <c>DescribeTopicsAsync</c>, which sends a single-topic metadata request that creates
/// the topic under Dekaf's defaults (SPIKE-310 Q1: measured as a super user). The topics and partitions it reports are never its own cache's but a fresh answer
/// (<see cref="ReadMetadataAsync" />): the same all-topics request that refreshes the client's own cache, so a list-offsets call is routed by leaders as new as the answer.
/// </summary>
internal sealed class DekafAdminReads : IDisposable
{
    private readonly IAdminClient client;
    private readonly DekafFreshMetadata fresh;
    private readonly int timeoutMs;
    private int disposed;

    /// <summary>
    /// Builds the client, on the one path every cluster takes (the neutral connection, the cluster's callback if it has one, the driver's overrides last, the check of what was built: <see cref="DekafCallbackCheck.BuildAdmin" />);
    /// nothing connects until the first call.
    /// </summary>
    /// <param name="settings">The admin settings: the endpoint, the request timeout and no auto-creation.</param>
    /// <param name="loggerFactory">The engine's logger adapter.</param>
    /// <exception cref="DekafCallbackRefusedException">The cluster's callback was refused.</exception>
    public DekafAdminReads(DekafAdminSettings settings, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(settings);

        timeoutMs = settings.RequestTimeoutMs;
        client = DekafCallbackCheck.BuildAdmin(settings, loggerFactory);
        fresh = new DekafFreshMetadata(client, TimeSpan.FromMilliseconds(settings.RequestTimeoutMs));
    }

    /// <summary>The client calls are made on, for a test.</summary>
    internal IAdminClient Current => client;

    /// <summary>
    /// What an all-topics Metadata request sent now answers: every topic the principal may DESCRIBE (internal ones included), its partitions and leaders, the brokers and the cluster's
    /// identity. Never the admin client's cached metadata as it stood before this call (D38, <see cref="DekafFreshMetadata" />).
    /// </summary>
    /// <param name="cancellationToken">The call's deadline.</param>
    public Task<DekafMetadataView> ReadMetadataAsync(CancellationToken cancellationToken) => fresh.ReadAsync(cancellationToken);

    /// <summary>Partitions, replicas, ISR and the authorized operations (Kafka 3.8 and later). Never <c>DescribeTopicsAsync</c>.</summary>
    /// <param name="topics">The topic names.</param>
    /// <param name="cancellationToken">The call's deadline.</param>
    public async Task<IReadOnlyDictionary<string, TopicDescription>> DescribeTopicPartitionsAsync(IEnumerable<string> topics, CancellationToken cancellationToken) =>
        await client.DescribeTopicPartitionsAsync(topics, options: null, cancellationToken).ConfigureAwait(false);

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

    /// <summary>Disposes the client.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            try
            {
                // IAdminClient is IAsyncDisposable only; the pool disposes off the caller's thread and never under its lock, and Dekaf's disposal does not block on native code.
                client.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            finally
            {
                fresh.Dispose();
            }
        }
    }
}
