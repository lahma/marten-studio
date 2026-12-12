using System.Globalization;

using DataStudio.Kafka.Core;
using DataStudio.Kafka.Core.Decoding;
using DataStudio.Kafka.Core.Scanning;

namespace DataStudio.Kafka.Services;

/// <summary>
/// What the live tail page says about how a tail runs, pauses and ends, and about what it did not cover (D-M5 decision 3.7), word for word, in one place:
/// the page draws these sentences and never builds one of its own, and a test walks every stop reason.
/// </summary>
internal static class KafkaTailText
{
    /// <summary>The most partitions the "behind" chips name before the rest are counted.</summary>
    public const int MaxBehindChips = 8;

    /// <summary>The line that says a tail started, for a screen reader.</summary>
    public const string StartedLine = "Live tail started.";

    /// <summary>The line that says a paused tail reads again, for a screen reader: the status element holds it while the next segment reads (a start says <see cref="StartedLine" />).</summary>
    public const string ResumedLine = "Live tail resumed.";

    /// <summary>The line that says a paused tail jumped to now and reads again from the end, for a screen reader: the records produced while it was paused were skipped.</summary>
    public const string JumpedToNowLine = "Live tail jumped to now.";

    /// <summary>The quiet note in the bar's status zone, beside the status element, while the topics or the search text no longer say what the rows on screen were read with: never in the result zone, where it would move every row.</summary>
    public const string PendingChange = "Rows of the earlier tail";

    /// <summary>What the search syntax's help says before its fields: a tail takes the text Search takes.</summary>
    public const string SyntaxLead = "A tail takes the same text as Search.";

    /// <summary>The label of the strip of what the tail on screen does not cover.</summary>
    public const string CaveatsTitle = "What this tail does not cover";

    /// <summary>The label of the strip that holds what the plan says before the tail starts, or while a refused start leaves the tail on screen as it was.</summary>
    public const string PlanNotesHeading = "Before you start";

    /// <summary>A reading time: <c>3:05</c>, or <c>1:02:03</c> from the hour.</summary>
    /// <param name="span">The time.</param>
    public static string Elapsed(TimeSpan span) =>
        span.TotalHours >= 1
            ? ((int) span.TotalHours).ToString(CultureInfo.InvariantCulture) + span.ToString(@"\:mm\:ss", CultureInfo.InvariantCulture)
            : span.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    /// <summary>
    /// Why a segment that ended without the tail ending ended, or <see langword="null" /> when the tail is over (the visitor stopped it, or it cannot go
    /// on). <c>Unavailable</c> is a pause too: the cursor is exact, so Resume goes on from it once the cluster answers.
    /// </summary>
    /// <param name="reason">The segment's stop reason.</param>
    /// <param name="requested">Why the page asked the segment to pause, when it did: the visitor, or the tab being hidden.</param>
    public static KafkaTailPause? PauseOf(KafkaScanStopReason reason, KafkaTailPause? requested) => reason switch
    {
        KafkaScanStopReason.Paused => requested ?? KafkaTailPause.You,
        KafkaScanStopReason.Deadline => KafkaTailPause.Time,
        KafkaScanStopReason.ByteBudget => KafkaTailPause.Bytes,
        KafkaScanStopReason.RecordBudget => KafkaTailPause.Records,
        KafkaScanStopReason.OwnerBudget => KafkaTailPause.Allowance,
        KafkaScanStopReason.Unavailable => KafkaTailPause.Unavailable,
        _ => null,
    };

    /// <summary>The reason in the line <c>Paused: …</c>.</summary>
    /// <param name="pause">Why the segment paused.</param>
    /// <param name="limits">The limits the segment ran under.</param>
    /// <param name="spent">For <see cref="KafkaTailPause.Allowance" />: the allowance that ran out, the process's or the cluster's own.</param>
    public static string PausedBecause(KafkaTailPause pause, KafkaScanLimits limits, KafkaSpentBudget? spent)
    {
        ArgumentNullException.ThrowIfNull(limits);

        return pause switch
        {
            KafkaTailPause.You => "you paused it",
            KafkaTailPause.TabHidden => "the tab was hidden; it resumes when you come back",
            KafkaTailPause.Time => "it read for " + KafkaText.SpanText(limits.TailPauseAfter),
            KafkaTailPause.Bytes => $"it read {KafkaDisplay.Bytes(limits.MaxBytesPerScan)} in one stretch",
            KafkaTailPause.Records => $"it read {KafkaDisplay.Count(limits.MaxRecordsPerScan, "record")} in one stretch",
            KafkaTailPause.Allowance => KafkaText.Allowance(spent) + " is spent",
            KafkaTailPause.Unavailable => "the cluster stopped answering",
            KafkaTailPause.ConnectionLost => "the connection to this page was lost",
            _ => pause.ToString(),
        };
    }

