using System.Globalization;

using DataStudio.Kafka.Core;
using DataStudio.Kafka.Core.Index;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Windows;
using DataStudio.Services;

namespace DataStudio.Kafka.Services;

/// <summary>
/// What the search page says about how a search ended and about what it did not cover (D-UI decisions 11 and 13), word for word, in one place:
/// the page draws these sentences and never builds one of its own, and a test walks every stop reason.
/// </summary>
internal static class KafkaSearchText
{
    /// <summary>The button beside a result the host's record index narrowed: the same search, without the index.</summary>
    public const string SearchWholeWindow = "Search the whole window";

    /// <summary>The form's checkbox, shown only where the host registered a record index.</summary>
    public const string IgnoreRecordIndex = "Ignore the host's record index";

    /// <summary>The line on the Settings page: the registered index's type, or <c>none</c>.</summary>
    /// <param name="name">The index's type name, or <see langword="null" /> when none is registered.</param>
    public static string RecordIndexLine(string? name) => "Record index: " + (name ?? "none");

    /// <summary>A strip's label with the number of sentences it holds, for a strip that is longer than it is tall: <c>What this result does not cover (8)</c>.</summary>
    /// <param name="title">The strip's label.</param>
    /// <param name="count">How many sentences it holds.</param>
    public static string CaveatsCount(string title, int count) => string.Create(CultureInfo.InvariantCulture, $"{title} ({count})");

    /// <summary>The label of the strip of what the result on screen does not cover.</summary>
    public const string CaveatsTitle = "What this result does not cover";

    /// <summary>The sort menu's order of arrival, the page's default.</summary>
    public const string SortArrival = "Arrival";

    /// <summary>The sort menu's order by the time of the records.</summary>
    public const string SortTime = "Time";

    /// <summary>The sort menu's order by topic, partition and offset.</summary>
    public const string SortPosition = "Topic, partition, offset";

    /// <summary>The sort menu's accessible name.</summary>
    public const string SortMenuLabel = "Sort the matches";

    /// <summary>The note under the order the matches are in now, in the sort menu.</summary>
    public const string SortCurrent = "Current order";

    /// <summary>The sort menu's button: the order the matches are in now.</summary>
    /// <param name="order">The order's name, as the menu says it.</param>
    public static string SortButton(string order) => "Sort: " + order;

    /// <summary>The label before the scope's one line.</summary>
    public const string ScopeLabel = "Scope";

    /// <summary>The line that says a search started, for a screen reader: the status element holds it while the run reads.</summary>
    public const string StartedLine = "Search started.";

    /// <summary>The quiet note in the bar's status zone, beside the status element, while the scope or the search text no longer says what the result on screen was read with: it appears and goes with the visitor's own typing, so it is never in the result zone, where it would move every row.</summary>
    public const string PendingChange = "Result of the earlier search";

    /// <summary>The accessible name of the hint beside the isolation option: the note says what including uncommitted records means.</summary>
    public const string UncommittedHintLabel = "About including uncommitted records";

    /// <summary>The scope's summary when no topic is selected.</summary>
    public const string NoTopicSelected = "No topic selected";

    /// <summary>The scope's summary names a relative window: <c>last 24 h</c>.</summary>
    /// <param name="label">The preset's own label, as its button says it.</param>
    public static string RelativeWindow(string label) => "last " + label;

    /// <summary>
    /// The topics as one line, for the scope's line and the topic chooser's summary: the first three by name, sorted as the topic list is, then "and N more", or
    /// <see cref="NoTopicSelected" />.
    /// </summary>
    /// <param name="topics">The selected topics.</param>
    public static string TopicsLine(IReadOnlyList<string> topics)
    {
        ArgumentNullException.ThrowIfNull(topics);

        if (topics.Count == 0)
        {
            return NoTopicSelected;
        }

        string named = string.Join(", ", topics.Order(StringComparer.Ordinal).Take(3));
        return topics.Count > 3 ? string.Create(CultureInfo.InvariantCulture, $"{named} and {topics.Count - 3} more") : named;
    }

