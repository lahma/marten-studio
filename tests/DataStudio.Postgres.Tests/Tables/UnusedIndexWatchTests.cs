using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Sources;
using static DataStudio.Postgres.Tests.Tables.LintBuilders;

namespace DataStudio.Postgres.Tests.Tables;

/// <summary>
/// #181: T05 judges an index the advisor saw appear from the sweep that first saw it, because nothing in the catalog dates an
/// index and the counters of the database may be older than it.
/// </summary>
public sealed class UnusedIndexWatchTests
{
    private const string Store = "store";
    private const string Database = "db";

    private const string OneYoung =
        "1 index nothing has scanned is not judged yet: the advisor first saw it less than 7 days ago, and nothing records when an index was created, so it is judged once it has been watched for 7 days.";

    private const string TwoYoung =
        "2 indexes nothing has scanned are not judged yet: the advisor first saw each less than 7 days ago, and nothing records when an index was created, so each is judged once it has been watched for 7 days.";

    private const string Caveat =
        " Nothing records when an index was created: one the advisor saw appear is judged from the sweep that first saw it, but one created before this process first swept the database - an index a deploy added as the application restarted - is judged on the counters' whole window.";

    private static readonly StudioTable Orders = Host("orders");

    private static HealthIndexRow Unscanned(string name, uint oid, long? rowXid, params short[] keys) =>
        IndexRow(Orders, name, keys.Length == 0 ? new short[] { 2 } : keys) with { Scans = 0, Bytes = 4 * 1024 * 1024, Oid = oid, RowXid = rowXid, SnapshotHorizon = 5_000 };

    private static UnusedIndexFacts FactsOf(IReadOnlyList<HealthIndexRow> rows, IReadOnlyList<HealthForeignKeyRow>? keys = null) =>
        new(
            Now,
            [.. rows.Select(x => Index(Orders, x))],
            [Table(Orders, 100_000, row => row with { Inserts = 1_000_000 })],
            new DatabaseStatistics(Now.AddDays(-30), true, 2))
        {
            Keys = keys ?? [],
        };

    private static HealthSamplePart[] Sampled(UnusedIndexFacts facts) => [.. new UnusedIndexCheck().Sample(facts)];

    // ---- Sample ----

    [Fact]
    public void The_first_sweep_writes_the_horizon_and_no_sighting()
    {
        HealthSamplePart[] parts = Sampled(FactsOf([Unscanned("a", 16_385, 4_990)]));

        parts.Should().ContainSingle().Which.Should().Be(new HealthSamplePart(UnusedIndexCheck.HorizonSeries, 5_000));
        parts[0].Remembered.Should().BeFalse();
        UnusedIndexCheck.HorizonSeries.Should().Be("tables.index-horizon");
    }

    [Fact]
    public void A_sweep_that_read_no_index_writes_nothing()
    {
        Sampled(FactsOf([])).Should().BeEmpty();
    }

    [Fact]
    public void A_row_written_at_or_after_the_previous_horizon_is_sighted_and_one_below_it_is_not()
    {
        UnusedIndexFacts facts = FactsOf(
        [
            Unscanned("at", 16_385, 4_000),
            Unscanned("after", 16_386, 4_500),
            Unscanned("before", 16_387, 3_999),
        ]) with
        {
            PreviousHorizon = 4_000,
        };

        HealthSamplePart[] sightings = [.. Sampled(facts).Where(static x => x.Remembered)];

        sightings.Select(static x => x.Series).Should().Equal("tables.index-watch:16385", "tables.index-watch:16386");
        sightings.Should().OnlyContain(static x => x.Value == 1);
        UnusedIndexCheck.WatchSeries.Should().Be("tables.index-watch:");
    }

    [Fact]
    public void A_row_with_no_xid_is_never_sighted()
    {
        UnusedIndexFacts facts = FactsOf([Unscanned("frozen", 16_385, null)]) with { PreviousHorizon = 0 };

        Sampled(facts).Should().OnlyContain(static x => !x.Remembered);
    }

