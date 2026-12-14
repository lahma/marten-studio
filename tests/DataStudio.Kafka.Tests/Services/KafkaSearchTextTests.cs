using DataStudio.Kafka.Core.Index;
using DataStudio.Kafka.Core.Decoding;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Services;

namespace DataStudio.Kafka.Tests.Services;

/// <summary>The sentences the search page builds around a count and a window (UI-VERIFY wording): one helper says a count, and no sentence says "1 records".</summary>
public class KafkaSearchTextTests
{
    private static KafkaScanResult Result(
        KafkaScanStopReason reason = KafkaScanStopReason.Completed,
        long records = 0,
        long matches = 0,
        long outside = 0,
        long noTimestamp = 0,
        int groupRefusals = 0,
        int partitions = 1,
        IReadOnlyList<KafkaScanGap>? gaps = null) =>
        new(
            Guid.Empty,
            reason,
            TimeSpan.FromSeconds(1),
            [.. Enumerable.Range(0, partitions).Select(i => new KafkaPartitionResult("orders", i, 0, 1, 1, PartitionEndState.EndOfWindow, 0, 0, 0, 0, 0))],
            records,
            2_048,
            matches,
            0,
            outside,
            noTimestamp,
            groupRefusals,
            new Dictionary<KafkaUnknownReason, long>(),
            gaps ?? [],
            [],
            [],
            new KafkaScanCursor([]),
            new DecodeCounters(),
            new DecodeCounters());

    [Theory]
    [InlineData(0, "0 matches")]
    [InlineData(1, "1 match")]
    [InlineData(2, "2 matches")]
    [InlineData(1_200, "1,200 matches")]
    public void A_count_says_its_noun_in_the_right_number(long value, string expected)
    {
        KafkaDisplay.Count(value, "match", "matches").Should().Be(expected);
    }

    [Fact]
    public void A_noun_without_a_plural_takes_an_s()
    {
        KafkaDisplay.Count(1, "record").Should().Be("1 record");
        KafkaDisplay.Count(3, "record").Should().Be("3 records");
        KafkaDisplay.Agree(1, "was", "were").Should().Be("was");
        KafkaDisplay.Agree(0, "was", "were").Should().Be("were");
    }

    [Fact]
    public void The_stop_sentences_use_singular_forms()
    {
        KafkaScanLimits limits = new() { MaxMatches = 1 };

        KafkaSearchText.Stop(Result(records: 1, matches: 0), limits).Should().Be("No match in the 1 record read from 1 partition.");
        KafkaSearchText.Stop(Result(records: 1, matches: 1), limits).Should().Be("Read every offset in the window: 1 record, 2 KiB, 1 match.");
        KafkaSearchText.Stop(Result(KafkaScanStopReason.MatchLimit), limits).Should().StartWith("Stopped at 1 match, the most a search keeps");
        KafkaSearchText.Stop(Result(KafkaScanStopReason.RecordBudget, records: 1), limits).Should().StartWith("Stopped after 1 record, this search's budget");
        KafkaSearchText.Stop(Result(records: 2, matches: 2, partitions: 3), limits).Should().Be("Read every offset in the window: 2 records, 2 KiB, 2 matches.");
        KafkaSearchText.Stop(Result(records: 0, matches: 0, partitions: 3), limits).Should().Be("No match in the 0 records read from 3 partitions.");
    }

    [Fact]
    public void The_caveats_use_singular_forms_and_agree_with_their_verbs()
    {
        IReadOnlyList<string> one = KafkaSearchText.Caveats(Result(
            outside: 1,
            noTimestamp: 1,
            groupRefusals: 1,
            gaps: [new KafkaScanGap("orders", 0, 5, 5, 1)]));

        one.Should().Contain("1 offset of orders/0 (5–5) was removed by retention while the search read them.");
        one.Should().Contain("1 record was read past the window's edges and left out by their own timestamp.");
        one.Should().Contain("1 record had no timestamp and was left out.");
        one.Should().Contain("1 consumer could not use its group (expected without a group ACL; nothing was affected).");

        IReadOnlyList<string> many = KafkaSearchText.Caveats(Result(
            outside: 3,
            noTimestamp: 2,
            groupRefusals: 2,
            gaps: [new KafkaScanGap("orders", 0, 5, 8, 4)]));

        many.Should().Contain("4 offsets of orders/0 (5–8) were removed by retention while the search read them.");
        many.Should().Contain("3 records were read past the window's edges and left out by their own timestamp.");
        many.Should().Contain("2 records had no timestamp and were left out.");
        many.Should().Contain("2 consumers could not use their group (expected without a group ACL; nothing was affected).");
    }

