using Dekaf.Consumer;
using Dekaf.Errors;

using DataStudio.Kafka.Core.Wire;

using DekafHeader = Dekaf.Serialization.Header;
using DekafTopicPartition = Dekaf.TopicPartition;
using DekafTopicPartitionOffset = Dekaf.TopicPartitionOffset;
using DekafTimestampType = Dekaf.Consumer.TimestampType;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// <see cref="IWireScanReader" /> over one Dekaf consumer (D36, D37; SPIKE-310 decisions 4 to 7, 9 and 10). It has no group, is assigned explicit offsets only (<c>IncrementalAssign</c>),
/// never subscribes, commits or stores an offset, and is used from one thread, the scan's.
/// </summary>
/// <remarks>
/// <para>
/// <b>Synchronous over an async client.</b> <see cref="Read" /> blocks the scan's own thread on one pending <c>MoveNextAsync</c> of <c>ConsumeRawBatchAsync</c>, kept across timeouts (an
/// <c>Idle</c> return leaves it pending, and a second one is never started), and copies every record of a batch out at once: the memory of a raw record is pooled and valid only until the next
/// <c>MoveNextAsync</c>. A paused partition's records, copied or still to come, go to a hold the reader keeps itself, because Dekaf allows one record to slip past a pause that races a
/// delivery (spike Q7). <see cref="Close" /> waits for <c>CloseAsync</c>.
/// </para>
/// <para>
/// <b>W1, a deleted offset kills the consumer.</b> With <c>AutoOffsetReset.None</c> the enumerator throws <c>OffsetOutOfRange</c> naming the partition only in its message, and no call on that
/// consumer recovers (spike Q2, four strategies). The reader reports the failure with the partition it parsed (<see cref="DekafPartitionNames" />) and <see cref="Reposition" /> disposes the
/// consumer and builds a new one, assigning every partition still being read at the reader's <b>own</b> tracked next offset and applying the pause set. A failure whose partition cannot be identified
/// is reported as a fatal failure, so the scan stops with its failure reason and never skips silently. After any other fatal failure of the consumer the next read rebuilds it without the
/// partitions already reported as failed.
/// </para>
/// <para>
/// <b>W2, a partition end is not consumption-ordered.</b> Dekaf raises the end while records of that partition are still undelivered when the consumer is slower than the fetch, so an end is
/// held until the partition's position (the reader's own, from the records and from <c>TryGetNextOffset</c>, which counts trailing control records, or Dekaf's, whichever is further) reaches it.
/// </para>
/// <para>
/// <b>B1, <c>LogAppendTime</c>.</b> Since Dekaf 1.30.0 (thomhurst/Dekaf#4220) a <c>LogAppendTime</c> record carries the broker's time (the batch's maximum timestamp, which is every
/// record's under KIP-32), so it is reported as <see cref="WireTimestampType.LogAppendTime" /> with those milliseconds and is judged against the window like any other (D38). Under 1.25 to 1.29 it carried
/// the producer's <c>CreateTime</c> under the broker's label (thomhurst/Dekaf#4209) and was reported with none; the floor is 1.34.0, so that case no longer exists here.
/// </para>
/// </remarks>
internal sealed class DekafScanReader : IWireScanReader
{
    private readonly DekafConsumerSettings settings;
    private readonly string cluster;
    private readonly DekafClientLoggers loggers;
    private readonly Func<IKafkaConsumer<string, byte[]>> build;
    private readonly DekafOutcomeQueue queue = new();
    private readonly DekafEndHolds ends = new();
    private readonly Dictionary<WirePartition, long> next = [];
    private readonly HashSet<WirePartition> assigned = [];
    private readonly HashSet<WirePartition> unassignedPaused = [];
    private readonly HashSet<WirePartition> dropped = [];
    private IKafkaConsumer<string, byte[]> consumer;
    private CancellationTokenSource cancellation = new();
    private IAsyncEnumerator<ConsumeRawBatch>? enumerator;
    private Task<bool>? pending;
    private WirePartition? failedPartition;
    private bool dead;
    private bool closed;
    private bool disposed;

