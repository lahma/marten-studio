using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// Finds which partition a Dekaf consumer failure is about. An exception the enumerator throws carries the partition only in its message (<c>No committed offset for orders-3 and
/// auto.offset.reset is 'none'</c>, <c>Fetch failed for orders-3: TopicAuthorizationFailed</c>, SPIKE-310 Q2), so the name is looked for against the partitions the reader assigned, as
/// <c>{topic}-{partition}</c> at a token boundary, and the longest topic name wins (a topic <c>a-1</c> with partition 0 and a topic <c>a</c> with partition 1 both appear in <c>a-1-0</c>, and the longer one is the one named).
/// </summary>
internal static class DekafPartitionNames
{
    /// <summary>The assigned partition the message names, or <see langword="null" /> when it names none, or more than one that cannot be told apart.</summary>
    /// <param name="message">The exception's message.</param>
    /// <param name="assigned">The partitions the reader has assigned.</param>
    public static WirePartition? Find(string? message, IEnumerable<WirePartition> assigned)
    {
        if (string.IsNullOrEmpty(message))
        {
            return null;
        }

        List<WirePartition> found = [];

        foreach (WirePartition partition in assigned.Distinct())
        {
            if (Names(message, partition))
            {
                found.Add(partition);
            }
        }

        if (found.Count == 0)
        {
            return null;
        }

        int longest = found.Max(static x => x.Topic.Length);
        List<WirePartition> best = [.. found.Where(x => x.Topic.Length == longest)];

        return best.Count == 1 ? best[0] : null;
    }

    private static bool Names(string message, WirePartition partition)
    {
        string text = partition.Topic + "-" + partition.Partition.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int from = 0;

        while (from <= message.Length - text.Length)
        {
            int at = message.IndexOf(text, from, StringComparison.Ordinal);

            if (at < 0)
            {
                return false;
            }

            bool startsToken = at == 0 || !IsTopicCharacter(message[at - 1]);
            int end = at + text.Length;
            bool endsToken = end == message.Length || !char.IsAsciiDigit(message[end]);

            if (startsToken && endsToken)
            {
                return true;
            }

            from = at + 1;
        }

        return false;
    }

    private static bool IsTopicCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-';
}
