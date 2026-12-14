using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Tests.Support.FakeKafka;

namespace DataStudio.Kafka.Tests.Support;

/// <summary>A wire that answers as the fake does, except that the metadata call throws after <paramref name="answers" /> answers: what a page's "could not read from the cluster" state is reached by.</summary>
internal sealed class MetadataThrowingWire(FakeKafkaWire inner, int answers = 0) : IKafkaWire
{
    private int calls;

    public string ClusterKey => inner.ClusterKey;

    public Task<WireResult<WireMetadata>> GetMetadataAsync(CancellationToken cancellationToken) =>
        Interlocked.Increment(ref calls) > answers ? throw new InvalidOperationException("The broker went away.") : inner.GetMetadataAsync(cancellationToken);

    public Task<WireResult<IReadOnlyList<WireTopicDescription>>> DescribeTopicsAsync(IReadOnlyList<KafkaTopicName> topics, CancellationToken cancellationToken) =>
        inner.DescribeTopicsAsync(topics, cancellationToken);

    public Task<WireResult<WireClusterDescription>> DescribeClusterAsync(CancellationToken cancellationToken) => inner.DescribeClusterAsync(cancellationToken);

    public Task<WireResult<IReadOnlyList<WireOffset>>> ListOffsetsAsync(
        IReadOnlyList<WirePartition> partitions, WireOffsetSpec spec, WireIsolation isolation, CancellationToken cancellationToken) =>
        inner.ListOffsetsAsync(partitions, spec, isolation, cancellationToken);

    public Task<WireResult<WireTopicConfig>> DescribeTopicConfigAsync(KafkaTopicName topic, CancellationToken cancellationToken) =>
        inner.DescribeTopicConfigAsync(topic, cancellationToken);

    public Task<WireResult<IReadOnlyList<WireGroupOffset>>> ListGroupOffsetsAsync(string groupId, IReadOnlyList<WirePartition> partitions, CancellationToken cancellationToken) =>
        inner.ListGroupOffsetsAsync(groupId, partitions, cancellationToken);

    public Task<WireResult<WireGroupDescription>> DescribeGroupAsync(string groupId, CancellationToken cancellationToken) =>
        inner.DescribeGroupAsync(groupId, cancellationToken);

    public IWireScanReader OpenReader(WireReaderOptions options) => inner.OpenReader(options);
}