    /// <summary>Builds the consumer; nothing is fetched until <see cref="Assign" />.</summary>
    /// <param name="settings">The consumer's settings.</param>
    /// <param name="cluster">The cluster's key.</param>
    /// <param name="loggers">The engine's logger adapter.</param>
    public DekafScanReader(DekafConsumerSettings settings, string cluster, DekafClientLoggers loggers)
        : this(settings, cluster, loggers, () => BuildChecked(settings, loggers.For(cluster, "scan")))
    {
    }

    /// <summary>Builds the consumer with a factory of a test's own: the way a failing rebuild is made without a broker.</summary>
    /// <param name="settings">The consumer's settings.</param>
    /// <param name="cluster">The cluster's key.</param>
    /// <param name="loggers">The engine's logger adapter.</param>
    /// <param name="build">Builds one consumer.</param>
    internal DekafScanReader(DekafConsumerSettings settings, string cluster, DekafClientLoggers loggers, Func<IKafkaConsumer<string, byte[]>> build)
    {
        this.settings = settings;
        this.cluster = cluster;
        this.loggers = loggers;
        this.build = build;
        consumer = Build();
    }

    /// <summary>Whether the consumer is dead and the next read rebuilds it, for a test.</summary>
    internal bool IsDead => dead;

    /// <summary>How many times the consumer was rebuilt, for a test.</summary>
    internal int Rebuilds { get; private set; }

    /// <summary>How many records of a paused partition Dekaf itself delivered and the reader held, for a test.</summary>
    internal int HeldStrays => queue.Strays;

    /// <summary>How many partition ends Dekaf raised while the reader had not yet read the partition up to them and the reader held, for a test (W2).</summary>
    internal int EarlyEnds { get; private set; }

    /// <inheritdoc />
    public void Assign(IReadOnlyList<WirePartitionOffset> start)
    {
        foreach (WirePartitionOffset position in start)
        {
            // A negative offset is Beginning, End or Stored: none is explicit, and the last would need a group (hard rule 17).
            ArgumentOutOfRangeException.ThrowIfNegative(position.Offset, nameof(start));
        }

        Mapped(() => consumer.Partitions.IncrementalAssign(start.Select(static x => new DekafTopicPartitionOffset(x.Topic, x.Partition, x.Offset)).ToList()));

        foreach (WirePartitionOffset position in start)
        {
            assigned.Add(position.Key);
            next[position.Key] = position.Offset;
        }
    }

    /// <inheritdoc />
    public void Pause(IReadOnlyList<WirePartition> partitions)
    {
        foreach (WirePartition partition in partitions)
        {
            // What was already copied out for this partition goes to the hold, in order.
            if (!queue.Pause(partition))
            {
                continue;
            }

            if (!dead && assigned.Contains(partition) && !unassignedPaused.Contains(partition))
            {
                Mapped(() => consumer.Partitions.Pause(new DekafTopicPartition(partition.Topic, partition.Partition)));
            }
        }
    }

    /// <inheritdoc />
    public void Resume(IReadOnlyList<WirePartition> partitions)
    {
        foreach (WirePartition partition in partitions)
        {
            // What the hold has goes back to the front of the queue, in order, before anything newer.
            if (!queue.Resume(partition))
            {
                continue;
            }

            if (unassignedPaused.Remove(partition) && !dead)
            {
                Mapped(() => consumer.Partitions.IncrementalAssign([new DekafTopicPartitionOffset(partition.Topic, partition.Partition, next.GetValueOrDefault(partition))]));
            }
            else if (!dead && assigned.Contains(partition))
            {
                Mapped(() => consumer.Partitions.Resume(new DekafTopicPartition(partition.Topic, partition.Partition)));
            }
        }
    }

