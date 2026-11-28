using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// What the reader has copied out of Dekaf and not yet handed to the scan, with the hold of the paused partitions (SPIKE-310 Q7, rule 3): a pause pulls the partition's already-copied outcomes
/// out of the queue, anything Dekaf still delivers for a paused partition goes to the hold, and a resume puts the hold back at the front of the queue before anything newer. Without it, 600
/// records of a paused partition were returned in 40 trials. Used from one thread, the scan's; it holds no Dekaf type, so the fast suite tests it.
/// </summary>
internal sealed class DekafOutcomeQueue
{
    private readonly Queue<WireReadOutcome> queue = new();
    private readonly Dictionary<WirePartition, List<WireReadOutcome>> held = [];
    private readonly HashSet<WirePartition> paused = [];

    /// <summary>How many outcomes wait to be returned.</summary>
    public int Count => queue.Count;

    /// <summary>How many outcomes the hold has, over every partition.</summary>
    public int HeldCount => held.Values.Sum(static x => x.Count);

    /// <summary>How many outcomes of a paused partition were admitted after the pause (they went to the hold).</summary>
    public int Strays { get; private set; }

    /// <summary>Whether a partition is paused.</summary>
    /// <param name="partition">The partition.</param>
    public bool IsPaused(WirePartition partition) => paused.Contains(partition);

    /// <summary>Adds an outcome: to the queue, or to the hold when its partition is paused.</summary>
    /// <param name="partition">The partition it belongs to.</param>
    /// <param name="outcome">The outcome.</param>
    public void Admit(WirePartition partition, WireReadOutcome outcome)
    {
        if (paused.Contains(partition))
        {
            Strays++;
            HoldOf(partition).Add(outcome);
        }
        else
        {
            queue.Enqueue(outcome);
        }
    }

    /// <summary>The next outcome, or <see langword="null" /> when none waits.</summary>
    public WireReadOutcome? Next() => queue.Count > 0 ? queue.Dequeue() : null;

    /// <summary>Pauses a partition: what was copied for it moves to the hold, in order. Returns whether it was not paused already.</summary>
    /// <param name="partition">The partition.</param>
    public bool Pause(WirePartition partition)
    {
        if (!paused.Add(partition))
        {
            return false;
        }

        List<WireReadOutcome> keep = [];

        foreach (WireReadOutcome outcome in queue)
        {
            if (PartitionOf(outcome) == partition)
            {
                HoldOf(partition).Add(outcome);
            }
            else
            {
                keep.Add(outcome);
            }
        }

        Refill(keep);
        return true;
    }

    /// <summary>Resumes a partition: the hold goes back to the front of the queue, in order. Returns whether it was paused.</summary>
    /// <param name="partition">The partition.</param>
    public bool Resume(WirePartition partition)
    {
        if (!paused.Remove(partition))
        {
            return false;
        }

        if (held.Remove(partition, out List<WireReadOutcome>? back))
        {
            Refill([.. back, .. queue]);
        }

        return true;
    }

    /// <summary>Forgets everything copied for a partition, queued or held: it is read again from a new position.</summary>
    /// <param name="partition">The partition.</param>
    public void Purge(WirePartition partition)
    {
        Refill([.. queue.Where(x => PartitionOf(x) != partition)]);
        held.Remove(partition);
    }

    /// <summary>The partition an outcome is about, or <see langword="null" /> for one that is about none.</summary>
    /// <param name="outcome">The outcome.</param>
    public static WirePartition? PartitionOf(WireReadOutcome outcome) => outcome switch
    {
        WireReadOutcome.Record record => new WirePartition(record.Value.Topic, record.Value.Partition),
        WireReadOutcome.PartitionEnd end => end.Partition,
        _ => null,
    };

    private List<WireReadOutcome> HoldOf(WirePartition partition)
    {
        if (!held.TryGetValue(partition, out List<WireReadOutcome>? list))
        {
            held[partition] = list = [];
        }

        return list;
    }

    private void Refill(IEnumerable<WireReadOutcome> outcomes)
    {
        WireReadOutcome[] copy = [.. outcomes];
        queue.Clear();

        foreach (WireReadOutcome outcome in copy)
        {
            queue.Enqueue(outcome);
        }
    }
}

/// <summary>
/// The partition ends Dekaf has raised that the reader has not passed on (W2, SPIKE-310 Q2): with a prefetch queue that can hold a partition's tail and a consumer slower than the fetch, the end
/// arrives while up to 80 % of the partition's records are still undelivered (measured: <c>p1: EOF@5000 after only 1008 delivered</c>), so an end is held until the partition's position reaches it.
/// </summary>
internal sealed class DekafEndHolds
{
    private readonly Dictionary<WirePartition, long> ends = [];

    /// <summary>How many ends are held.</summary>
    public int Count => ends.Count;

    /// <summary>Holds an end; a later one for the same partition replaces it.</summary>
    /// <param name="partition">The partition.</param>
    /// <param name="offset">The offset the end is at.</param>
    public void Hold(WirePartition partition, long offset) => ends[partition] = offset;

    /// <summary>Forgets a partition's held end.</summary>
    /// <param name="partition">The partition.</param>
    public void Forget(WirePartition partition) => ends.Remove(partition);

    /// <summary>Forgets every held end: they were promises of a consumer that is gone.</summary>
    public void Clear() => ends.Clear();

    /// <summary>Removes and returns each held end whose partition has been read up to it.</summary>
    /// <param name="positionOf">How far a partition has been read: its next offset to read.</param>
    public IReadOnlyList<WireReadOutcome.PartitionEnd> Released(Func<WirePartition, long> positionOf)
    {
        if (ends.Count == 0)
        {
            return [];
        }

        List<WireReadOutcome.PartitionEnd> released = [];

        foreach (KeyValuePair<WirePartition, long> end in ends.ToArray())
        {
            if (positionOf(end.Key) >= end.Value)
            {
                ends.Remove(end.Key);
                released.Add(new WireReadOutcome.PartitionEnd(end.Key, end.Value));
            }
        }

        return released;
    }
}