    /// <summary>The line of a paused tail.</summary>
    /// <param name="pause">Why the segment paused.</param>
    /// <param name="limits">The limits the segment ran under.</param>
    /// <param name="spent">The allowance that ran out, for <see cref="KafkaTailPause.Allowance" />.</param>
    /// <param name="shown">How many records the page shows.</param>
    public static string PausedLine(KafkaTailPause pause, KafkaScanLimits limits, KafkaSpentBudget? spent, int shown) =>
        $"Paused: {PausedBecause(pause, limits, spent)}. {KafkaDisplay.Count(shown, "record")} shown.";

    /// <summary>The line of a tail that is over: the records stay and Start begins a new one.</summary>
    /// <param name="reason">The stop reason.</param>
    public static string Ended(KafkaScanStopReason reason) => reason switch
    {
        KafkaScanStopReason.Cancelled => "Stopped by you.",
        KafkaScanStopReason.Shutdown => "Stopped: the application is shutting down.",
        KafkaScanStopReason.NotAuthorized => "Nothing was read: every partition refused READ.",
        KafkaScanStopReason.Failed => KafkaText.TailFailed,
        _ => "The live tail stopped.",
    };

    /// <summary>The sentence for a start the engine or the gate refused; a tail's busy owner is told what holds the place.</summary>
    /// <param name="refusal">Why.</param>
    /// <param name="spent">The allowance that has no bytes left, when the refusal is <c>OwnerBudgetSpent</c>.</param>
    public static string Refusal(KafkaScanRefusal refusal, KafkaSpentBudget? spent) => refusal switch
    {
        KafkaScanRefusal.OwnerBusy => "Another search or live tail of yours is running, in this tab or another. Stop it, or wait for it to finish.",
        KafkaScanRefusal.ProcessBusy => "Two searches or live tails are already running in this application. Try again when one has finished.",
        _ => KafkaText.Refusal(refusal, spent),
    };