    [Fact]
    public void The_continued_line_and_the_audit_messages_use_singular_forms()
    {
        KafkaText.ContinuedAfter(1).Should().Be("Continued after offsets read by the previous search (1 record).");
        KafkaText.ContinuedAfter(50).Should().Be("Continued after offsets read by the previous search (50 records).");
        KafkaText.OpenTransaction(1).Should().EndWith("on 1 partition.");
        KafkaText.OpenTransaction(2).Should().EndWith("on 2 partitions.");
    }

    [Fact]
    public void A_partition_the_scan_stopped_inside_is_told_from_one_it_never_reached()
    {
        KafkaSearchText.State(PartitionEndState.NotReached, 50).Should().Be("stopped before its end");
        KafkaSearchText.State(PartitionEndState.NotReached, 0).Should().Be("not reached");
        KafkaSearchText.State(PartitionEndState.EndOfWindow, 50).Should().Be("read to the window's end");
    }

    [Fact]
    public void Every_partition_end_state_has_a_sentence_that_is_not_the_members_own_name()
    {
        // State() falls back to the member's name for a state it has no words for: a state added without a sentence fails here, by name.
        foreach (PartitionEndState state in Enum.GetValues<PartitionEndState>())
        {
            string words = KafkaSearchText.State(state);

            words.Should().NotBeNullOrWhiteSpace(state.ToString());
            words.Should().NotBe(state.ToString(), $"{state} needs a sentence of its own in KafkaSearchText.State");
            KafkaSearchText.State(state, 12).Should().NotBe(state.ToString(), state.ToString());
        }
    }

    [Fact]
    public void A_partition_the_driver_stopped_reading_says_it_could_not_be_read_and_makes_the_result_incomplete()
    {
        KafkaSearchText.State(PartitionEndState.Unreadable).Should().Be("could not be read");
        KafkaSearchText.State(PartitionEndState.Unreadable, 12).Should().Be("could not be read", "it is told from a partition the scan stopped inside only by NotReached");

        // The result of a search over such a partition lists it among what was not read, so that a negative is not proven there (D38).
        KafkaScanResult result = new(
            Guid.Empty, KafkaScanStopReason.Completed, TimeSpan.FromSeconds(1),
            [new KafkaPartitionResult("orders", 3, 0, 10, 4, PartitionEndState.Unreadable, 4, 40, 0, 0, 0)],
            4, 40, 0, 0, 0, 0, 0, new Dictionary<KafkaUnknownReason, long>(), [], [], [], new KafkaScanCursor([]), new DecodeCounters(), new DecodeCounters());
        KafkaCaveatList caveats = KafkaSearchText.CaveatsOf(result);

        caveats.IsWarning.Should().BeTrue();
        caveats.Sentences.Should().Contain(static x => x.Contains("orders/3: could not be read", StringComparison.Ordinal));
    }

    [Fact]
    public void A_short_window_shows_times_only()
    {
        TimeZoneInfo helsinki = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");
        DateTimeOffset from = new(2026, 11, 12, 8, 0, 0, TimeSpan.Zero);

        KafkaSearchText.WindowLine(from, from.AddHours(1), helsinki).Should().Be("10:00–11:00 Europe/Helsinki (UTC+02:00) · 08:00Z–09:00Z");
    }