    /// <summary>
    /// The one line a folded scope says: the topics (the first three by name, then "and N more"), the window and the options that are on, joined by
    /// <c> · </c>. The isolation is always said, whichever way it is set, because it changes what a "no match" covers.
    /// </summary>
    /// <param name="topics">The selected topics; they are listed sorted by name, as the topic list is.</param>
    /// <param name="window">The window as the page words it, or <see langword="null" /> while it is not a valid one.</param>
    /// <param name="includeUncommitted">Whether uncommitted records are included.</param>
    /// <param name="ignoreIndex">Whether the host's record index is ignored.</param>
    public static string ScopeSummary(IReadOnlyList<string> topics, string? window, bool includeUncommitted, bool ignoreIndex)
    {
        ArgumentNullException.ThrowIfNull(topics);

        List<string> parts = [TopicsLine(topics)];

        if (window is not null)
        {
            parts.Add(window);
        }

        parts.Add(includeUncommitted ? "including uncommitted records" : "committed records only");

        if (ignoreIndex)
        {
            parts.Add("record index ignored");
        }

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// The allowance line of the bar: the process's allowance, or - when a profile gave this cluster a lower one of its own - that one, naming the profile
    /// (D-M5 decision 4.5). Search, the live tail and Related records word it the same way.
    /// </summary>
    /// <param name="allowance">The allowance, or <see langword="null" /> before it is read.</param>
    public static string AllowanceLine(KafkaAllowance? allowance) => allowance switch
    {
        null => "Hourly allowance left: —",
        { ClusterProfile: { } profile } own => KafkaText.ClusterAllowance(own.Left, own.PerHour, profile),
        { } process => "Hourly allowance left: " + KafkaDisplay.Bytes(process.Left),
    };

    /// <summary>What a plan says it will read, before the run: the engine's basis, then the offsets, bytes and partitions.</summary>
    /// <param name="estimate">The plan's estimate.</param>
    public static string EstimateText(KafkaScanEstimate estimate)
    {
        ArgumentNullException.ThrowIfNull(estimate);

        string bytes = estimate.Bytes is { } size ? ", about " + KafkaDisplay.Bytes(size) : string.Empty;

        return $"{estimate.Basis} About {KafkaDisplay.Count(estimate.Offsets, "offset")}{bytes} in {KafkaDisplay.Count(estimate.Partitions, "partition")}.";
    }

    /// <summary>The stop reasons after which "Continue" reads on from the cursor.</summary>
    public static bool CanContinue(KafkaScanStopReason reason) => reason is
        KafkaScanStopReason.MatchLimit
        or KafkaScanStopReason.ByteBudget
        or KafkaScanStopReason.RecordBudget
        or KafkaScanStopReason.Deadline
        or KafkaScanStopReason.Cancelled
        or KafkaScanStopReason.OwnerBudget;

    /// <summary>The result banner: the one sentence that says why the search stopped.</summary>
    /// <param name="result">The finished scan.</param>
    /// <param name="limits">The limits it ran under.</param>
    public static string Stop(KafkaScanResult result, KafkaScanLimits limits)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(limits);

        return result.StopReason switch
        {
            // A scan the host's record index narrowed (AGENTS.md D48) read the ranges it named, not the window: neither sentence may say otherwise.
            KafkaScanStopReason.Completed when result.Index is { IsNarrowed: true } index && result.Matches > 0 => string.Create(
                CultureInfo.InvariantCulture,
                $"Read every offset in the ranges the host's record index named ({KafkaEngineText.IndexOffsets(index.OffsetsRead)}): {KafkaDisplay.Count(result.Records, "record")}, {KafkaDisplay.Bytes(result.Bytes)}, {KafkaDisplay.Count(result.Matches, "match", "matches")}. The rest of the window was not read."),
            KafkaScanStopReason.Completed when result.Index is { IsNarrowed: true } index => index.NoMatch(result.Records),
            KafkaScanStopReason.Completed when result.Matches > 0 => string.Create(
                CultureInfo.InvariantCulture,
                $"Read every offset in the window: {KafkaDisplay.Count(result.Records, "record")}, {KafkaDisplay.Bytes(result.Bytes)}, {KafkaDisplay.Count(result.Matches, "match", "matches")}."),
            KafkaScanStopReason.Completed => string.Create(
                CultureInfo.InvariantCulture,
                $"No match in the {KafkaDisplay.Count(result.Records, "record")} read from {KafkaDisplay.Count(result.Partitions.Count, "partition")}."),
            KafkaScanStopReason.MatchLimit => string.Create(
                CultureInfo.InvariantCulture,
                $"Stopped at {KafkaDisplay.Count(limits.MaxMatches, "match", "matches")}, the most a search keeps here. Continue reads on from where it stopped."),
            KafkaScanStopReason.ByteBudget =>
                $"Stopped after reading {KafkaDisplay.Bytes(result.Bytes)}, this search's budget. Continue reads on from where it stopped.",
            KafkaScanStopReason.RecordBudget => string.Create(
                CultureInfo.InvariantCulture,
                $"Stopped after {KafkaDisplay.Count(result.Records, "record")}, this search's budget. Continue reads on from where it stopped."),
            KafkaScanStopReason.OwnerBudget =>
                $"Stopped: you have read {KafkaText.Allowance(result.SpentBudget)}. Continue reads on from where it stopped, once the allowance frees up.",
            KafkaScanStopReason.Deadline =>
                $"Stopped after {WindowNote.Span(limits.MaxScanDuration)}, the longest a search runs. Continue reads on from where it stopped.",
            KafkaScanStopReason.Cancelled => "Stopped by you. Continue reads on from where it stopped.",
            KafkaScanStopReason.Shutdown => "Stopped: the application is shutting down.",
            KafkaScanStopReason.NotAuthorized => "Nothing was read: every partition refused READ.",
            KafkaScanStopReason.Unavailable => "Stopped: the cluster stopped answering.",
            KafkaScanStopReason.Failed => "The search failed. The application's log has the reason.",
            _ => "The search stopped.",
        };
    }