    [Fact]
    public void A_new_index_on_a_locked_table_is_sighted()
    {
        UnusedIndexFacts facts = FactsOf([]) with
        {
            LockedIndexes = [Index(Orders, Unscanned("locked", 16_390, 4_800))],
            PreviousHorizon = 4_000,
        };

        HealthSamplePart[] parts = Sampled(facts);

        parts.Should().Contain(static x => x.Series == UnusedIndexCheck.HorizonSeries && x.Value == 5_000);
        parts.Should().ContainSingle(static x => x.Remembered).Which.Series.Should().Be("tables.index-watch:16390");
    }

    [Fact]
    public void The_horizon_is_raised_past_the_newest_row_the_read_saw()
    {
        // A transaction older than the index, still running, holds the snapshot's horizon at 5,000 while the index's row is 5,100.
        UnusedIndexFacts facts = FactsOf([Unscanned("held", 16_385, 5_100), Unscanned("below", 16_386, 4_000)]);

        Sampled(facts).Single(static x => x.Series == UnusedIndexCheck.HorizonSeries).Value.Should().Be(5_101);
    }

    [Fact]
    public void A_horizon_above_every_row_is_the_snapshots_own()
    {
        UnusedIndexFacts facts = FactsOf([Unscanned("a", 16_385, 4_999), Unscanned("frozen", 16_386, null)]);

        Sampled(facts).Single(static x => x.Series == UnusedIndexCheck.HorizonSeries).Value.Should().Be(5_000);
    }

    [Fact]
    public void A_locked_tables_row_raises_the_horizon_too()
    {
        UnusedIndexFacts facts = FactsOf([Unscanned("a", 16_385, 4_000)]) with { LockedIndexes = [Index(Orders, Unscanned("locked", 16_390, 5_300))] };

        Sampled(facts).Single(static x => x.Series == UnusedIndexCheck.HorizonSeries).Value.Should().Be(5_301);
    }

    [Fact]
    public void An_index_a_sweep_saw_behind_an_older_running_transaction_is_not_sighted_by_the_next_sweep_and_a_later_one_is()
    {
        HealthHistory history = new();

        // Sweep 1: the snapshot's horizon is 5,000, held back by a transaction that began before old_idx (row 5,100) was created.
        UnusedIndexFacts first = FactsOf([Unscanned("old_idx", 16_385, 5_100)]);
        Sweep(history, At(first, TimeSpan.Zero, history));

        // Sweep 2, with that transaction still running: old_idx is not "appeared", new_idx (row 5,200) is.
        UnusedIndexFacts second = At(FactsOf([Unscanned("old_idx", 16_385, 5_100), Unscanned("new_idx", 16_386, 5_200)]), TimeSpan.FromMinutes(2), history);

        second.PreviousHorizon.Should().Be(5_101);
        Sampled(second).Where(static x => x.Remembered).Select(static x => x.Series).Should().Equal("tables.index-watch:16386");
    }

    [Fact]
    public void A_CREATE_INDEX_still_running_behind_a_committed_newer_index_reads_as_present_an_accepted_limit()
    {
        // The accepted limit: idx_slow's CREATE INDEX (row 5,300) was still running at sweep 1 while idx_quick (5,400) had committed,
        // so sweep 1's horizon is 5,401 and idx_slow reads as present before it.
        UnusedIndexFacts first = FactsOf([Unscanned("idx_quick", 16_385, 5_400)]);
        Sampled(first).Single(static x => x.Series == UnusedIndexCheck.HorizonSeries).Value.Should().Be(5_401);

        UnusedIndexFacts second = FactsOf([Unscanned("idx_quick", 16_385, 5_400), Unscanned("idx_slow", 16_386, 5_300), Unscanned("idx_concurrent", 16_387, 5_402)]) with
        {
            PreviousHorizon = 5_401,
        };

        Sampled(second).Where(static x => x.Remembered).Select(static x => x.Series).Should().Equal("tables.index-watch:16387");
    }