    [Fact]
    public void A_zone_is_an_IANA_id_or_a_UTC_offset_and_never_a_Windows_id()
    {
        DateTimeOffset at = new(2026, 11, 12, 8, 0, 0, TimeSpan.Zero);
        TimeZoneInfo unknown = TimeZoneInfo.CreateCustomTimeZone("Studio Test Standard Time", TimeSpan.FromHours(2), "Test", "Studio Test Standard Time");
        TimeZoneInfo negative = TimeZoneInfo.CreateCustomTimeZone("Studio Negative Standard Time", TimeSpan.FromHours(-8), "Negative", "Studio Negative Standard Time");
        TimeZoneInfo half = TimeZoneInfo.CreateCustomTimeZone("Studio Half Standard Time", new TimeSpan(5, 30, 0), "Half", "Studio Half Standard Time");

        KafkaSearchText.ZoneLabel(TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki"), at, "FI").Should().Be("Europe/Helsinki (UTC+02:00)", "an IANA id keeps its name and gains the offset");
        KafkaSearchText.ZoneLabel(unknown, at, "FI").Should().Be("Test (UTC+02:00)", "a Windows-style id that cannot be converted is its display name and offset, never the id");
        KafkaSearchText.ZoneLabel(negative, at, "FI").Should().Be("Negative (UTC-08:00)");
        KafkaSearchText.ZoneLabel(half, at, "FI").Should().Be("Half (UTC+05:30)");
        KafkaSearchText.ZoneLabel(TimeZoneInfo.CreateCustomTimeZone("Studio Bare Standard Time", TimeSpan.FromHours(2), "Studio Bare Standard Time", "Studio Bare Standard Time"), at, "FI")
            .Should().Be("UTC+02:00", "a zone whose only name is its id is its offset alone");
        KafkaSearchText.ZoneLabel(TimeZoneInfo.Utc, at, "FI").Should().Be("UTC");

        KafkaSearchText.WindowLine(at, at.AddHours(1), unknown).Should().Be("10:00–11:00 Test (UTC+02:00) · 08:00Z–09:00Z");
    }

    /// <summary>#92: the window's zone label asks the same function the Preferences list does, so a zone whose id is a legacy spelling reads under the current name where the host finds it.</summary>
    [Fact]
    public void A_legacy_IANA_spelling_reads_under_its_current_name_where_the_host_finds_one()
    {
        DateTimeOffset at = new(2026, 11, 12, 8, 0, 0, TimeSpan.Zero);
        TimeZoneInfo calcutta = TimeZoneInfo.CreateCustomTimeZone("Asia/Calcutta", new TimeSpan(5, 30, 0), "Calcutta", "Asia/Calcutta");
        string expected = TimeZoneInfo.TryFindSystemTimeZoneById("Asia/Kolkata", out _) ? "Asia/Kolkata" : "Asia/Calcutta";

        KafkaSearchText.ZoneLabel(calcutta, at, "IN").Should().Be(expected + " (UTC+05:30)");
    }

    [Fact]
    public void A_Windows_id_reads_as_the_IANA_id_it_converts_to_whatever_the_operating_system()
    {
        DateTimeOffset at = new(2026, 11, 12, 8, 0, 0, TimeSpan.Zero);
        TimeZoneInfo windowsStyle = TimeZoneInfo.CreateCustomTimeZone("FLE Standard Time", TimeSpan.FromHours(2), "(UTC+02:00) Helsinki", "FLE Standard Time");

        // What a host can convert depends on its globalization data, and the two forms are independent: a GitHub Ubuntu runner converts a Windows
        // id for a region it is given and none without a region. Where a form is missing the label is the offset alone, never the Windows id.
        // A conversion counts only when the host also knows the zone it names (the runner converts with no region to Europe/Kiev, a name its zone
        // database no longer carries).
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId("FLE Standard Time", "FI", out string? forFinland) && TimeZoneInfo.TryFindSystemTimeZoneById(forFinland, out TimeZoneInfo? _))
        {
            KafkaSearchText.ZoneLabel(windowsStyle, at, "FI").Should().Be("Europe/Helsinki (UTC+02:00)", "the region picks Helsinki among the zones FLE Standard Time stands for");
        }
        else
        {
            KafkaSearchText.ZoneLabel(windowsStyle, at, "FI").Should().Be("Helsinki (UTC+02:00)");
        }

        if (TimeZoneInfo.TryConvertWindowsIdToIanaId("FLE Standard Time", out string? byDefault) && TimeZoneInfo.TryFindSystemTimeZoneById(byDefault, out TimeZoneInfo? _))
        {
            KafkaSearchText.ZoneLabel(windowsStyle, at, null).Should().MatchRegex(@"^[A-Za-z_]+/[A-Za-z_]+ \(UTC\+02:00\)$", "with no region the id's default IANA zone, still never the Windows id");
            KafkaSearchText.ZoneLabel(windowsStyle, at, "XX").Should().Contain("/", "a region the conversion does not know falls back to the id's default");
        }
        else
        {
            KafkaSearchText.ZoneLabel(windowsStyle, at, null).Should().Be("Helsinki (UTC+02:00)");
        }
    }