    /// <summary>
    /// What <see cref="Stop" />'s sentence already says of the counts, so that the facts line after a run says only what the sentence does not: the records, the
    /// bytes and the matches. Kept beside <see cref="Stop" /> and held to it by a test that walks every stop reason.
    /// </summary>
    /// <param name="result">The finished scan.</param>
    public static KafkaStopCounts StopSays(KafkaScanResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.StopReason switch
        {
            KafkaScanStopReason.Completed when result.Index is { IsNarrowed: true } && result.Matches > 0 => KafkaStopCounts.Records | KafkaStopCounts.Bytes | KafkaStopCounts.Matches,
            KafkaScanStopReason.Completed when result.Index is { IsNarrowed: true } => KafkaStopCounts.Records | KafkaStopCounts.Matches,
            KafkaScanStopReason.Completed when result.Matches > 0 => KafkaStopCounts.Records | KafkaStopCounts.Bytes | KafkaStopCounts.Matches,
            KafkaScanStopReason.Completed => KafkaStopCounts.Records | KafkaStopCounts.Matches,
            KafkaScanStopReason.MatchLimit => KafkaStopCounts.Matches,
            KafkaScanStopReason.ByteBudget => KafkaStopCounts.Bytes,
            KafkaScanStopReason.RecordBudget => KafkaStopCounts.Records,
            KafkaScanStopReason.Deadline => KafkaStopCounts.Elapsed,
            KafkaScanStopReason.NotAuthorized => KafkaStopCounts.Records | KafkaStopCounts.Bytes | KafkaStopCounts.Matches,
            _ => KafkaStopCounts.None,
        };
    }