    // ---- The sighting lasts while the index stays unscanned ----

    private static UnusedIndexFacts Watching(params (HealthIndexRow Row, DateTimeOffset First)[] watched) =>
        FactsOf([.. watched.Select(static x => x.Row)]) with
        {
            PreviousHorizon = 4_000,
            Watched = watched.ToDictionary(static x => x.Row.Oid, static x => x.First),
        };

    private static string[] SightedOids(UnusedIndexFacts facts) => [.. Sampled(facts).Where(static x => x.Remembered).Select(static x => x.Series)];

    [Fact]
    public void A_sighting_is_refreshed_while_the_index_stays_unscanned_however_long_it_has_been_watched()
    {
        UnusedIndexFacts facts = Watching((Unscanned("young", 16_385, 100), Now.AddDays(-3)), (Unscanned("old", 16_386, 100), Now.AddDays(-45)));

        SightedOids(facts).Should().BeEquivalentTo("tables.index-watch:16385", "tables.index-watch:16386");
    }

    [Fact]
    public void A_refresh_keeps_the_first_time_past_the_rings_60_samples_and_the_finding_says_since_when()
    {
        HealthHistory history = new();
        Sweep(history, At(FactsOf([Unscanned("existing", 16_380, 100, 3)]), TimeSpan.Zero, history));

        UnusedIndexFacts seen = At(FactsOf([Unscanned("existing", 16_380, 100, 3), NewIndex("new_idx", 16_400, 4)]), TimeSpan.FromMinutes(2), history);
        Sweep(history, seen);

        // A sweep every day for 70 days: more than the ring's 60 samples, so the first ones are gone, and past the 7 days the old rule refreshed for.
        HealthEvaluation evaluation = null!;
        UnusedIndexFacts latest = seen;

        for (int day = 1; day <= 70; day++)
        {
            latest = At(seen, TimeSpan.FromDays(day), history);
            evaluation = Sweep(history, latest);
        }

        evaluation.History.Samples.Should().HaveCount(HealthHistory.Capacity, "the ring has dropped its oldest samples");
        evaluation.History.Samples[0].At.Should().BeAfter(Now.AddMinutes(2), "the sample of the first sighting is gone");

        HealthSighting sighting = evaluation.History.Sightings["tables.index-watch:16400"];

        sighting.First.Should().Be(Now.AddMinutes(2), "a refresh keeps the first time");
        sighting.Last.Should().Be(Now + TimeSpan.FromDays(70), "and was written again at every sweep, so the ring's forgetting never reached it");

        HealthFinding finding = new UnusedIndexCheck().Evaluate(latest, evaluation).Findings.Single(static x => x.Subject == "app.orders.new_idx");
        finding.WhyItMatters.Should().Contain("No query has used it since " + TableText.When(Now.AddMinutes(2)) + ", when the advisor first saw it");
    }

