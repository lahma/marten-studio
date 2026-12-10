using static DataStudio.Marten.Tests.Health.TableCheckBuilders;
using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;

namespace DataStudio.Marten.Tests.Health;

/// <summary>#183: T01 leaves out the window around an index build or a table rewrite, whose own reads are sequential scans.</summary>
public class SequentialScansIndexBuildTests
{
    private static readonly SequentialScansCheck Check = new();

    private static readonly DateTimeOffset T0 = new(2026, 10, 15, 8, 0, 0, TimeSpan.Zero);

    private static HealthTrend Marks(params double[] values) =>
        new("marks", [.. values.Select((value, i) => (T0.AddMinutes(20 * i), value))]);

    private static HealthTrend Counter(params double[] values) =>
        new("counter", [.. values.Select((value, i) => (T0.AddMinutes(20 * i), value))]);

    private static SequentialScanFacts Facts(params TableFacts[] tables) =>
        new(Now, tables, new DatabaseStatistics(Now.AddDays(-30), true, 2));

    private static TableFacts Large(MartenTable table) =>
        Table(table, row => row with { LiveRows = 200_000, EstimatedRows = 200_000, Kind = "r" });

    /// <summary>One sample per entry, 20 minutes apart, ending at <see cref="Now" />: (scans, rows read, mark).</summary>
    private static HealthHistoryView Samples(string key, params (double Scans, double Read, double Mark)[] samples) =>
        History([.. samples.Select((s, i) => (
            TimeSpan.FromMinutes(20 * (samples.Length - 1 - i)),
            new (string Series, double Value)[]
            {
                (SequentialScansCheck.ScansSeries + key, s.Scans),
                (SequentialScansCheck.RowsReadSeries + key, s.Read),
                (SequentialScansCheck.MarkSeries + key, s.Mark),
            }))]);

    [Fact]
    public void LastChange_is_null_for_no_change_or_one_point()
    {
        TableHistory.LastChange(Marks(5, 5, 5)).Should().BeNull();
        TableHistory.LastChange(Marks(5)).Should().BeNull("one point is no change");
        TableHistory.LastChange(Marks()).Should().BeNull();
    }

    [Fact]
    public void LastChange_is_the_sample_that_differs_from_the_one_before()
    {
        TableHistory.LastChange(Marks(5, 5, 9, 9)).Should().Be(T0.AddMinutes(40));
    }

    [Fact]
    public void LastChange_is_the_latest_of_several()
    {
        TableHistory.LastChange(Marks(1, 2, 2, 3, 3)).Should().Be(T0.AddMinutes(60));
    }

    [Fact]
    public void LastChange_counts_a_negative_point_even_when_it_is_the_only_one()
    {
        TableHistory.LastChange(Marks(-1)).Should().Be(T0);
        TableHistory.LastChange(Marks(5, 5, -1, -1)).Should().Be(T0.AddMinutes(60), "a build still running is a change at every sample");
    }

    [Fact]
    public void Delta_after_a_cut_uses_only_the_later_points()
    {
        HealthTrend trend = Counter(0, 400, 410, 420);

        CounterDelta delta = TableHistory.Delta(trend, T0.AddMinutes(20))!;

        delta.Change.Should().Be(10);
        delta.From.Should().Be(T0.AddMinutes(40));
        TableHistory.Delta(trend, T0.AddMinutes(40)).Should().BeNull("one point after the cut is no rate");
        TableHistory.Delta(trend, T0.AddMinutes(60)).Should().BeNull();
        TableHistory.Delta(trend, T0)!.Change.Should().Be(20, "the sample at the cut itself is left out");
        TableHistory.Delta(trend, null)!.Change.Should().Be(420);
        TableHistory.Delta(trend)!.Change.Should().Be(420);
    }

    [Fact]
    public void Delta_after_a_cut_still_restarts_at_a_reset()
    {
        // After the cut at the second sample: 60, 5, 9, 12 - the counter fell to 5, so the run starts there.
        TableHistory.Delta(Counter(0, 50, 60, 5, 9, 12), T0.AddMinutes(20))!.Change.Should().Be(7);
    }