    /// <summary>
    /// The window repeated in both zones, so a visitor never guesses which zone a time is in: <c>10:00–11:00 Europe/Helsinki · 08:00Z–09:00Z</c>. A window
    /// that spans a day or more, or whose ends fall on different dates in either zone, shows the dates as well - 24 h must not read <c>13:48–13:48</c>.
    /// </summary>
    /// <param name="from">The window's start (UTC).</param>
    /// <param name="to">The window's end (UTC).</param>
    /// <param name="preference">The visitor's time zone.</param>
    public static string WindowLine(DateTimeOffset from, DateTimeOffset to, TimeZoneInfo preference)
    {
        ArgumentNullException.ThrowIfNull(preference);

        CultureInfo c = CultureInfo.InvariantCulture;
        DateTimeOffset localFrom = TimeZoneInfo.ConvertTime(from, preference);
        DateTimeOffset localTo = TimeZoneInfo.ConvertTime(to, preference);
        bool dates = to - from >= TimeSpan.FromDays(1) || localFrom.Date != localTo.Date || from.UtcDateTime.Date != to.UtcDateTime.Date;
        string format = dates ? "yyyy-MM-dd HH:mm" : "HH:mm";

        return $"{localFrom.ToString(format, c)}–{localTo.ToString(format, c)} {ZoneLabel(preference, from)} · {from.UtcDateTime.ToString(format, c)}Z–{to.UtcDateTime.ToString(format, c)}Z";
    }

    /// <summary>
    /// How a time zone is named beside a time (#77): an IANA id with the UTC offset at <paramref name="at" /> (<c>Europe/Helsinki (UTC+02:00)</c>), otherwise the
    /// display name of a Windows zone that has no IANA name (<c>Alberta (UTC-06:00)</c>), otherwise the offset alone (<c>UTC+02:00</c>, or <c>UTC</c> at no offset). Never a Windows id such as <c>FLE Standard Time</c>, which reads as a display name it is not.
    /// </summary>
    /// <param name="zone">The zone.</param>
    /// <param name="at">The time the offset is read at.</param>
    public static string ZoneLabel(TimeZoneInfo zone, DateTimeOffset at) => ZoneLabel(zone, at, StudioTimeZones.CurrentRegion);

    /// <summary>
    /// <see cref="ZoneLabel(TimeZoneInfo, DateTimeOffset)" /> with the region a Windows id is converted for named: a Windows host's <c>FLE Standard Time</c> in Finland
    /// reads <c>Europe/Helsinki (UTC+02:00)</c> (#80), and one that has no IANA id here reads as its display name and offset.
    /// </summary>
    /// <param name="zone">The zone.</param>
    /// <param name="at">The time the offset is read at.</param>
    /// <param name="region">The two-letter region the conversion asks for first, or <see langword="null" />.</param>
    public static string ZoneLabel(TimeZoneInfo zone, DateTimeOffset at, string? region)
    {
        ArgumentNullException.ThrowIfNull(zone);

        string shown = StudioTimeZones.Offset(zone, at);
        string id = StudioTimeZones.IanaId(zone.Id, region);

        if (id.Contains('/', StringComparison.Ordinal))
        {
            return id + " (" + shown + ")";
        }

        // A Windows zone with no IANA name is called what the Preferences list calls it, its display name (zn52); never its id, and the
        // offset alone when it has no other name.
        string name = StudioTimeZones.NameOf(id, zone);

        return StudioTimeZones.IsUnconvertedWindowsId(id) && !string.Equals(name, id, StringComparison.Ordinal) ? name + " (" + shown + ")" : shown;
    }

    /// <summary>The page's line for a local time the zone's clocks skip, naming the zone as <see cref="ZoneLabel(TimeZoneInfo, DateTimeOffset)" /> does, never by a Windows id.</summary>
    /// <param name="shown">The time as the visitor typed it.</param>
    /// <param name="local">The time, kind unspecified.</param>
    /// <param name="zone">The zone it was typed in.</param>
    public static string SkippedLocalTime(string shown, DateTime local, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        // The zone's offset before its clocks skipped this time: the standard offset, read an hour before the gap's start.
        DateTimeOffset at = new DateTimeOffset(DateTime.SpecifyKind(local - zone.BaseUtcOffset, DateTimeKind.Utc)).AddHours(-1);

        return $"{shown} does not exist in {ZoneLabel(zone, at)} (the clocks skip it).";
    }

