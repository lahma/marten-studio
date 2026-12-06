using JasperFx.Events;

using DataStudio.Marten.Services.Configuration;
using DataStudio.Marten.Services.Health;
using DataStudio.Marten.Services.Health.Checks;

using static DataStudio.Marten.Tests.Health.EventHealthFacts;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Tests.Health;

/// <summary>D07's judgement over stated rows of <c>mt_high_water_skips</c> and the store's gap-skipping configuration.</summary>
public class SkippedGapsCheckTests
{
    private static SkippedGap Skip(
        TimeSpan ago,
        long starting = 100,
        long ending = 120,
        string tenant = "",
        string? reason = null,
        bool? watched = null) => new(starting, ending, Now - ago, tenant, reason, watched);

    private static LateEventsFacts Late(long total = 1, long recent = 1, long proven = 0, long repaired = 0, TimeSpan? ago = null) =>
        new(total, recent, Now - (ago ?? TimeSpan.FromHours(2)), proven, repaired);

    private static SkippedGapsFacts Facts(
        IEnumerable<SkippedGap>? skips = null,
        bool evidence = true,
        TimeSpan? cap = null,
        EventAppendMode mode = EventAppendMode.QuickWithServerTimestamps,
        bool exclusive = false,
        bool tenantPartitioned = false,
        bool asyncWork = true,
        LateEventsFacts? late = null) =>
        new(asyncWork, [.. skips ?? []], Now, evidence, cap, mode, exclusive, tenantPartitioned) { LateEvents = late };

    private static string Line(HealthFinding finding, string label) =>
        finding.Evidence.Should().ContainSingle(x => x.Label == label, label).Subject.Value;

    private static HealthVerdict Evaluate(SkippedGapsFacts facts, string marten = "9.57.0") =>
        new SkippedGapsCheck().Evaluate(
            facts,
            HealthEvaluation.At(Now, MartenRuntime.ForVersions(new Dictionary<RuntimePackage, string> { [RuntimePackage.Marten] = marten })));

    [Fact]
    public void A_store_with_nothing_async_is_quiet()
    {
        Evaluate(Facts([Skip(TimeSpan.FromMinutes(1))], asyncWork: false)).Findings.Should().BeEmpty();
    }

    [Fact]
    public void An_empty_table_is_quiet_and_says_so()
    {
        HealthVerdict verdict = Evaluate(Facts());

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().Contain("never skipped");
    }

    [Fact]
    public void Skips_older_than_a_day_are_quiet_and_the_note_dates_the_latest()
    {
        HealthVerdict verdict = Evaluate(Facts([Skip(TimeSpan.FromDays(2)), Skip(TimeSpan.FromDays(3), 50, 60)]));

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().Contain("more than a day ago");
    }

