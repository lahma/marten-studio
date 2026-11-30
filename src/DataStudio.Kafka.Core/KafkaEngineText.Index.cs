using System.Globalization;

namespace DataStudio.Kafka.Core;

internal static partial class KafkaEngineText
{
    /// <summary>The note beside a plan whose hints named nothing the plan reads.</summary>
    public const string IndexPointedNowhere = "The host's record index pointed nowhere in this window; the whole window is read.";

    /// <summary>The note beside a plan whose index did not answer.</summary>
    public const string IndexDidNotAnswer = "The host's record index did not answer; the whole window is read.";

    /// <summary>The note beside a plan the index narrowed.</summary>
    /// <param name="ranges">How many ranges the plan reads.</param>
    /// <param name="offsetsRead">The offsets the narrowed plan reads.</param>
    /// <param name="offsetsInWindow">The offsets the plan would have read without the index.</param>
    public static string IndexNarrowed(int ranges, long offsetsRead, long offsetsInWindow) => string.Create(
        CultureInfo.InvariantCulture,
        $"The host's record index narrowed this search to {ranges:N0} {(ranges == 1 ? "range" : "ranges")} ({offsetsRead:N0} of {offsetsInWindow:N0} offsets of the window).");

    /// <summary>The sentence beside a narrowed result's matches: what the search did not look for. <see cref="IndexHintsNotUsed" /> follows it when hints were left unused.</summary>
    /// <param name="offsetsRead">The offsets the narrowed plan reads.</param>
    /// <param name="offsetsInWindow">The offsets the plan would have read without the index.</param>
    public static string IndexCaveat(long offsetsRead, long offsetsInWindow) => string.Create(
        CultureInfo.InvariantCulture,
        $"Read only where the host's record index pointed ({offsetsRead:N0} of {offsetsInWindow:N0} offsets); other matches in the window were not looked for.");

    /// <summary>What follows the caveat when the index named more hints than the engine uses.</summary>
    /// <param name="hints">How many hints were left unused.</param>
    public static string IndexHintsNotUsed(int hints) => string.Create(
        CultureInfo.InvariantCulture,
        $" {hints:N0} further {(hints == 1 ? "hint was" : "hints were")} not used.");

    /// <summary>The sentence of a narrowed run with no match: a negative is said only of what this run read.</summary>
    /// <param name="records">The records this run read.</param>
    /// <param name="ranges">How many ranges the plan reads.</param>
    public static string IndexNoMatch(long records, int ranges) => string.Create(
        CultureInfo.InvariantCulture,
        $"No match in the {records:N0} {(records == 1 ? "record" : "records")} read from the {ranges:N0} {(ranges == 1 ? "range" : "ranges")} the host's record index named. The rest of the window was not read.");

    /// <summary>What the audit message adds when the index narrowed a plan.</summary>
    /// <param name="ranges">How many ranges the plan reads.</param>
    /// <param name="topics">The topics the ranges belong to, each once.</param>
    /// <param name="offsetsRead">The offsets the narrowed plan reads.</param>
    public static string IndexAuditSuffix(int ranges, IReadOnlyList<string> topics, long offsetsRead)
    {
        string named = topics.Count switch
        {
            1 => topics[0],
            _ => string.Join(", ", topics.Take(topics.Count - 1)) + " and " + topics[^1],
        };

        return string.Create(
            CultureInfo.InvariantCulture,
            $"; narrowed by the host's record index to {ranges:N0} {(ranges == 1 ? "range" : "ranges")} of {named} ({IndexOffsets(offsetsRead)})");
    }

    /// <summary>A count of offsets as a sentence writes it: <c>1 offset</c>, <c>60 offsets</c>.</summary>
    /// <param name="count">The count.</param>
    public static string IndexOffsets(long count) => string.Create(CultureInfo.InvariantCulture, $"{count:N0} {(count == 1 ? "offset" : "offsets")}");
}