    [Fact]
    public void The_issue_s_shape_four_whole_reads_with_the_mark_changing_between_the_first_two_samples_is_quiet()
    {
        MartenTable orders = Document<HealthOrderDoc>();

        // 200,000 rows; REINDEX TABLE plus one CREATE INDEX CONCURRENTLY read it four times (800,000 rows, 12 parallel-counted scans).
        HealthHistoryView window = Samples(orders.Key, (0, 0, 100), (12, 800_000, 200), (12, 800_000, 200));

        HealthVerdict verdict = Check.Evaluate(Facts(Large(orders)), UsageEvaluation(window));

        verdict.Findings.Should().BeEmpty("the reads were the builds' own");
        verdict.Note.Should().Be(
            "1 large table had an index built or rebuilt, or was rewritten, in the window: its sequential scans are judged again from the second sample after it, so the build's own reads are never counted.");
    }

    [Fact]
    public void Without_a_mark_in_the_history_the_same_reads_are_a_finding_as_before()
    {
        MartenTable orders = Document<HealthOrderDoc>();

        HealthVerdict verdict = Check.Evaluate(Facts(Large(orders)), UsageEvaluation(History(
            (TimeSpan.FromMinutes(40), [(SequentialScansCheck.ScansSeries + orders.Key, 0), (SequentialScansCheck.RowsReadSeries + orders.Key, 0)]),
            (TimeSpan.Zero, [(SequentialScansCheck.ScansSeries + orders.Key, 12), (SequentialScansCheck.RowsReadSeries + orders.Key, 800_000)]))));

        HealthFinding finding = verdict.Findings.Should().ContainSingle().Subject;
        finding.Evidence.Should().NotContain(e => e.Label == "Left out");
        verdict.Note.Should().BeNull();
    }

    [Fact]
    public void Reads_after_the_change_are_a_finding_with_what_was_left_out()
    {
        MartenTable orders = Document<HealthOrderDoc>();

        // The change shows at the second sample; the cut starts the run at the third; four whole reads follow over two more samples.
        HealthHistoryView window = Samples(orders.Key, (0, 0, 100), (12, 800_000, 200), (12, 800_000, 200), (24, 1_600_000, 200), (36, 2_400_000, 200));

        HealthVerdict verdict = Check.Evaluate(Facts(Large(orders)), UsageEvaluation(window));

        HealthFinding finding = verdict.Findings.Should().ContainSingle().Subject;
        finding.Evidence.Should().Contain(new HealthEvidence("Sequential scans in the window", "24"));
        finding.Evidence.Single(e => e.Label == "Left out").Value
            .Should().StartWith("before ").And.EndWith("an index of the table was built or rebuilt, or the table rewritten, which reads it sequentially");
        finding.Caveat.Should().Contain("Building an index (CREATE INDEX, REINDEX) and rewriting the table (VACUUM FULL, CLUSTER, an ALTER TABLE that rewrites it) read it sequentially too");
        verdict.Note.Should().BeNull("the table is judged again, not waiting");
    }

    [Fact]
    public void A_build_running_in_the_last_sample_is_quiet_and_rebuilt()
    {
        MartenTable orders = Document<HealthOrderDoc>();

        HealthHistoryView window = Samples(orders.Key, (0, 0, 100), (12, 800_000, 100), (24, 1_600_000, -1));

        HealthVerdict verdict = Check.Evaluate(Facts(Large(orders)), UsageEvaluation(window));

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().StartWith("1 large table had an index built or rebuilt");
    }

    [Fact]
    public void A_mark_that_never_changes_judges_as_before()
    {
        MartenTable orders = Document<HealthOrderDoc>();

        HealthHistoryView window = Samples(orders.Key, (0, 0, 100), (12, 800_000, 100));

        HealthVerdict verdict = Check.Evaluate(Facts(Large(orders)), UsageEvaluation(window));

        HealthFinding finding = verdict.Findings.Should().ContainSingle().Subject;
        finding.Evidence.Should().NotContain(e => e.Label == "Left out");
    }