    [Fact]
    public void A_sighting_older_than_the_counters_is_not_taken_after_a_reset()
    {
        HealthHistory history = new();
        Sweep(history, At(FactsOf([Unscanned("existing", 16_380, 100, 3)]), TimeSpan.Zero, history));

        // Sweep 2 (2 minutes): new_idx appears. Sweep 3 (day 1): the counters are reset. Sweep 4 (day 9): they have counted for 8 days.
        UnusedIndexFacts seen = At(FactsOf([Unscanned("existing", 16_380, 100, 3), NewIndex("new_idx", 16_400, 4)]), TimeSpan.FromMinutes(2), history);
        Sweep(history, seen);
        Sweep(history, At(seen, TimeSpan.FromDays(1), history) with { CountersReset = true });

        UnusedIndexFacts ninth = At(seen, TimeSpan.FromDays(9), history);
        HealthEvaluation evaluation = Evaluation(
            Window(TimeSpan.FromDays(8)) with { MeasuredAt = Now + TimeSpan.FromDays(9), Since = Now + TimeSpan.FromDays(1) },
            history.Read(Store, Database).VisibleAt(HealthGate.Database));

        evaluation.History.FirstSeen("tables.index-watch:16400").Should().Be(Now.AddMinutes(2), "the sighting is still in the history");

        UnusedIndexSelection selection = UnusedIndexCheck.Select(ninth, evaluation);

        selection.Watching.Should().Be(0);
        selection.Reported.Select(static x => x.Index.Row.Name).Should().BeEquivalentTo(["existing", "new_idx"]);
        selection.Reported.Should().OnlyContain(static x => x.WatchedSince == null, "the counters began after the sighting");

        HealthFinding finding = new UnusedIndexCheck().Evaluate(ninth, evaluation).Findings.Single(static x => x.Subject == "app.orders.new_idx");

        finding.WhyItMatters.Should().NotContain("advisor first saw").And.NotContain(TableText.When(Now.AddMinutes(2)));
        finding.WhyItMatters.Should().Contain("8 days of statistics");
        finding.Evidence.Select(static x => x.Label).Should().NotContain("Watched since");
        finding.Evidence.Should().Contain(x => x.Label == "Counters since" && x.Value.Contains(TableText.When(Now.AddDays(1)), StringComparison.Ordinal));
    }

    [Fact]
    public void A_partitioned_index_with_no_partitions_yet_keeps_its_watch()
    {
        HealthIndexRow noCount = Unscanned("partitioned", 16_385, 100) with { Scans = null };
        UnusedIndexFacts facts = Watching((noCount, Now.AddDays(-3)));

        SightedOids(facts).Should().Equal("tables.index-watch:16385");
    }

    [Fact]
    public void A_sighting_stops_being_refreshed_at_the_first_scan_and_then_lapses_for_good()
    {
        HealthHistory history = new();
        Sweep(history, At(FactsOf([Unscanned("existing", 16_380, 100, 3)]), TimeSpan.Zero, history));
        UnusedIndexFacts seen = At(FactsOf([Unscanned("existing", 16_380, 100, 3), NewIndex("new_idx", 16_400, 4)]), TimeSpan.FromMinutes(2), history);
        Sweep(history, seen);

        HealthIndexRow scanned = NewIndex("new_idx", 16_400, 4) with { Scans = 12 };
        UnusedIndexFacts scannedSweep = At(FactsOf([Unscanned("existing", 16_380, 100, 3), scanned]), TimeSpan.FromHours(1), history);

        SightedOids(scannedSweep).Should().BeEmpty("a scanned index needs no date");
        Sweep(history, scannedSweep);

        // Unscanned again (a reset, a restore): the sighting was not written by the previous sweep, so it is never taken up again.
        UnusedIndexFacts again = At(FactsOf([Unscanned("existing", 16_380, 100, 3), NewIndex("new_idx", 16_400, 4)]), TimeSpan.FromHours(2), history);

        again.Watched.Should().BeEmpty();
        SightedOids(again).Should().BeEmpty();
    }

    [Fact]
    public void A_sighting_stops_being_refreshed_when_the_counters_were_reset()
    {
        UnusedIndexFacts facts = Watching((Unscanned("kept", 16_385, 100), Now.AddDays(-3)), (Unscanned("other", 16_386, 100), Now.AddDays(-9))) with { CountersReset = true };

        SightedOids(facts).Should().BeEmpty();
        Sampled(facts).Should().ContainSingle(static x => x.Series == UnusedIndexCheck.HorizonSeries);
    }

    [Fact]
    public void An_index_that_appeared_this_sweep_is_still_sighted_when_the_counters_were_reset()
    {
        UnusedIndexFacts facts = FactsOf([Unscanned("appeared", 16_385, 4_500)]) with { PreviousHorizon = 4_000, CountersReset = true };

        SightedOids(facts).Should().Equal("tables.index-watch:16385");
    }