    /// <summary>
    /// A partition's end state in words, told apart by what was read: a partition the scan stopped inside (a match limit, a budget, a stop) was started and is
    /// <c>stopped before its end</c>; one the scan never reached is <c>not reached</c>. Both are the engine's <see cref="PartitionEndState.NotReached" />.
    /// </summary>
    /// <param name="state">How it ended.</param>
    /// <param name="recordsRead">The records the scan read from it.</param>
    public static string State(PartitionEndState state, long recordsRead) =>
        state == PartitionEndState.NotReached && recordsRead > 0 ? "stopped before its end" : State(state);

    /// <summary>
    /// A partition's end state in a search the host's record index narrowed (AGENTS.md D48): the range is the one the index named, not the window's, and a
    /// partition it named nothing in was not read at all. A search the index did not narrow reads as always.
    /// </summary>
    /// <param name="state">How it ended.</param>
    /// <param name="recordsRead">The records the scan read from it.</param>
    /// <param name="topic">The partition's topic.</param>
    /// <param name="partition">The partition.</param>
    /// <param name="narrowing">What the index did to the plan, or <see langword="null" /> when it was not asked.</param>
    public static string State(PartitionEndState state, long recordsRead, string topic, int partition, KafkaIndexNarrowing? narrowing)
    {
        if (narrowing is not { IsNarrowed: true })
        {
            return State(state, recordsRead);
        }

        return state switch
        {
            PartitionEndState.EndOfWindow => "read to the end of the range the record index named",
            PartitionEndState.Empty when !narrowing.Ranges.Any(x => x.Partition == partition && string.Equals(x.Topic, topic, StringComparison.Ordinal)) =>
                "not read: the record index named nothing here",
            _ => State(state, recordsRead),
        };
    }

    /// <summary>A partition's end state in words, for the progress table and the caveats.</summary>
    /// <param name="state">How it ended.</param>
    public static string State(PartitionEndState state) => state switch
    {
        PartitionEndState.EndOfWindow => "read to the window's end",
        PartitionEndState.EndOfLog => "the log ended first",
        PartitionEndState.StoppedAtLso => "stopped at the last stable offset",
        PartitionEndState.Empty => "nothing to read",
        PartitionEndState.NotAuthorized => "READ refused",
        PartitionEndState.OffsetGap => "offsets were deleted",
        PartitionEndState.Stalled => "made no progress",
        PartitionEndState.NotReached => "not reached",
        PartitionEndState.Unreadable => "could not be read",
        _ => state.ToString(),
    };

    /// <summary>
    /// "What this result does not cover" (D-UI decision 13): every sentence that could make a negative untrue. The result's own sentences come first, the
    /// window's notes (which the plan said already) last.
    /// Empty only when nothing was left out - and a "no match" is never drawn without this list beside it.
    /// </summary>
    /// <param name="result">The finished scan.</param>
    /// <param name="leaveOutMissingTopics">Leaves out the sentences that only say a topic does not exist, for a page that draws one "Not found" line per topic (#77).</param>
    public static IReadOnlyList<string> Caveats(KafkaScanResult result, bool leaveOutMissingTopics = false) => CaveatsOf(result, leaveOutMissingTopics).Sentences;

