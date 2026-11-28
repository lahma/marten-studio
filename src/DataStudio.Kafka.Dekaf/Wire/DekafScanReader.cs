using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>The scan reader over Dekaf: the next commit of this packet (310-D B) writes it.</summary>
internal sealed class DekafScanReader : IWireScanReader
{
    /// <summary>Builds the reader.</summary>
    /// <param name="settings">The consumer's settings.</param>
    /// <param name="cluster">The cluster's key.</param>
    /// <param name="loggers">The engine's logger adapter.</param>
    public DekafScanReader(DekafConsumerSettings settings, string cluster, DekafClientLoggers loggers)
    {
        _ = settings;
        _ = cluster;
        _ = loggers;
        throw new NotSupportedException("The Dekaf scan reader is not written yet.");
    }

    /// <inheritdoc />
    public void Assign(IReadOnlyList<WirePartitionOffset> start) => throw new NotSupportedException();

    /// <inheritdoc />
    public void Pause(IReadOnlyList<WirePartition> partitions) => throw new NotSupportedException();

    /// <inheritdoc />
    public void Resume(IReadOnlyList<WirePartition> partitions) => throw new NotSupportedException();

    /// <inheritdoc />
    public void Reposition(WirePartitionOffset position) => throw new NotSupportedException();

    /// <inheritdoc />
    public WireReadOutcome Read(TimeSpan timeout) => throw new NotSupportedException();

    /// <inheritdoc />
    public void Close() => throw new NotSupportedException();

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