    [Fact]
    public void T05_refreshes_the_256_sightings_first_seen_most_recently_and_the_others_lapse()
    {
        (HealthIndexRow Row, DateTimeOffset First)[] watched =
        [
            .. Enumerable.Range(0, 300).Select(static i => (Unscanned("ix_" + i, 20_000u + (uint) i, 100, (short) (i + 2)), Now.AddHours(-i - 1))),
        ];

        UnusedIndexFacts facts = Watching(watched);
        string[] sighted = SightedOids(facts);

        sighted.Should().HaveCount(UnusedIndexCheck.WatchedCapacity).And.HaveCount(256);

        // The newest first-seen time is index 0 (an hour ago); the 44 oldest (indexes 256 to 299) lapse.
        sighted.Should().Contain("tables.index-watch:20000").And.Contain("tables.index-watch:20255")
            .And.NotContain("tables.index-watch:20256").And.NotContain("tables.index-watch:20299");
    }

    [Fact]
    public void An_index_that_appeared_this_sweep_takes_a_place_before_any_watched_one()
    {
        (HealthIndexRow Row, DateTimeOffset First)[] watched =
        [
            .. Enumerable.Range(0, 256).Select(static i => (Unscanned("ix_" + i, 20_000u + (uint) i, 100, (short) (i + 2)), Now.AddDays(-1).AddMinutes(-i))),
        ];

        UnusedIndexFacts facts = FactsOf([.. watched.Select(static x => x.Row), Unscanned("fresh", 30_000, 4_500, 2)]) with
        {
            PreviousHorizon = 4_000,
            Watched = watched.ToDictionary(static x => x.Row.Oid, static x => x.First),
        };

        string[] sighted = SightedOids(facts);

        sighted.Should().HaveCount(256).And.Contain("tables.index-watch:30000").And.NotContain("tables.index-watch:20255");
    }

    [Fact]
    public void Only_a_sighting_the_previous_sweep_wrote_is_watched()
    {
        HealthHistory history = new();
        Sweep(history, At(FactsOf([Unscanned("existing", 16_380, 100, 3)]), TimeSpan.Zero, history));
        Sweep(history, At(FactsOf([Unscanned("existing", 16_380, 100, 3), NewIndex("kept", 16_400, 4), NewIndex("dropped", 16_401, 5)]), TimeSpan.FromMinutes(2), history));

        // The next sweep refreshes one of them only.
        UnusedIndexFacts next = At(FactsOf([Unscanned("existing", 16_380, 100, 3), NewIndex("kept", 16_400, 4), NewIndex("dropped", 16_401, 5) with { Scans = 1 }]), TimeSpan.FromHours(1), history);
        next.Watched.Keys.Should().BeEquivalentTo([16_400u, 16_401u]);
        Sweep(history, next);

        UnusedIndexCheck.WatchedIn(history.Read(Store, Database)).Keys.Should().BeEquivalentTo([16_400u], "the other was not refreshed");
    }

    // ---- Evaluate, through a real history ----

    /// <summary>Records <paramref name="facts" />' sample in <paramref name="history" /> as the sweep does, and returns the evaluation of the sweep.</summary>
    private static HealthEvaluation Sweep(HealthHistory history, UnusedIndexFacts facts)
    {
        HealthSamplePart[] parts = Sampled(facts);
        Dictionary<string, double> values = parts.Where(static x => !x.Remembered).ToDictionary(static x => x.Series, static x => x.Value, StringComparer.Ordinal);
        Dictionary<string, HealthGate> gates = values.Keys.ToDictionary(static x => x, static _ => HealthGate.Database, StringComparer.Ordinal);
        Dictionary<string, HealthGate> remembered = parts.Where(static x => x.Remembered).ToDictionary(static x => x.Series, static _ => HealthGate.Database, StringComparer.Ordinal);

        history.Append(Store, Database, new HealthSample(facts.ReadAt, values) { Gates = gates }, TimeSpan.Zero, remembered);

        return Covered(history.Read(Store, Database).VisibleAt(HealthGate.Database));
    }

