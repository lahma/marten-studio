using Dekaf;
using Dekaf.Consumer;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// The rebalance listener of a scan consumer whose cluster carries a builder callback (D37). Dekaf calls a listener that also implements <see cref="IPartitionStopListener" /> from the close path of every consumer,
/// groupless or not, with the partitions it was assigned; a host's listener, shared with its own Wolverine consumers, would be told those partitions stopped each time a visitor's scan ended. The driver
/// sets this one last (<c>WithRebalanceListener</c> replaces both the listener and the consumer-aware one), so no listener of the host's is ever run. It does <b>not</b> implement
/// <see cref="IPartitionStopListener" />, and a scan consumer has no group, so it is never called at all.
/// </summary>
internal sealed class DekafNoRebalance : IRebalanceListener
{
    /// <summary>The one instance.</summary>
    public static readonly IRebalanceListener Instance = new DekafNoRebalance();

    private DekafNoRebalance()
    {
    }

    /// <inheritdoc />
    public ValueTask OnPartitionsAssignedAsync(IEnumerable<TopicPartition> partitions, CancellationToken cancellationToken) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask OnPartitionsRevokedAsync(IEnumerable<TopicPartition> partitions, CancellationToken cancellationToken) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask OnPartitionsLostAsync(IEnumerable<TopicPartition> partitions, CancellationToken cancellationToken) => ValueTask.CompletedTask;
}