    /// <summary>
    /// The same sentences as <see cref="Caveats" />, in the same order, with how many of them say that something inside what was asked was not read or could not be judged
    /// (UX3-KAFKA-ROWS 2/4): the strip keeps its warning tone only when there is one.
    /// </summary>
    /// <param name="result">The finished scan.</param>
    /// <param name="leaveOutMissingTopics">Leaves out the sentences that only say a topic does not exist.</param>
    internal static KafkaCaveatList CaveatsOf(KafkaScanResult result, bool leaveOutMissingTopics = false)
    {
        ArgumentNullException.ThrowIfNull(result);

        CultureInfo c = CultureInfo.InvariantCulture;
        KafkaCaveatBuilder caveats = new();

        // What a pruned search did not read: a "no match" is only about the partitions the key maps to (D-PAYLOAD decision 7.6).
        foreach (string sentence in result.PruningSentences)
        {
            caveats.Add(KafkaCaveatKind.PrunedPartitions, sentence);
        }

        // What a search narrowed by the host's record index did not read, beside its matches and its negatives alike (AGENTS.md D48).
        if (result.Index?.Caveat is { } narrowed)
        {
            caveats.Add(KafkaCaveatKind.RecordIndex, narrowed);
        }

        // What was not read comes first, so that the strip's first lines are the decisive ones (a strip of three lines scrolls): the partitions that were not read to their end,
        // what retention removed, and what was refused. Then the per-record counts, then the group's refusals and the window's own notes.
        foreach (KafkaPartitionResult partition in result.Partitions.Where(static x =>
                     x.State is PartitionEndState.NotAuthorized or PartitionEndState.OffsetGap or PartitionEndState.Stalled or PartitionEndState.NotReached or PartitionEndState.Unreadable))
        {
            caveats.Add(KafkaCaveatKind.PartitionNotRead, $"{partition.Topic}/{partition.Partition}: {State(partition.State, partition.Records)}");
        }

        foreach (KafkaScanGap gap in result.Gaps)
        {
            caveats.Add(KafkaCaveatKind.RetentionGap, string.Create(c, $"{KafkaDisplay.Count(gap.Lost, "offset")} of {gap.Topic}/{gap.Partition} ({gap.FromOffset}–{gap.ToOffset}) {KafkaDisplay.Agree(gap.Lost, "was", "were")} removed by retention while the search read them."));
        }

        foreach (KafkaTopicRefusal refusal in result.TopicRefusals.Where(refusal => !(leaveOutMissingTopics && refusal.Missing)))
        {
            caveats.Add(KafkaCaveatKind.TopicRefusal, refusal.Text);
        }

        foreach (string sentence in result.UndecidableSentences)
        {
            caveats.Add(KafkaCaveatKind.Undecidable, sentence);
        }

        if (result.OutsideWindow > 0)
        {
            caveats.Add(KafkaCaveatKind.OutsideWindow, string.Create(c, $"{KafkaDisplay.Count(result.OutsideWindow, "record")} {KafkaDisplay.Agree(result.OutsideWindow, "was", "were")} read past the window's edges and left out by their own timestamp."));
        }

        if (result.NoTimestamp > 0)
        {
            caveats.Add(KafkaCaveatKind.NoTimestamp, string.Create(c, $"{KafkaDisplay.Count(result.NoTimestamp, "record")} had no timestamp and {KafkaDisplay.Agree(result.NoTimestamp, "was", "were")} left out."));
        }

        if (result.GroupRefusals > 0)
        {
            caveats.Add(KafkaCaveatKind.GroupRefusal, string.Create(c, $"{KafkaDisplay.Count(result.GroupRefusals, "consumer")} could not use {KafkaDisplay.Agree(result.GroupRefusals, "its", "their")} group (expected without a group ACL; nothing was affected)."));
        }

        // The window's own notes come last: they repeat what the plan said before the run, and a strip that scrolls shows the sentences that are about this run first.
        foreach (WindowNote note in result.Notes.Where(note => !(leaveOutMissingTopics && IsMissingTopicNote(note))))
        {
            caveats.Add(KafkaCaveatTone.KindOf(note), note.Text);
        }

        return caveats.Build();
    }

    /// <summary>
    /// Whether a window note only repeats that a topic does not exist: the configuration of a missing topic cannot be read, and its note starts with the
    /// same "Not found" sentence as the topic's refusal. A page that draws one "Not found" line per missing topic leaves these out (#77).
    /// </summary>
    /// <param name="note">The note.</param>
    public static bool IsMissingTopicNote(WindowNote note) =>
        note is WindowNote.ConfigNotReadable { Error: DataStudio.Kafka.Core.Wire.WireError.NotFound };
}

/// <summary>The counts a stop sentence says: see <see cref="KafkaSearchText.StopSays" />.</summary>
[Flags]
internal enum KafkaStopCounts
{
    /// <summary>The sentence says none of them.</summary>
    None = 0,

    /// <summary>The number of records read.</summary>
    Records = 1,

    /// <summary>The number of bytes read.</summary>
    Bytes = 2,

    /// <summary>The number of matches, or that there is none.</summary>
    Matches = 4,

    /// <summary>How long it ran.</summary>
    Elapsed = 8,
}