    /// <inheritdoc />
    public void Reposition(WirePartitionOffset position)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position.Offset, nameof(position));

        WirePartition partition = position.Key;

        if (!assigned.Contains(partition))
        {
            throw new WireException(new WireError.Failed("NotAssigned", IsFatal: false));
        }

        // Records of this partition that were copied before the failure sit below the new position or are the ones the engine asks to read again: both are dropped, as an unassign drops
        // what librdkafka queued, and the partition is read from the position it is given.
        queue.Purge(partition);
        next[partition] = position.Offset;
        ends.Forget(partition);
        dropped.Remove(partition);
        failedPartition = null;

        if (dead)
        {
            Rebuild();
            return;
        }

        // Unassign first, then assign: below Dekaf 1.32.1 (fixed by thomhurst/Dekaf#4387), IncrementalAssign on a partition that is already assigned reports the new offset
        // but goes on fetching from the old position; the floor is above that fix, so this step is no longer needed, and removing it is a change of its own (940-K leaves it).
        Mapped(() =>
        {
            consumer.Partitions.IncrementalUnassign([new DekafTopicPartition(partition.Topic, partition.Partition)]);
            consumer.Partitions.IncrementalAssign([new DekafTopicPartitionOffset(partition.Topic, partition.Partition, position.Offset)]);
        });
    }

    /// <inheritdoc />
    public WireReadOutcome Read(TimeSpan timeout)
    {
        if (queue.Next() is { } ready)
        {
            return ready;
        }

        if (dead)
        {
            // The failure that killed the consumer was reported and the engine did not reposition: the partition it named stays out, and the others are read on a consumer of their own.
            if (failedPartition is { } failed)
            {
                dropped.Add(failed);
                failedPartition = null;
            }

            try
            {
                Rebuild();
            }
            catch (WireException exception)
            {
                return new WireReadOutcome.Failure(exception.Error, null);
            }
        }

        enumerator ??= consumer.ConsumeRawBatchAsync(cancellation.Token).GetAsyncEnumerator(cancellation.Token);
        pending ??= enumerator.MoveNextAsync().AsTask();

        bool finished;

        try
        {
            finished = pending.Wait(timeout);
        }
        catch (AggregateException exception)
        {
            pending = null;
            return Failed(exception.InnerException ?? exception);
        }

        if (!finished)
        {
            ReleaseEnds();
            return queue.Next() ?? WireReadOutcome.Idle;
        }

        bool moved = pending.Result;
        pending = null;

        if (!moved)
        {
            dead = true;
            return new WireReadOutcome.Failure(new WireError.Unavailable("EnumeratorEnded", Retriable: true), null);
        }

        ConsumeRawBatch batch = enumerator!.Current;
        Copy(batch);
        ReleaseEnds();

        return queue.Next() ?? WireReadOutcome.Idle;
    }

    /// <inheritdoc />
    public void Close()
    {
        if (closed)
        {
            return;
        }

        closed = true;

        try
        {
            // The consumer has no group and nothing stored, so this commits nothing and leaves nothing behind (D37).
            Shutdown(closeFirst: true);
        }
        finally
        {
            Dispose();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;

        if (!closed)
        {
            Shutdown(closeFirst: false);
        }
    }

    private IKafkaConsumer<string, byte[]> Build()
    {
        try
        {
            return build();
        }
        catch (DekafCallbackRefusedException exception)
        {
            // A refused callback ends the scan with the engine's failure reason: it is never retried, and nothing was connected.
            throw new WireException(new WireError.Failed(exception.Refusal.Code, IsFatal: true));
        }
        catch (Exception exception)
        {
            throw new WireException(DekafErrors.Map(exception, WireCall.Fetch));
        }
    }

    /// <summary>
    /// Builds the scan consumer and connects it. A cluster that carries a builder callback has the read-only check run between <c>Build()</c>, which connects to nothing, and <c>InitializeAsync</c>, which connects:
    /// the check reads the built consumer through Dekaf's public views (no private member), and a refused consumer is disposed before it ever reaches the cluster. A cluster without a callback is built and initialized as it always was.
    /// </summary>
    /// <param name="settings">The consumer's settings.</param>
    /// <param name="loggerFactory">The engine's logger adapter for this scan.</param>
    /// <exception cref="DekafCallbackRefusedException">The callback was refused.</exception>
    internal static IKafkaConsumer<string, byte[]> BuildChecked(DekafConsumerSettings settings, Microsoft.Extensions.Logging.ILoggerFactory loggerFactory)
    {
        // A cluster with a callback runs it and builds in two steps, so that the kind says which failed (the callback threw, or Dekaf refused what it built); one without is built as it always was.
        IKafkaConsumer<string, byte[]> consumer = settings.Endpoint.Callback is not null
            ? DekafCallbackCheck.BuildConsumer(settings, loggerFactory)
            : settings.CreateBuilder(loggerFactory).Build();

        try
        {
            if (settings.Endpoint.Callback is not null && DekafCallbackCheck.CheckBuilt(consumer, settings) is { } refusal)
            {
                throw new DekafCallbackRefusedException(refusal);
            }

            consumer.InitializeAsync().AsTask().GetAwaiter().GetResult();
            return consumer;
        }
        catch
        {
            consumer.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
    }

    /// <summary>Disposes the dead consumer and builds a new one at the tracked offsets (W1).</summary>
    private void Rebuild()
    {
        DisposeConsumerQuietly(closeFirst: false);

        // A pending end is a promise of the old consumer's, and the new one raises its own.
        ends.Clear();
        cancellation.Dispose();
        cancellation = new CancellationTokenSource();
        enumerator = null;
        pending = null;

        // The reader is alive again only once the new consumer exists: a rebuild that fails leaves it dead, so the next read tries again and never reads the disposed one.
        consumer = Build();
        dead = false;
        Rebuilds++;
        unassignedPaused.Clear();

        List<DekafTopicPartitionOffset> start = [];

        foreach (WirePartition partition in assigned)
        {
            if (dropped.Contains(partition))
            {
                continue;
            }

            if (queue.IsPaused(partition))
            {
                // A finished partition is not read again; it is assigned only if the engine resumes it.
                unassignedPaused.Add(partition);
                continue;
            }

            start.Add(new DekafTopicPartitionOffset(partition.Topic, partition.Partition, next.GetValueOrDefault(partition)));
        }

        if (start.Count > 0)
        {
            Mapped(() => consumer.Partitions.IncrementalAssign(start));
        }
    }

    private void Copy(ConsumeRawBatch batch)
    {
        WirePartition partition = new(batch.Topic, batch.Partition);

        if (batch.IsPartitionEof)
        {
            if (batch.PartitionEofOffset is { } end)
            {
                if (Position(partition) < end)
                {
                    EarlyEnds++;
                }

                ends.Hold(partition, end);
            }

            return;
        }

        foreach (ConsumeRawRecord record in batch)
        {
            // The memory of a raw record is pooled and valid until the next MoveNextAsync: everything is copied out now.
            (WireTimestampType timestampType, long timestampMs) = Timestamp(record.TimestampType, record.TimestampMs);
            WireHeader[] headers = [];

            if (record.Headers.Length > 0)
            {
                headers = new WireHeader[record.Headers.Length];
                ReadOnlySpan<DekafHeader> source = record.Headers.Span;

                for (int i = 0; i < headers.Length; i++)
                {
                    headers[i] = new WireHeader(source[i].Key, source[i].IsValueNull ? null : source[i].Value.ToArray());
                }
            }

            WireRecord wire = new(
                partition.Topic,
                partition.Partition,
                record.Offset,
                record.IsKeyNull ? null : record.Key.ToArray(),
                record.IsValueNull ? null : record.Value.ToArray(),
                headers,
                timestampMs,
                timestampType,
                record.LeaderEpoch);

            next[partition] = Math.Max(next.GetValueOrDefault(partition), record.Offset + 1);
            queue.Admit(partition, new WireReadOutcome.Record(wire));
        }

        // The checkpoint counts the control records and aborted batches after the last record, which the end of a partition lies behind.
        if (batch.TryGetNextOffset(out DekafTopicPartitionOffset checkpoint))
        {
            next[partition] = Math.Max(next.GetValueOrDefault(partition), checkpoint.Offset);
        }
    }

    /// <summary>
    /// B1: what a record's timestamp is reported as. A <c>CreateTime</c> record keeps the producer's and a <c>LogAppendTime</c> record the broker's (Dekaf 1.30.0 reads it from the batch,
    /// thomhurst/Dekaf#4220); a record with no timestamp (a pre-0.10 one, or a type this Dekaf does not know) stays unavailable and the engine counts it undecidable (D38).
    /// </summary>
    /// <param name="type">What Dekaf says the timestamp is.</param>
    /// <param name="milliseconds">Dekaf's timestamp in Unix milliseconds.</param>
    internal static (WireTimestampType Type, long Milliseconds) Timestamp(DekafTimestampType type, long milliseconds) => type switch
    {
        DekafTimestampType.CreateTime => (WireTimestampType.CreateTime, milliseconds),
        DekafTimestampType.LogAppendTime => (WireTimestampType.LogAppendTime, milliseconds),
        _ => (WireTimestampType.NotAvailable, -1),
    };

    /// <summary>Releases each held partition end whose partition has been read up to it (W2).</summary>
    private void ReleaseEnds()
    {
        foreach (WireReadOutcome.PartitionEnd end in ends.Released(Position))
        {
            queue.Admit(end.Partition, end);
        }
    }

    private long Position(WirePartition partition)
    {
        long position = next.GetValueOrDefault(partition);

        if (!dead && assigned.Contains(partition) && !queue.IsPaused(partition) && !unassignedPaused.Contains(partition)
            && consumer.Positions.GetPosition(new DekafTopicPartition(partition.Topic, partition.Partition)) is { } dekaf)
        {
            position = Math.Max(position, dekaf);
        }

        return position;
    }

    /// <summary>Turns what the enumerator threw into a failure the scan can act on, and leaves the consumer dead (SPIKE-310 Q2: no recovery works on it).</summary>
    /// <param name="exception">What the enumerator threw.</param>
    internal WireReadOutcome Failed(Exception exception)
    {
        dead = true;

        // A consumer that was told to stop is the end of this reader, not a failure.
        if (exception is OperationCanceledException && cancellation.IsCancellationRequested && closed)
        {
            return WireReadOutcome.Idle;
        }

        WireReadOutcome.Failure failure = Classify(exception, assigned);

        if (failure.Partition is { } named)
        {
            failedPartition = named;
            ends.Forget(named);
        }

        return failure;
    }

    /// <summary>
    /// What a failure of the consumer is, and which partition it is about (W1). A failure that names none of the assigned partitions and is an offset out of range or a topic the principal may not
    /// read is reported as a <b>fatal</b> failure: the engine could not act on it per partition, and ignoring it would be a silent stall, so the scan ends with the failure it knows.
    /// </summary>
    /// <param name="exception">What the enumerator threw.</param>
    /// <param name="assigned">The partitions the reader has assigned.</param>
    internal static WireReadOutcome.Failure Classify(Exception exception, IEnumerable<WirePartition> assigned)
    {
        WirePartition? partition = exception switch
        {
            LogTruncationException { TruncationOffsets.Count: 1 } truncation => new WirePartition(truncation.TruncationOffsets[0].Topic, truncation.TruncationOffsets[0].Partition),

            // A batch over the decompression bound names its partition in SkipOffset itself.
            ConsumeException { SkipOffset: { } skip } => new WirePartition(skip.Topic, skip.Partition),
            _ => DekafPartitionNames.Find(exception.Message, assigned),
        };

        WireError error = DekafErrors.Map(exception, WireCall.Fetch, partition?.Topic, partition);

        if (partition is null && error is WireError.OffsetOutOfRange or WireError.NotAuthorized { ResourceType: KafkaResourceType.Topic })
        {
            return new WireReadOutcome.Failure(new WireError.Failed(error.Code, IsFatal: true), null);
        }

        return new WireReadOutcome.Failure(error, partition);
    }

    private static void Mapped(Action call)
    {
        try
        {
            call();
        }
        catch (Exception exception) when (exception is KafkaException or InvalidOperationException or ArgumentException)
        {
            throw new WireException(DekafErrors.Map(exception, WireCall.Fetch));
        }
    }

    private void Shutdown(bool closeFirst)
    {
        DisposeConsumerQuietly(closeFirst);
        cancellation.Dispose();
    }

    private void DisposeConsumerQuietly(bool closeFirst)
    {
        TimeSpan wait = settings.ApiTimeout;

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already stopped.
        }

        try
        {
            pending?.Wait(TimeSpan.FromSeconds(1));
        }
        catch (Exception)
        {
            // The pending move ended with the cancellation, or with the failure that was already reported.
        }

        try
        {
            enumerator?.DisposeAsync().AsTask().Wait(wait);
        }
        catch (Exception)
        {
            // A faulted enumerator has nothing more to say.
        }

        try
        {
            if (closeFirst)
            {
                using CancellationTokenSource deadline = new(wait);
                consumer.CloseAsync(deadline.Token).AsTask().Wait(wait);
            }
        }
        catch (Exception)
        {
            // The consumer is disposed anyway.
        }

        try
        {
            consumer.DisposeAsync().AsTask().Wait(wait);
        }
        catch (Exception)
        {
            // Disposal of a dead consumer may throw the failure that killed it.
        }
    }
}