    [Fact]
    public void The_plural_note_is_for_two_tables_only()
    {
        MartenTable orders = Document<HealthOrderDoc>();
        MartenTable events = EventTable();

        HealthHistoryView ordersWindow = Samples(orders.Key, (0, 0, 100), (12, 800_000, 200), (12, 800_000, 200));
        HealthHistoryView eventsWindow = Samples(events.Key, (0, 0, 100), (12, 800_000, 200), (12, 800_000, 200));
        HealthHistoryView steady = Samples(events.Key, (0, 0, 100), (1, 10, 100), (2, 20, 100));

        HealthVerdict one = Check.Evaluate(Facts(Large(orders), Large(events)), UsageEvaluation(Merge(ordersWindow, steady)));
        one.Note.Should().StartWith("1 large table had").And.NotContain("tables had");

        HealthVerdict two = Check.Evaluate(Facts(Large(orders), Large(events)), UsageEvaluation(Merge(ordersWindow, eventsWindow)));
        two.Note.Should().Be(
            "2 large tables had an index built or rebuilt, or were rewritten, in the window: their sequential scans are judged again from the second sample after it, so the builds' own reads are never counted.");
    }

    [Fact]
    public void The_watching_note_and_the_rebuilt_note_come_together_watching_first()
    {
        MartenTable orders = Document<HealthOrderDoc>();
        MartenTable events = EventTable();

        // Orders was rebuilt; events has a single sample, so it has no rate yet.
        HealthHistoryView ordersWindow = Samples(orders.Key, (0, 0, 100), (12, 800_000, 200), (12, 800_000, 200));
        HealthHistoryView eventsOne = History((TimeSpan.Zero,
        [
            (SequentialScansCheck.ScansSeries + events.Key, 1), (SequentialScansCheck.RowsReadSeries + events.Key, 1), (SequentialScansCheck.MarkSeries + events.Key, 100),
        ]));

        HealthVerdict verdict = Check.Evaluate(Facts(Large(orders), Large(events)), UsageEvaluation(Merge(ordersWindow, eventsOne)));

        verdict.Note.Should().Be(
            "Watching 1 large table: a scan rate needs two samples, one interval apart. 1 large table had an index built or rebuilt, or was rewritten, in the window: its sequential scans are judged again from the second sample after it, so the build's own reads are never counted.");
    }

    [Fact]
    public void Sampling_writes_the_mark_or_minus_one_and_nothing_for_a_table_it_does_not_judge()
    {
        MartenTable orders = Document<HealthOrderDoc>();
        MartenTable events = EventTable();

        SequentialScanFacts facts = new(
            Now,
            [
                Table(orders, row => row with { LiveRows = 500_000, SequentialScans = 7, SequentialRowsRead = 70, StorageMark = 12_345 }),
                Table(events, row => row with { LiveRows = 500_000, SequentialScans = 7, SequentialRowsRead = 70, StorageMark = 999, TreeBuildPhase = "building index: scanning table" }),
                Table(EventTable("mt_streams"), row => row with { LiveRows = 10, SequentialScans = 3, SequentialRowsRead = 30, StorageMark = 5 }),
            ],
            DatabaseStatistics.Unknown);

        IReadOnlyList<HealthSamplePart> parts = [.. Check.Sample(facts)];

        parts.Should().Contain(new HealthSamplePart(SequentialScansCheck.MarkSeries + orders.Key, 12_345));
        parts.Should().Contain(new HealthSamplePart(SequentialScansCheck.MarkSeries + events.Key, -1));
        parts.Count(p => p.Series.StartsWith(SequentialScansCheck.MarkSeries, StringComparison.Ordinal)).Should().Be(2, "the small table is not sampled");
    }

    /// <summary>Two histories of different tables as one: their samples, merged by moment.</summary>
    private static HealthHistoryView Merge(HealthHistoryView a, HealthHistoryView b)
    {
        Dictionary<DateTimeOffset, Dictionary<string, double>> byMoment = [];

        foreach (HealthSample sample in a.Samples.Concat(b.Samples))
        {
            if (!byMoment.TryGetValue(sample.At, out Dictionary<string, double>? values))
            {
                byMoment[sample.At] = values = new Dictionary<string, double>(StringComparer.Ordinal);
            }

            foreach (KeyValuePair<string, double> pair in sample.Values)
            {
                values[pair.Key] = pair.Value;
            }
        }

        return new([.. byMoment.OrderBy(static x => x.Key).Select(static x => new HealthSample(x.Key, x.Value))]);
    }
}