    [Fact]
    public void A_skipped_local_time_names_the_zone_as_the_label_does_never_by_a_Windows_id()
    {
        TimeZoneInfo helsinki = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");
        TimeZoneInfo unknown = TimeZoneInfo.CreateCustomTimeZone("Studio Test Standard Time", TimeSpan.FromHours(2), "Test", "Studio Test Standard Time");
        DateTime gap = new(2026, 3, 29, 3, 30, 0, DateTimeKind.Unspecified);

        helsinki.IsInvalidTime(gap).Should().BeTrue();
        KafkaSearchText.SkippedLocalTime("2026-03-29T03:30", gap, helsinki).Should().Be("2026-03-29T03:30 does not exist in Europe/Helsinki (UTC+02:00) (the clocks skip it).");
        KafkaSearchText.SkippedLocalTime("2026-03-29T03:30", gap, unknown).Should().Be("2026-03-29T03:30 does not exist in Test (UTC+02:00) (the clocks skip it).");
    }

    [Fact]
    public void The_topic_count_says_what_it_counts()
    {
        KafkaText.TopicsSelected(1).Should().Be("1 selected (a search reads at most 20)", "the 20 is the most one search reads, not how many topics there are");
        KafkaText.TopicsSelected(0).Should().Be("0 selected (a search reads at most 20)");
        KafkaText.TopicsSelected(20).Should().Be("20 selected (a search reads at most 20)");
    }

    [Fact]
    public void The_error_footer_counts_the_errors()
    {
        KafkaText.PredicateErrors(1).Should().Be("1 error in the search text");
        KafkaText.PredicateErrors(2).Should().Be("2 errors in the search text");
        KafkaText.PredicateErrors(1_200).Should().Be("1,200 errors in the search text");
        KafkaText.PredicateInvalid.Should().Be("The search text has errors.", "the engine's refusal, which has no list above it to see");
    }

    [Fact]
    public void Continued_says_which_matches_the_page_shows_and_that_the_earlier_ones_were_cleared()
    {
        // N earlier matches, with and without an Export menu on the page.
        KafkaText.ContinuedShowing(500, 500, canExport: true).Should().Be("Showing matches 501-1,000 of this search; the earlier 500 matches were cleared from the page. Export before Continue to keep them.");
        KafkaText.ContinuedShowing(500, 500, canExport: false).Should().Be("Showing matches 501-1,000 of this search; the earlier 500 matches were cleared from the page.");
        KafkaText.ContinuedShowing(4, 1, canExport: true).Should().Be("Showing match 5 of this search; the earlier 4 matches were cleared from the page. Export before Continue to keep it.");
        KafkaText.ContinuedShowing(500, 0, canExport: true).Should().Be("No new matches in this run; the earlier 500 matches were cleared from the page. Export before Continue to keep them.");

        // One earlier match: singular.
        KafkaText.ContinuedShowing(1, 3, canExport: false).Should().Be("Showing matches 2-4 of this search; the earlier match was cleared from the page.");

        // No earlier match (a budget stop before any match): nothing was cleared, so no clause and no advice.
        KafkaText.ContinuedShowing(0, 3, canExport: true).Should().Be("Showing matches 1-3 of this search.");
        KafkaText.ContinuedShowing(0, 1, canExport: true).Should().Be("Showing match 1 of this search.");
        KafkaText.ContinuedShowing(0, 0, canExport: true).Should().Be("No new matches in this run.");
    }