    /// <summary>The live line: what the tail follows and what it has read.</summary>
    /// <param name="topics">The topics.</param>
    /// <param name="fromEnd">Whether the running segment started at the end of each partition, and not at a cursor.</param>
    /// <param name="records">Records read.</param>
    /// <param name="bytes">Bytes read.</param>
    /// <param name="matches">Matches found.</param>
    /// <param name="elapsed">Time spent reading.</param>
    /// <param name="pausesAfter">How long a segment reads before it pauses itself.</param>
    public static string Running(IReadOnlyList<string> topics, bool fromEnd, long records, long bytes, long matches, TimeSpan elapsed, TimeSpan pausesAfter) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"Live: reading {string.Join(", ", topics)} {(fromEnd ? "from the end" : "on from where it paused")} · {KafkaDisplay.Count(records, "record")}, {KafkaDisplay.Bytes(bytes)} read · {KafkaDisplay.Count(matches, "match", "matches")} · {Elapsed(elapsed)}, pauses itself after {KafkaText.SpanText(pausesAfter)}");

    /// <summary>The chip of the partitions that have reported their end and wait for the next record.</summary>
    /// <param name="partitions">How many.</param>
    public static string LiveChip(int partitions) => string.Create(CultureInfo.InvariantCulture, $"{partitions} live");

    /// <summary>The chip of a partition that is still reading what was produced before.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="partition">The partition.</param>
    public static string BehindChip(string topic, int partition) => string.Create(CultureInfo.InvariantCulture, $"{topic}/{partition} behind");

    /// <summary>The chip for the partitions past <see cref="MaxBehindChips" />.</summary>
    /// <param name="partitions">How many were left out.</param>
    public static string MoreBehind(int partitions) => string.Create(CultureInfo.InvariantCulture, $"and {partitions} more behind");

    /// <summary>The line for matches that arrived and were evicted before the page showed them.</summary>
    /// <param name="skipped">How many.</param>
    /// <param name="capacity">What the ring keeps.</param>
    public static string Faster(long skipped, int capacity) =>
        $"{KafkaDisplay.Count(skipped, "match", "matches")} arrived faster than they could be shown; the newest {KafkaDisplay.Number(capacity)} are kept.";

    /// <summary>The line after a jump to now.</summary>
    /// <param name="offsets">The offsets the jump skipped.</param>
    public static string Jumped(long offsets) => $"Skipped {KafkaDisplay.Count(offsets, "offset")} produced while paused.";

    /// <summary>The caveat for records lost to retention while the tail was not reading.</summary>
    /// <param name="gap">The gap.</param>
    public static string GapSentence(KafkaScanGap gap)
    {
        ArgumentNullException.ThrowIfNull(gap);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{KafkaDisplay.Count(gap.Lost, "offset")} of {gap.Topic}/{gap.Partition} ({gap.FromOffset}–{gap.ToOffset}) {KafkaDisplay.Agree(gap.Lost, "was", "were")} removed by retention before the tail could read them.");
    }

    /// <summary>
    /// "What this tail does not cover": every sentence that could make the records shown look more complete than they are, over the whole session. Empty
    /// only when nothing was left out.
    /// </summary>
    /// <param name="session">The tail session.</param>
    public static IReadOnlyList<string> Caveats(KafkaTailSession session) => CaveatsOf(session).Sentences;

    /// <summary>
    /// The same sentences as <see cref="Caveats" />, in the same order, with how many of them say that something inside what was asked was not read or could not be judged
    /// (UX3-KAFKA-ROWS 2/4): the strip keeps its warning tone only when there is one.
    /// </summary>
    /// <param name="session">The tail session.</param>
    internal static KafkaCaveatList CaveatsOf(KafkaTailSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return Compose(
            session.Gaps,
            session.TopicRefusals,
            session.Jumps,
            session.JumpedOffsets,
            session.UndecidableByReason,
            session.NoTimestamp,
            session.Notes.Select(session.NoteKind),
            session.Notes);
    }

    /// <summary>The sentences of a tail's caveats over what a session holds, so that the kind of each is testable without a session.</summary>
    /// <param name="gaps">Records lost to retention.</param>
    /// <param name="topicRefusals">The topics a segment could not read.</param>
    /// <param name="jumps">How many times the visitor jumped to now.</param>
    /// <param name="jumpedOffsets">The offsets those jumps skipped.</param>
    /// <param name="undecidable">Records the tail could not decide, by reason.</param>
    /// <param name="noTimestamp">Records with no timestamp.</param>
    /// <param name="noteKinds">What each of <paramref name="notes" /> says, in the same order.</param>
    /// <param name="notes">The plan's and the segments' window notes.</param>
    internal static KafkaCaveatList Compose(
        IEnumerable<KafkaScanGap> gaps,
        IEnumerable<string> topicRefusals,
        int jumps,
        long jumpedOffsets,
        IReadOnlyDictionary<KafkaUnknownReason, long> undecidable,
        long noTimestamp,
        IEnumerable<KafkaCaveatKind> noteKinds,
        IEnumerable<string> notes)
    {
        CultureInfo c = CultureInfo.InvariantCulture;
        KafkaCaveatBuilder caveats = new();

        // What was not read comes first, so that the strip's first lines are the decisive ones (a strip of three lines scrolls): what retention removed, what was refused and what
        // jumping to now skipped. Then the per-record counts, then the plan's own notes.
        foreach (KafkaScanGap gap in gaps)
        {
            caveats.Add(KafkaCaveatKind.RetentionGap, GapSentence(gap));
        }

        foreach (string refusal in topicRefusals)
        {
            caveats.Add(KafkaCaveatKind.TopicRefusal, refusal);
        }

        if (jumps > 0)
        {
            caveats.Add(KafkaCaveatKind.SkippedByJump, string.Create(c, $"{KafkaDisplay.Count(jumpedOffsets, "offset")} produced while the tail was paused {KafkaDisplay.Agree(jumpedOffsets, "was", "were")} skipped by jumping to now."));
        }

        foreach (KeyValuePair<KafkaUnknownReason, long> pair in undecidable.Where(static x => x.Value > 0))
        {
            caveats.Add(KafkaCaveatKind.Undecidable, KafkaEngineText.UndecidableRecords(pair.Value, pair.Key));
        }

        if (noTimestamp > 0)
        {
            // A tail has no window to judge a record against: it judges these all the same, so nothing was left out and the sentence is a note.
            caveats.Add(KafkaCaveatKind.NoTimestampJudged, string.Create(c, $"{KafkaDisplay.Count(noTimestamp, "record")} had no timestamp; a tail judges {KafkaDisplay.Agree(noTimestamp, "it", "them")} all the same."));
        }

        foreach ((KafkaCaveatKind kind, string note) in noteKinds.Zip(notes))
        {
            caveats.Add(kind, note);
        }

        return caveats.Build();
    }
}