    private static UnusedIndexFacts At(UnusedIndexFacts facts, TimeSpan after, HealthHistory history) =>
        facts with
        {
            ReadAt = Now + after,
            PreviousHorizon = history.Read(Store, Database).Trend(UnusedIndexCheck.HorizonSeries).Latest is { } horizon ? (long) horizon : null,
            Watched = UnusedIndexCheck.WatchedIn(history.Read(Store, Database)),
        };

    /// <summary>
    /// Sweeps an index that appears after the first sweep, and returns the sweep that is <paramref name="after" /> past its first sighting.
    /// </summary>
    private static (HealthVerdict T05, UnusedIndexFacts Facts, HealthEvaluation Evaluation) Appeared(TimeSpan after, params HealthIndexRow[] appeared)
    {
        HealthHistory history = new();
        UnusedIndexFacts first = FactsOf([Unscanned("existing", 16_380, 100, 3)]);
        Sweep(history, At(first, TimeSpan.Zero, history));

        // The second sweep sees the new indexes: their rows (5,100) were written at or after the first sweep's horizon (5,000).
        UnusedIndexFacts second = At(FactsOf([.. appeared.Prepend(Unscanned("existing", 16_380, 100, 3))]), TimeSpan.FromMinutes(2), history);
        HealthEvaluation seen = Sweep(history, second);

        UnusedIndexFacts later = At(second, after, history);
        HealthEvaluation evaluation = after == TimeSpan.FromMinutes(2) ? seen : Sweep(history, later);

        return (new UnusedIndexCheck().Evaluate(later, evaluation), later, evaluation);
    }

    private static HealthIndexRow NewIndex(string name, uint oid, short key = 2) => Unscanned(name, oid, 5_100, key) with { SnapshotHorizon = 5_200 };

    [Fact]
    public void An_index_that_appeared_and_nothing_has_scanned_is_not_reported_and_the_row_says_so()
    {
        (HealthVerdict verdict, _, HealthEvaluation evaluation) = Appeared(TimeSpan.FromMinutes(2), NewIndex("new_idx", 16_400, 3));

        evaluation.History.FirstSeen("tables.index-watch:16400").Should().NotBeNull("the second sweep saw it appear");
        evaluation.History.FirstSeen("tables.index-watch:16380").Should().BeNull("the first sweep has no horizon, so every index there keeps today's rule");

        verdict.Findings.Select(static x => x.Subject).Should().Equal("app.orders.existing");
        verdict.Note.Should().Be(OneYoung);
    }

    [Fact]
    public void Two_young_indexes_are_counted_in_the_plural_note()
    {
        (HealthVerdict verdict, _, _) = Appeared(TimeSpan.FromMinutes(2), NewIndex("new_a", 16_400, 3), NewIndex("new_b", 16_401, 4));

        verdict.Findings.Select(static x => x.Subject).Should().Equal("app.orders.existing");
        verdict.Note.Should().Be(TwoYoung);
    }

    [Fact]
    public void An_index_watched_for_8_days_is_reported_with_the_words_of_its_own()
    {
        (HealthVerdict verdict, UnusedIndexFacts facts, HealthEvaluation evaluation) = Appeared(TimeSpan.FromDays(8), NewIndex("new_idx", 16_400, 3));

        verdict.Findings.Should().HaveCount(2);
        HealthFinding finding = verdict.Findings.Single(static x => x.Subject == "app.orders.new_idx");
        finding.WhyItMatters.Should().Contain(", when the advisor first saw it - nothing records when an index was created.")
            .And.NotContain("of statistics.");
        finding.WhyItMatters.Should().Contain("No query has used it since " + TableText.When(Now.AddMinutes(2)) + ", when the advisor first saw it");
        finding.Evidence.Should().Contain(x => x.Label == "Watched since"
            && x.Value == TableText.When(Now.AddMinutes(2)) + " (the first sweep that saw it)");
        finding.Evidence.Select(static x => x.Label).Should().ContainInOrder("Counters since", "Watched since");
        verdict.Note.Should().BeNull();
        facts.ReadAt.Should().Be(Now + TimeSpan.FromDays(8));
        evaluation.History.FirstSeen("tables.index-watch:16400").Should().NotBeNull();
    }