    [Fact]
    public void A_window_of_a_day_or_more_shows_the_dates()
    {
        TimeZoneInfo helsinki = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki");
        DateTimeOffset to = new(2026, 11, 12, 11, 48, 0, TimeSpan.Zero);

        KafkaSearchText.WindowLine(to.AddHours(-24), to, helsinki).Should()
            .Be("2026-11-11 13:48–2026-11-12 13:48 Europe/Helsinki (UTC+02:00) · 2026-11-11 11:48Z–2026-11-12 11:48Z", "24 h must not read 13:48–13:48");
    }

    [Fact]
    public void A_short_window_across_midnight_shows_the_dates_too()
    {
        TimeZoneInfo utc = TimeZoneInfo.Utc;
        DateTimeOffset from = new(2026, 11, 11, 23, 30, 0, TimeSpan.Zero);

        KafkaSearchText.WindowLine(from, from.AddHours(1), utc).Should().Be("2026-11-11 23:30–2026-11-12 00:30 UTC · 2026-11-11 23:30Z–2026-11-12 00:30Z");
    }

    private static readonly string[] AllTopics = ["orders", "payments", "shipping", "billing", "audit"];

    [Theory]
    [InlineData(1, "orders")]
    [InlineData(3, "orders, payments, shipping")]
    [InlineData(4, "billing, orders, payments and 1 more")]
    [InlineData(5, "audit, billing, orders and 2 more")]
    public void The_scope_summary_names_the_first_three_topics_by_name_and_counts_the_rest(int count, string expected)
    {
        string[] topics = [.. AllTopics.Take(count)];

        KafkaSearchText.ScopeSummary(topics, "last 24 h", false, false).Should().Be(expected + " · last 24 h · committed records only");
    }

    [Fact]
    public void The_scope_summary_says_the_isolation_always_and_each_option_that_is_on_and_leaves_out_a_window_that_is_not_valid()
    {
        KafkaSearchText.ScopeSummary([], null, false, false).Should().Be("No topic selected · committed records only");
        KafkaSearchText.ScopeSummary(["orders"], KafkaSearchText.RelativeWindow("6 h"), true, false).Should().Be("orders · last 6 h · including uncommitted records");
        KafkaSearchText.ScopeSummary(["orders"], null, false, true).Should().Be("orders · committed records only · record index ignored");
        KafkaSearchText.ScopeSummary(["orders"], "w", true, true).Should().Be("orders · w · including uncommitted records · record index ignored");
    }

    private static KafkaScanResult Finished(KafkaScanStopReason reason, long matches, KafkaIndexNarrowing? index, long records = 1_234, long bytes = 5_000_000) =>
        new(
            Guid.Empty,
            reason,
            TimeSpan.FromSeconds(3),
            [],
            records,
            bytes,
            matches,
            0,
            0,
            0,
            0,
            new Dictionary<KafkaUnknownReason, long>(),
            [],
            [],
            [],
            new KafkaScanCursor([]),
            new DecodeCounters(),
            new DecodeCounters())
        {
            Index = index,
        };

