using System.Buffers;

using Dekaf.Compression;
using Dekaf.Protocol.Records;

namespace DataStudio.Kafka.Tests.Support;

/// <summary>A codec a host registered on Dekaf's process-wide registry before Data Studio did: it wraps the real one and counts what it was used for.</summary>
/// <param name="inner">The codec it forwards to.</param>
internal sealed class CountingCodec(ICompressionCodec inner) : ICompressionCodec
{
    private int decompressions;

    /// <summary>How many batches it decompressed.</summary>
    public int Decompressions => Volatile.Read(ref decompressions);

    /// <inheritdoc />
    public CompressionType Type => inner.Type;

    /// <inheritdoc />
    public void Compress(ReadOnlySequence<byte> source, IBufferWriter<byte> destination) => inner.Compress(source, destination);

    /// <inheritdoc />
    public void Decompress(ReadOnlySequence<byte> source, IBufferWriter<byte> destination)
    {
        Interlocked.Increment(ref decompressions);
        inner.Decompress(source, destination);
    }
}