    [Fact]
    public void An_index_with_no_sighting_is_judged_as_before()
    {
        UnusedIndexFacts facts = FactsOf([Unscanned("plain", 16_385, 100)]);

        HealthVerdict verdict = new UnusedIndexCheck().Evaluate(facts, Covered());

        HealthFinding finding = verdict.Findings.Should().ContainSingle().Subject;
        finding.WhyItMatters.Should().Contain("No query has used it in 30 days of statistics.").And.NotContain("advisor first saw");
        finding.Evidence.Select(static x => x.Label).Should().NotContain("Watched since");
        verdict.Note.Should().BeNull();
    }

    [Fact]
    public void An_index_last_scanned_40_days_ago_is_not_subject_to_the_rule()
    {
        HealthIndexRow row = Unscanned("old_use", 16_385, 100) with { Scans = 5, LastScan = Now.AddDays(-40), ServerVersion = 170_000 };
        UnusedIndexFacts facts = FactsOf([row]);
        HealthHistoryView seen = new([]) { Sightings = new Dictionary<string, HealthSighting> { ["tables.index-watch:16385"] = new(Now.AddDays(-1), Now, HealthGate.Database) } };

        HealthVerdict verdict = new UnusedIndexCheck().Evaluate(facts, Covered(seen));

        verdict.Findings.Should().ContainSingle().Which.Evidence.Select(static x => x.Label).Should().NotContain("Watched since");
        verdict.Note.Should().BeNull();
    }

    [Fact]
    public void Every_finding_carries_the_caveat_in_its_place()
    {
        HealthFinding finding = new UnusedIndexCheck().Evaluate(FactsOf([Unscanned("plain", 16_385, 100)]), Covered()).Findings.Should().ContainSingle().Subject;

        finding.Caveat.Should().Contain("or over counters that look reset." + Caveat + " An index used by a monthly job");
    }

    [Fact]
    public void The_caveat_sits_before_the_sentence_about_scans_counted_elsewhere()
    {
        UnusedIndexFacts facts = FactsOf([Unscanned("plain", 16_385, 100)]) with
        {
            Elsewhere = ScansElsewhere.MultiHostSource,
        };

        string caveat = new UnusedIndexCheck().Evaluate(facts, Covered()).Findings.Single().Caveat!;

        caveat.IndexOf(Caveat, StringComparison.Ordinal).Should().BeGreaterThan(0).And.BeLessThan(caveat.IndexOf("multi-host", StringComparison.Ordinal));
    }

    // ---- The seam: Select reads only the selection facts and the history ----

    private static HealthForeignKeyRow Key(short[] attributes, string[] columns) =>
        new(Orders.Schema, Orders.Table, "orders_" + string.Join("_", columns) + "_fkey", attributes, columns, "app", "parent", ["id"], [], 0, true);

    private static HealthHistoryView Seen(uint oid, TimeSpan ago) =>
        new([]) { Sightings = new Dictionary<string, HealthSighting> { [UnusedIndexCheck.WatchSeries + oid] = new(Now - ago, Now, HealthGate.Database) } };

    [Fact]
    public void A_young_index_that_covers_a_key_stays_in_the_working_set_so_another_unscanned_cover_is_reported()
    {
        HealthIndexRow young = Unscanned("by_parent_young", 16_385, 100, 2);
        HealthIndexRow other = Unscanned("by_parent_other", 16_386, 100, 2);
        UnusedIndexFacts facts = FactsOf([young, other], [Key([2], ["parent_id"])]);

        HealthVerdict verdict = new UnusedIndexCheck().Evaluate(facts, Covered(Seen(16_385, TimeSpan.FromDays(1))));

        verdict.Findings.Should().ContainSingle("the young index is the key's cover while it is not judged").Which.Subject.Should().Be("app.orders.by_parent_other");
        verdict.Note.Should().Be(OneYoung);
    }