    /// <summary>
    /// The facts line after a run says only what the stop sentence does not, so <see cref="KafkaSearchText.StopSays" /> must be exactly what <see cref="KafkaSearchText.Stop" />
    /// says: for every stop reason, with and without matches, narrowed by the host's index or not, a count is in the sentence if and only if the switch says so. A sentence
    /// that says there is no match says the match count; "Nothing was read" says all three counts (they are none); the deadline's says how long the scan ran.
    /// </summary>
    [Fact]
    public void The_stop_switch_says_a_count_if_and_only_if_the_sentence_does()
    {
        KafkaScanLimits limits = new() { MaxMatches = 7 };
        KafkaIndexNarrowing narrowed = KafkaIndexNarrowing.Narrowed([new KafkaIndexRange("orders", 1, 12, 15, 0, 20), new KafkaIndexRange("orders", 0, 4, 6, 0, 20)], 2, 0, 40);
        int walked = 0;

        foreach (KafkaScanStopReason reason in Enum.GetValues<KafkaScanStopReason>().Where(static x => x is not (KafkaScanStopReason.CallerGone or KafkaScanStopReason.Paused)))
        {
            foreach (long matches in new long[] { 0, 7 })
            {
                foreach (KafkaIndexNarrowing? index in new KafkaIndexNarrowing?[] { null, narrowed })
                {
                    // A match-limit run always has the limit's matches: its sentence says that number. A scan that read nothing found nothing.
                    if ((reason == KafkaScanStopReason.MatchLimit && matches == 0) || (reason == KafkaScanStopReason.NotAuthorized && matches > 0))
                    {
                        continue;
                    }

                    bool nothingRead = reason == KafkaScanStopReason.NotAuthorized;
                    KafkaScanResult result = nothingRead ? Finished(reason, 0, index, records: 0, bytes: 0) : Finished(reason, matches, index);
                    string sentence = KafkaSearchText.Stop(result, limits);
                    KafkaStopCounts said = KafkaSearchText.StopSays(result);
                    string label = reason + (matches > 0 ? " with matches" : " without") + (index is null ? string.Empty : " narrowed");
                    bool none = sentence.StartsWith("Nothing was read", StringComparison.Ordinal);
                    bool noMatch = sentence.StartsWith("No match in", StringComparison.Ordinal);

                    (sentence.Contains(KafkaDisplay.Number(result.Records), StringComparison.Ordinal) && !nothingRead || none).Should().Be(said.HasFlag(KafkaStopCounts.Records), "records: " + label);
                    (sentence.Contains(KafkaDisplay.Bytes(result.Bytes), StringComparison.Ordinal) && !nothingRead || none).Should().Be(said.HasFlag(KafkaStopCounts.Bytes), "bytes: " + label);
                    (sentence.Contains(KafkaDisplay.Count(result.Matches, "match", "matches"), StringComparison.Ordinal) && result.Matches > 0 || noMatch || none).Should().Be(said.HasFlag(KafkaStopCounts.Matches), "matches: " + label);
                    sentence.Contains(DataStudio.Kafka.Core.Windows.WindowNote.Span(limits.MaxScanDuration), StringComparison.Ordinal).Should().Be(said.HasFlag(KafkaStopCounts.Elapsed), "elapsed: " + label);
                    walked++;
                }
            }
        }

        walked.Should().BeGreaterThan(20, "every stop reason was walked");
    }

    /// <summary>The result's own sentences come before the window's notes, which repeat the plan: a strip that scrolls shows the decisive sentences first.</summary>
    [Fact]
    public void The_caveats_put_the_results_own_sentences_before_the_windows_notes()
    {
        KafkaScanResult result = Finished(KafkaScanStopReason.Completed, 0, null) with
        {
            Notes = [new DataStudio.Kafka.Core.Windows.WindowNote.CompactedTopic("orders"), new DataStudio.Kafka.Core.Windows.WindowNote.IncludesUncommitted()],
            Gaps = [new KafkaScanGap("orders", 0, 0, 10, 10)],
            TopicRefusals = [new KafkaTopicRefusal("secret", "Not allowed: secret.")],
            OutsideWindow = 3,
            GroupRefusals = 1,
            Partitions = [new KafkaPartitionResult("orders", 1, 0, 10, 4, PartitionEndState.NotReached, 4, 40, 0, 0, 0)],
        };

        IReadOnlyList<string> caveats = KafkaSearchText.Caveats(result);
        string[] notes = [.. result.Notes.Select(static x => x.Text)];
        int firstNote = caveats.Select((text, at) => (text, at)).Where(x => notes.Contains(x.text)).Min(static x => x.at);

        caveats.Count.Should().BeGreaterThan(notes.Length + 3);
        caveats.Skip(firstNote).Should().Equal(notes, "the notes are the last sentences, in their own order");
        caveats.Take(firstNote).Should().Contain(["Not allowed: secret.", "orders/1: stopped before its end"]);
        caveats.Take(firstNote).Should().NotContain(notes);
    }
}