    [Fact]
    public void Under_the_defaults_a_skip_in_the_last_hour_is_an_info_about_lost_numbers_not_lost_events()
    {
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromMinutes(5)), Skip(TimeSpan.FromHours(3), 80, 90)]))
            .Findings.Should().ContainSingle().Subject;

        finding.Code.Should().Be("D07");
        finding.Severity.Should().Be(HealthSeverity.Info, "with the transaction evidence on, Marten skips only what nobody alive could fill");
        finding.Title.Should().Be("The daemon skipped past gaps in the event sequence 1 time in the last hour");
        finding.WhyItMatters.Should().Contain("lost numbers, not lost events");
        finding.Evidence.Should().Contain(new HealthEvidence("Skips in the last hour", "1"));
        finding.Evidence.Should().Contain(new HealthEvidence("Skips in the last day", "2"));
        finding.Evidence.Should().Contain(static x => x.Label == "Latest skip" && x.Value.StartsWith("#100 to #120 (20 sequence numbers)", StringComparison.Ordinal)
            && x.Value.EndsWith(", the store-wide mark", StringComparison.Ordinal));
        finding.Link!.Route.Should().Be("marten/projections", "D01's Explain sits on the projections screen, beside a held mark");
    }

    [Fact]
    public void Under_the_defaults_on_a_Quick_store_the_remedy_is_the_exclusive_lock()
    {
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromMinutes(5))])).Findings.Should().ContainSingle().Subject;

        finding.Remedy!.Code.Should().Be("opts.Events.UseExclusiveLockOnConcurrentAppends = true;");
        finding.Caveat.Should().NotContain("#5605", "no supported Marten counts in-progress transactions server-wide")
            .And.NotContain("can be skipped even under the defaults", "the old caveat had the direction backwards");
    }

    [Fact]
    public void Under_the_defaults_on_a_Rich_store_there_is_no_line_to_change()
    {
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromMinutes(5))], mode: EventAppendMode.Rich)).Findings.Should().ContainSingle().Subject;

        finding.Remedy.Should().BeNull();
        finding.WhyItMatters.Should().Contain("tombstones (E02)");
    }

    [Fact]
    public void With_the_evidence_off_a_skip_in_the_last_hour_is_a_warning_that_events_may_be_lost()
    {
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromMinutes(5))], evidence: false)).Findings.Should().ContainSingle().Subject;

        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.WhyItMatters.Should().Contain("multi-stream projections and subscriptions never see it").And.Contain("on the clock alone")
            .And.Contain("single-stream projections", "on Marten 10 a late event reaches the projections that can rebuild its stream")
            .And.NotContain("none of them will ever see those events");
        finding.Remedy!.Code.Should().Be("opts.Projections.UseTransactionEvidenceForGapSkipping = true;");
    }

    [Fact]
    public void With_the_cap_set_a_skip_in_the_last_hour_is_a_warning_and_the_remedy_is_the_cap()
    {
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromMinutes(5))], cap: TimeSpan.FromMinutes(30))).Findings.Should().ContainSingle().Subject;

        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Evidence.Should().Contain(new HealthEvidence("Projections.SkipStaleGapsDespiteLiveTransactionsAfter", "30 min"));
        finding.Remedy!.Code.Should().Be("opts.Projections.SkipStaleGapsDespiteLiveTransactionsAfter = null;");
    }

    [Fact]
    public void A_risky_configuration_with_only_older_skips_today_is_an_info()
    {
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromHours(5))], evidence: false)).Findings.Should().ContainSingle().Subject;

        finding.Severity.Should().Be(HealthSeverity.Info, "a Warning is for a skip in the last hour");
        finding.Title.Should().EndWith("in the last day");
    }

    [Fact]
    public void A_tenant_partitioned_store_is_no_longer_told_its_per_tenant_marks_record_no_skips()
    {
        Evaluate(Facts(tenantPartitioned: true)).Note.Should().NotContain("per-tenant marks record no skips");

        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromMinutes(5), tenant: "red")], tenantPartitioned: true)).Findings.Should().ContainSingle().Subject;

        finding.Caveat.Should().NotContain("record no skips").And.Contain("whose sequence is its own");
    }

    [Fact]
    public void Skips_of_different_marks_are_never_compared_or_spanned_and_the_latest_names_its_mark()
    {
        // Tenant "red"'s mark moved far past the store-wide one's sequence, but a minute later than "blue"'s: the latest is by time.
        HealthFinding finding = Evaluate(Facts(
            [
                Skip(TimeSpan.FromMinutes(10), 5, 9, tenant: "red"),
                Skip(TimeSpan.FromMinutes(2), 1_000, 1_010, tenant: "blue"),
                Skip(TimeSpan.FromMinutes(30), 4_000, 4_050),
            ],
            tenantPartitioned: true)).Findings.Should().ContainSingle().Subject;

        Line(finding, "Latest skip").Should().StartWith("#1,000 to #1,010 (10 sequence numbers)").And.EndWith(", tenant blue's mark");
    }

    [Fact]
    public void Skips_by_mark_counts_each_mark_lists_the_five_largest_and_says_and_N_more()
    {
        List<SkippedGap> skips =
        [
            Skip(TimeSpan.FromMinutes(1), 1, 2),
            Skip(TimeSpan.FromMinutes(2), 3, 4),
            Skip(TimeSpan.FromMinutes(3), 5, 6),
            Skip(TimeSpan.FromMinutes(4), 1, 2, tenant: "t1"),
            Skip(TimeSpan.FromMinutes(5), 3, 4, tenant: "t1"),
            .. Enumerable.Range(2, 6).Select(static x => Skip(TimeSpan.FromMinutes(10 + x), 1, 2, tenant: "t" + x)),
        ];

        HealthFinding finding = Evaluate(Facts(skips, tenantPartitioned: true)).Findings.Should().ContainSingle().Subject;

        // 8 marks: the store-wide one with 3, t1 with 2, and six with 1 each; five are named, three more are not.
        Line(finding, "Skips by mark (last day)").Should()
            .StartWith("the store-wide mark: 3, tenant t1's mark: 2, tenant t2's mark: 1, tenant t3's mark: 1, tenant t4's mark: 1")
            .And.EndWith(", and 3 more");
    }

    [Fact]
    public void A_skip_by_a_single_mark_lists_it_without_a_tail()
    {
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromMinutes(5)), Skip(TimeSpan.FromMinutes(6), 1, 2)])).Findings.Should().ContainSingle().Subject;

        Line(finding, "Skips by mark (last day)").Should().Be("the store-wide mark: 2");
    }

    [Fact]
    public void Skips_by_reason_counts_the_days_skips_and_is_left_out_when_no_reason_was_recorded()
    {
        HealthFinding withReasons = Evaluate(Facts(
            [
                Skip(TimeSpan.FromMinutes(5), reason: "Proven"),
                Skip(TimeSpan.FromMinutes(6), reason: "Proven"),
                Skip(TimeSpan.FromMinutes(7), reason: "Manual"),
                Skip(TimeSpan.FromMinutes(8)),
                Skip(TimeSpan.FromDays(2), reason: "WallClock"),
            ])).Findings.Should().ContainSingle().Subject;

        Line(withReasons, "Skips by reason (last day)").Should().Be("Proven: 2, Manual: 1, no reason recorded: 1");

        HealthFinding without = Evaluate(Facts([Skip(TimeSpan.FromMinutes(5))])).Findings.Should().ContainSingle().Subject;

        without.Evidence.Should().NotContain(static x => x.Label == "Skips by reason (last day)");
    }

    [Theory]
    [InlineData("LiveTransaction")]
    [InlineData("WallClock")]
    public void A_recorded_live_reason_in_the_last_hour_is_a_warning_under_a_safe_configuration(string reason)
    {
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromMinutes(5), reason: reason)])).Findings.Should().ContainSingle().Subject;

        finding.Severity.Should().Be(HealthSeverity.Warning, "the configuration may have changed since the skip; the reason is what happened");
        finding.WhyItMatters.Should().Contain("LiveTransaction or WallClock").And.Contain("multi-stream projections and subscriptions never see it");
    }

    [Theory]
    [InlineData("Proven")]
    [InlineData("Manual")]
    [InlineData(null)]
    public void A_proven_manual_or_unrecorded_reason_stays_an_info_under_a_safe_configuration(string? reason)
    {
        Evaluate(Facts([Skip(TimeSpan.FromMinutes(5), reason: reason)])).Findings.Should().ContainSingle()
            .Subject.Severity.Should().Be(HealthSeverity.Info);
    }

    [Fact]
    public void A_live_reason_older_than_an_hour_is_still_an_info()
    {
        Evaluate(Facts([Skip(TimeSpan.FromHours(5), reason: "LiveTransaction")])).Findings.Should().ContainSingle()
            .Subject.Severity.Should().Be(HealthSeverity.Info, "a Warning is for a skip in the last hour");
    }

    [Fact]
    public void Skips_still_watched_for_late_events_are_counted_and_the_line_is_left_out_without_closed_at()
    {
        HealthFinding finding = Evaluate(Facts(
            [Skip(TimeSpan.FromMinutes(5), watched: true), Skip(TimeSpan.FromMinutes(6), watched: false), Skip(TimeSpan.FromMinutes(7), watched: true)]))
            .Findings.Should().ContainSingle().Subject;

        Line(finding, "Skips still watched for late events").Should().Be("2");

        Evaluate(Facts([Skip(TimeSpan.FromMinutes(5))])).Findings.Should().ContainSingle()
            .Subject.Evidence.Should().NotContain(static x => x.Label == "Skips still watched for late events");
    }

    [Fact]
    public void A_late_event_in_the_last_day_is_a_warning_with_its_evidence_and_the_new_consequence()
    {
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromHours(5))], late: Late(total: 4, recent: 2, repaired: 3))).Findings.Should().ContainSingle().Subject;

        finding.Severity.Should().Be(HealthSeverity.Warning, "the skip is old and the configuration safe, but a late event happened");
        Line(finding, "Late events").Should().StartWith("4 in all, 2 in the last day, the latest at ").And.EndWith("; 3 with a projection Marten rebuilt the stream for");
        finding.Evidence.Should().NotContain(static x => x.Label == "Late events skipped as Proven");
        finding.WhyItMatters.Should().Contain("single-stream projections that handle it").And.Contain("multi-stream projections and subscriptions never see it")
            .And.NotContain("bug in its high-water detection");
    }

    [Fact]
    public void A_late_event_skipped_as_Proven_says_it_is_a_detector_bug_marten_logs_as_an_error()
    {
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromHours(5))], late: Late(total: 3, recent: 1, proven: 2))).Findings.Should().ContainSingle().Subject;

        Line(finding, "Late events skipped as Proven").Should().Be("2");
        finding.WhyItMatters.Should().Contain("skipped as Proven").And.Contain("logs that as an error").And.Contain("bug in its high-water detection");
    }

    [Fact]
    public void A_late_event_with_no_recent_skip_still_reports_a_finding_of_its_own()
    {
        HealthVerdict verdict = Evaluate(Facts([Skip(TimeSpan.FromDays(3))], late: Late(recent: 1)));

        HealthFinding finding = verdict.Findings.Should().ContainSingle().Subject;
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Title.Should().Be("1 event committed inside a range of the event sequence the daemon had skipped, in the last day");
        finding.Remedy.Should().BeNull("with no skip today there is no configuration line to blame");
        finding.WhyItMatters.Should().NotContain("lost numbers");

        Evaluate(Facts(late: Late(total: 2, recent: 2))).Findings.Should().ContainSingle("a late event with no skip row at all is still reported");
    }

    [Fact]
    public void Late_events_older_than_a_day_are_quiet_and_the_note_says_how_many()
    {
        HealthVerdict verdict = Evaluate(Facts([Skip(TimeSpan.FromDays(3))], late: Late(total: 3, recent: 0, ago: TimeSpan.FromDays(2))));

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().Contain("3 late events are recorded").And.Contain("more than a day ago");
    }

    [Fact]
    public void A_full_late_event_read_says_or_more()
    {
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromHours(5))], late: Late(total: 1_001, recent: 7))).Findings.Should().ContainSingle().Subject;

        Line(finding, "Late events").Should().StartWith("1,000 or more in all, 7 in the last day");
    }

    [Fact]
    public void A_schema_without_marten_10s_columns_or_late_events_table_adds_no_lines_and_does_not_fail()
    {
        // Rows read as the 9.x table gives them: no tenant (the store-wide mark), no reason, no closed_at, and no late-events facts.
        HealthFinding finding = Evaluate(Facts([Skip(TimeSpan.FromMinutes(5))])).Findings.Should().ContainSingle().Subject;

        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.Evidence.Select(static x => x.Label).Should().BeEquivalentTo(
            [
                "Skips in the last hour",
                "Skips in the last day",
                "Latest skip",
                "Skips by mark (last day)",
                "Projections.UseTransactionEvidenceForGapSkipping",
                "Projections.SkipStaleGapsDespiteLiveTransactionsAfter",
                "Append mode",
            ],
            options => options.WithStrictOrdering());
        finding.WhyItMatters.Should().Contain("lost numbers, not lost events");
    }

    [Fact]
    public void A_full_read_says_or_more()
    {
        IEnumerable<SkippedGap> hundred = Enumerable.Range(0, 100).Select(static x => Skip(TimeSpan.FromSeconds(x + 1), x * 10, x * 10 + 5));

        HealthFinding finding = Evaluate(Facts(hundred)).Findings.Should().ContainSingle().Subject;

        finding.Title.Should().Contain("100 or more times");
    }
}