    [Fact]
    public void Without_the_sighting_two_unscanned_covers_of_a_key_keep_one()
    {
        UnusedIndexFacts facts = FactsOf([Unscanned("a_first", 16_385, 100, 2), Unscanned("b_second", 16_386, 100, 2)], [Key([2], ["parent_id"])]);

        HealthVerdict verdict = new UnusedIndexCheck().Evaluate(facts, Covered());

        verdict.Findings.Should().ContainSingle();
        verdict.Note.Should().StartWith("1 index nothing has scanned is not reported: a foreign key");
    }

    [Fact]
    public void Both_notes_are_composed_with_a_space_and_kept_beside_findings()
    {
        UnusedIndexFacts facts = FactsOf(
            [Unscanned("a_first", 16_385, 100, 2), Unscanned("b_second", 16_386, 100, 2), Unscanned("c_young", 16_387, 100, 3), Unscanned("d_other", 16_388, 100, 4)],
            [Key([2], ["parent_id"])]);

        HealthVerdict verdict = new UnusedIndexCheck().Evaluate(facts, Covered(Seen(16_387, TimeSpan.FromDays(1))));

        verdict.Findings.Select(static x => x.Subject).Should().Equal("app.orders.a_first", "app.orders.d_other");
        verdict.Note.Should().Be(
            "1 index nothing has scanned is not reported: a foreign key's lookup reads it when a referenced row is deleted or its key changes. " + OneYoung);
    }

    [Fact]
    public void T04_may_still_call_a_scanned_prefix_redundant_to_a_young_index_an_accepted_gap()
    {
        HealthIndexRow prefix = IndexRow(Orders, "orders_a", 2) with { Scans = 50, Bytes = 4 * 1024 * 1024, Oid = 16_385 };
        HealthIndexRow wide = Unscanned("orders_a_b", 16_386, 100, 2, 3);
        IndexFacts[] indexes = [Index(Orders, prefix), Index(Orders, wide)];
        UnusedIndexFacts unused = FactsOf([prefix, wide]);
        HealthEvaluation young = Covered(Seen(16_386, TimeSpan.FromDays(1)));

        HealthVerdict t04 = new RedundantIndexCheck().Evaluate(new RedundantIndexFacts(indexes) { Unused = unused }, young);
        HealthVerdict t05 = new UnusedIndexCheck().Evaluate(unused, young);

        t05.Findings.Should().BeEmpty("the wide index is not judged yet");
        t05.Note.Should().Be(OneYoung);
        t04.Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_a", "a young index is no one's reported index, so T04 treats it as a cover");

        // Judged (watched for 8 days), T05 reports the wide index and T04 keeps the prefix (#192).
        HealthEvaluation watched = Covered(Seen(16_386, TimeSpan.FromDays(8)));
        new UnusedIndexCheck().Evaluate(unused, watched).Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_a_b");
        new RedundantIndexCheck().Evaluate(new RedundantIndexFacts(indexes) { Unused = unused }, watched).Findings.Should().BeEmpty();
    }

    [Fact]
    public void Select_does_not_read_a_fact_only_T05_gathers()
    {
        // Select is called by T04 on its own facts, with the history facts at their defaults.
        UnusedIndexFacts facts = FactsOf([Unscanned("plain", 16_385, 100)]);

        facts.PreviousHorizon.Should().BeNull();
        facts.Watched.Should().BeEmpty();
        facts.LockedIndexes.Should().BeEmpty();

        UnusedIndexSelection selection = UnusedIndexCheck.Select(facts, Covered(Seen(16_385, TimeSpan.FromDays(1))));

        selection.Reported.Should().BeEmpty();
        selection.Watching.Should().Be(1);
    }
}
