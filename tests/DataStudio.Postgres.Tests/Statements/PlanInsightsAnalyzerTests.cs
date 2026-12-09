using DataStudio.Postgres.Services.Query;

namespace DataStudio.Postgres.Tests.Statements;

/// <summary>
/// 0.9's six insights (P09 to P14) at their edges - the number a threshold is, one either side of it, a plain plan - over plans
/// built by hand, where <see cref="PlanCorpusTests" /> reads them off whole plans.
/// </summary>
public class PlanInsightsAnalyzerTests
{
    private static IReadOnlyList<PlanInsightFinding> Evaluate(string json) => PlanInsights.Evaluate(QueryPlanReader.Read(json).Plan!, DataStudio.Postgres.Services.Postgres.PostgresText.Instance);

    private static List<string> Codes(string json) => [.. Evaluate(json).Select(static x => x.Insight.Code)];

    /// <summary>A plan of one statement around <paramref name="root" />, as EXPLAIN (ANALYZE) prints one.</summary>
    private static string Analyzed(string root, double planning = 0.1, double execution = 50) =>
        "[{\"Plan\": " + root + ", \"Planning Time\": " + planning.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ", \"Execution Time\": " + execution.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}]";

    private static string Plain(string root) => "[{\"Plan\": " + root + "}]";

    // ---- P09 -----------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1000, 10000, true)]
    [InlineData(999, 9990, false)]
    [InlineData(1000, 10001, false)]
    [InlineData(5000, 50000, true)]
    [InlineData(5000, 50001, false)]
    [InlineData(1000, 0, true)]
    public void P09_fires_at_ten_percent_of_the_rows_and_a_thousand_fetches(int fetches, int rows, bool fires)
    {
        string json = Analyzed("{\"Node Type\": \"Index Only Scan\", \"Heap Fetches\": " + fetches + ", \"Actual Rows\": " + rows + ", \"Actual Loops\": 1}");

        Codes(json).Contains("P09").Should().Be(fires);
    }

    [Fact]
    public void P09_counts_the_rows_over_every_loop_and_reads_only_index_only_scans()
    {
        // 1,500 fetches against 100 rows a loop over 20 loops: 2,000 rows, and 75% is over a tenth.
        Codes(Analyzed("{\"Node Type\": \"Index Only Scan\", \"Heap Fetches\": 1500, \"Actual Rows\": 100, \"Actual Loops\": 20}")).Should().Contain("P09");

        // 1,500 fetches against 100 rows a loop over 200 loops: 20,000 rows, and 7.5% is under it.
        Codes(Analyzed("{\"Node Type\": \"Index Only Scan\", \"Heap Fetches\": 1500, \"Actual Rows\": 100, \"Actual Loops\": 200}")).Should().NotContain("P09");

        // A plain index scan has no Heap Fetches, and a scan that never ran has nothing to judge.
        Codes(Analyzed("{\"Node Type\": \"Index Scan\", \"Heap Fetches\": 5000, \"Actual Rows\": 1, \"Actual Loops\": 1}")).Should().NotContain("P09");
        Codes(Analyzed("{\"Node Type\": \"Index Only Scan\", \"Actual Rows\": 0, \"Actual Loops\": 0}")).Should().NotContain("P09");
    }

    [Fact]
    public void P09_is_not_judged_without_ANALYZE()
    {
        Codes(Plain("{\"Node Type\": \"Index Only Scan\", \"Heap Fetches\": 5000}")).Should().NotContain("P09");
    }

    // ---- P10 -----------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Index Scan", 10000, 1000, true)]
    [InlineData("Index Scan", 9999, 999, false)]
    [InlineData("Index Scan", 10000, 1001, false)]
    [InlineData("Index Only Scan", 50000, 5000, true)]
    [InlineData("Bitmap Heap Scan", 50000, 5000, true)]
    [InlineData("Seq Scan", 500000, 1, false)]
    [InlineData("Bitmap Index Scan", 500000, 1, false)]
    public void P10_fires_at_ten_times_the_rows_and_ten_thousand_discarded_on_the_three_index_scans(string type, int removed, int kept, bool fires)
    {
        string json = Analyzed("{\"Node Type\": \"" + type + "\", \"Filter\": \"(a = 1)\", \"Rows Removed by Filter\": " + removed + ", \"Actual Rows\": " + kept + ", \"Actual Loops\": 1}");

        Codes(json).Contains("P10").Should().Be(fires);
    }

    [Fact]
    public void P10_counts_both_over_every_loop_and_is_not_judged_without_ANALYZE()
    {
        // 600 removed and 10 kept a loop over 20 loops: 12,000 against 200.
        Codes(Analyzed("{\"Node Type\": \"Index Scan\", \"Rows Removed by Filter\": 600, \"Actual Rows\": 10, \"Actual Loops\": 20}")).Should().Contain("P10");

        // The same a loop over 5 loops is 3,000 removed: under ten thousand.
        Codes(Analyzed("{\"Node Type\": \"Index Scan\", \"Rows Removed by Filter\": 600, \"Actual Rows\": 10, \"Actual Loops\": 5}")).Should().NotContain("P10");

        Codes(Plain("{\"Node Type\": \"Index Scan\", \"Filter\": \"(a = 1)\"}")).Should().NotContain("P10");
    }

    [Theory]
    [InlineData("0", 60000, 1, false)]      // 24,000 kept and 36,000 removed on 16.15: the printed 0 and 1 are rounded per loop
    [InlineData("0", 100, 500, true)]       // 49,950 removed at least, and at most 50 kept
    [InlineData("0.33", 60000, 1, false)]   // 18: two decimals, 0.335 at most, so 20,100 kept at most against 30,000 removed at least
    [InlineData("10", 1, 200000, true)]     // one loop: exact
    [InlineData("0", 1, 9999, false)]       // one loop: exact, and under ten thousand
    [InlineData("0.00", 1, 10000, true)]    // one loop on 18: exact
    [InlineData("0.00", 60000, 1, true)]    // 18 prints two decimals always: 0.00 is 0.005 at most, so at most 300 kept against 30,000 removed at least
    [InlineData("1.00", 50000, 12, true)]   // 50,250 kept at most against 575,000 removed at least: 11.4 times
    [InlineData("1.00", 50000, 1, false)]   // 18's rows are exact to a hundredth, but 1 removed a loop may be 0.5, against 50,250 kept at most
    public void P10_judges_the_per_loop_counts_at_the_bounds_their_rounding_allows(string rows, int loops, int removed, bool fires)
    {
        string json = Analyzed(
            "{\"Node Type\": \"Index Scan\", \"Filter\": \"(a = 1)\", \"Rows Removed by Filter\": " + removed + ", \"Actual Rows\": " + rows + ", \"Actual Loops\": " + loops + "}");

        Codes(json).Contains("P10").Should().Be(fires);
    }

    [Fact]
    public void The_filter_counts_are_exact_with_one_loop_and_bounds_with_more()
    {
        PlanNode one = QueryPlanReader.Read(Analyzed("{\"Node Type\": \"Index Scan\", \"Rows Removed by Filter\": 7, \"Actual Rows\": 3.00, \"Actual Loops\": 1}")).Plan!.Root;
        PlanInsights.FilterCountsOf(one).Should().Be(new PlanInsights.PlanFilterCounts(7, 3, 7, 3, 3));

        PlanNode wholeNumbers = QueryPlanReader.Read(Analyzed("{\"Node Type\": \"Index Scan\", \"Rows Removed by Filter\": 1, \"Actual Rows\": 0, \"Actual Loops\": 100}")).Plan!.Root;
        PlanInsights.FilterCountsOf(wholeNumbers).Should().Be(new PlanInsights.PlanFilterCounts(100, 0, 50, 0, 50));

        PlanNode decimals = QueryPlanReader.Read(Analyzed("{\"Node Type\": \"Index Scan\", \"Rows Removed by Filter\": 0, \"Actual Rows\": 0.33, \"Actual Loops\": 1000}")).Plan!.Root;
        PlanInsights.PlanFilterCounts counts = PlanInsights.FilterCountsOf(decimals)!.Value;
        counts.RemovedAtLeast.Should().Be(0, "the removed count never goes below zero");
        counts.KeptAtLeast.Should().BeApproximately(325, 1e-6);
        counts.KeptAtMost.Should().BeApproximately(335, 1e-6);
        counts.Kept.Should().BeApproximately(330, 1e-6);

        // 18 prints two decimals always, so 0.00 is as exact as 0.33; a count printed with decimals keeps its own slack, rows and removed alike.
        PlanNode zeroWithDecimals = QueryPlanReader.Read(Analyzed("{\"Node Type\": \"Index Scan\", \"Rows Removed by Filter\": 1.00, \"Actual Rows\": 0.00, \"Actual Loops\": 100}")).Plan!.Root;
        zeroWithDecimals.ActualRowsFractional.Should().BeTrue();
        zeroWithDecimals.RowsRemovedFractional.Should().BeTrue();
        PlanInsights.FilterCountsOf(zeroWithDecimals).Should().Be(new PlanInsights.PlanFilterCounts(100, 0, 99.5, 0, 0.5));

        wholeNumbers.ActualRowsFractional.Should().BeFalse();
        wholeNumbers.RowsRemovedFractional.Should().BeFalse();

        PlanInsights.FilterCountsOf(QueryPlanReader.Read(Analyzed("{\"Node Type\": \"Index Scan\", \"Actual Rows\": 1, \"Actual Loops\": 0}")).Plan!.Root).Should().BeNull();
        PlanInsights.FilterCountsOf(QueryPlanReader.Read(Plain("{\"Node Type\": \"Index Scan\"}")).Plan!.Root).Should().BeNull();
    }

    [Fact]
    public void P04_judges_the_per_loop_counts_at_the_bounds_their_rounding_allows()
    {
        // The inner side of a nested loop: 3 removed a loop over a million loops may keep 13% of what it read, by rounding alone.
        Codes(Analyzed("{\"Node Type\": \"Seq Scan\", \"Filter\": \"(a = 1)\", \"Rows Removed by Filter\": 3, \"Actual Rows\": 0, \"Actual Loops\": 1000000}"))
            .Should().NotContain("P04");

        // 1,000 removed a loop and none kept, over 1,000 loops: a million read at least, and at most half a row a loop kept.
        Codes(Analyzed("{\"Node Type\": \"Seq Scan\", \"Filter\": \"(a = 1)\", \"Rows Removed by Filter\": 1000, \"Actual Rows\": 0, \"Actual Loops\": 1000}"))
            .Should().Contain("P04");

        // 18 prints two decimals always: 0.00 a loop kept 0.005 at most, so 3 removed a loop over a million loops is selective.
        Codes(Analyzed("{\"Node Type\": \"Seq Scan\", \"Filter\": \"(a = 1)\", \"Rows Removed by Filter\": 3, \"Actual Rows\": 0.00, \"Actual Loops\": 1000000}"))
            .Should().Contain("P04");

        // 18's decimals: 0.33 a loop kept 0.335 at most.
        Codes(Analyzed("{\"Node Type\": \"Seq Scan\", \"Filter\": \"(a = 1)\", \"Rows Removed by Filter\": 1000, \"Actual Rows\": 0.33, \"Actual Loops\": 1000}"))
            .Should().Contain("P04");
    }

    [Fact]
    public void The_text_format_keeps_how_a_count_was_printed()
    {
        // PostgreSQL 18's text: two decimals on the rows, a whole number removed. 17's: a whole number on both.
        static string Text(string rows) =>
            "Index Scan using i on t  (cost=0.42..8.44 rows=1 width=4) (actual time=0.010..0.010 rows=" + rows + " loops=60000)\n"
            + "  Index Cond: (id > 0)\n  Filter: (a = 1)\n  Rows Removed by Filter: 1\n";

        static List<string> TextCodes(string text) =>
            [.. PlanInsights.Evaluate(QueryPlanReader.ReadAny(text).Plan!, DataStudio.Postgres.Services.Postgres.PostgresText.Instance).Select(static x => x.Insight.Code)];

        TextCodes(Text("0.00")).Should().Contain("P10");
        TextCodes(Text("0")).Should().NotContain("P10");

        QueryPlanReader.ReadAny(Text("0.00")).Plan!.Root.ActualRowsFractional.Should().BeTrue();
        QueryPlanReader.ReadAny(Text("0.00")).Plan!.Root.RowsRemovedFractional.Should().BeFalse();
        QueryPlanReader.ReadAny(Text("0")).Plan!.Root.ActualRowsFractional.Should().BeFalse();
    }

    // ---- P11 -----------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(1, 1, false)]
    [InlineData(1, 2, false)]
    public void P11_fires_on_a_hash_in_more_than_one_batch(int batches, int original, bool fires)
    {
        string json = Analyzed("{\"Node Type\": \"Hash\", \"Hash Batches\": " + batches + ", \"Original Hash Batches\": " + original + ", \"Peak Memory Usage\": 100, \"Actual Rows\": 1, \"Actual Loops\": 1}");

        Codes(json).Contains("P11").Should().Be(fires);
    }

    [Fact]
    public void P11_fires_when_a_hash_ended_with_more_batches_than_it_was_planned_with_and_rounds_the_memory_up()
    {
        PlanInsightFinding finding = Evaluate(Analyzed("{\"Node Type\": \"Hash\", \"Hash Batches\": 3, \"Original Hash Batches\": 1, \"Peak Memory Usage\": 2000, \"Actual Rows\": 1, \"Actual Loops\": 1}"))
            .Single(static x => x.Insight.Code == "P11");

        // 2,000 kB at its peak in 3 batches is 6,000 kB: 5.86 MB, rounded up to 6.
        finding.Remedy.Should().Contain("about 6 MB").And.Contain("SET work_mem = '6MB'");

        // Without the peak the remedy still says what to raise, and names no number.
        Evaluate(Analyzed("{\"Node Type\": \"Hash\", \"Hash Batches\": 4, \"Actual Rows\": 1, \"Actual Loops\": 1}")).Single(static x => x.Insight.Code == "P11")
            .Remedy.Should().Contain("work_mem").And.NotContain(" MB ");

        Codes(Plain("{\"Node Type\": \"Hash\", \"Hash Batches\": 8}")).Should().NotContain("P11");
        Codes(Analyzed("{\"Node Type\": \"Seq Scan\", \"Hash Batches\": 8, \"Actual Rows\": 1, \"Actual Loops\": 1}")).Should().NotContain("P11", "only a Hash node builds a hash");
    }

    // ---- P12 -----------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(20, 100, true)]
    [InlineData(19.9, 100, false)]
    [InlineData(200, 999, true)]
    [InlineData(300, 1000, false)]
    [InlineData(1, 5, true)]
    public void P12_fires_at_a_fifth_of_the_execution_time_when_it_ran_under_a_second(double jit, double execution, bool fires)
    {
        string json = Analyzed("{\"Node Type\": \"Result\", \"Actual Rows\": 1, \"Actual Loops\": 1}", execution: execution)
            .Replace("\"Planning Time\"", "\"JIT\": {\"Functions\": 2, \"Timing\": {\"Total\": " + jit.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}}, \"Planning Time\"", StringComparison.Ordinal);

        Codes(json).Contains("P12").Should().Be(fires);
    }

    [Fact]
    public void P12_is_quiet_without_JIT_and_not_judged_without_ANALYZE()
    {
        Codes(Analyzed("{\"Node Type\": \"Result\", \"Actual Rows\": 1, \"Actual Loops\": 1}", execution: 5)).Should().NotContain("P12");
        Codes("[{\"Plan\": {\"Node Type\": \"Result\"}, \"JIT\": {\"Functions\": 2, \"Timing\": {\"Total\": 40}}}]").Should().NotContain("P12");
    }

    // ---- P13 -----------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(10.1, 10.0, true)]
    [InlineData(10.0, 5.0, false)]
    [InlineData(50, 50, false)]
    [InlineData(50, 49.9, true)]
    [InlineData(9, 1, false)]
    public void P13_fires_when_planning_took_longer_than_running_and_longer_than_ten_milliseconds(double planning, double execution, bool fires)
    {
        Codes(Analyzed("{\"Node Type\": \"Result\", \"Actual Rows\": 1, \"Actual Loops\": 1}", planning, execution)).Contains("P13").Should().Be(fires);
    }

    [Fact]
    public void P13_is_not_judged_without_an_execution_time()
    {
        Codes("[{\"Plan\": {\"Node Type\": \"Result\"}, \"Planning Time\": 90}]").Should().NotContain("P13");
    }

    // ---- P14 -----------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(100, 100, 1, true)]
    [InlineData(100, 101, 1, true)]
    [InlineData(101, 100, 1, false)]
    [InlineData(100, 900, 0, false)]
    [InlineData(0, 10, 5, true)]
    public void P14_fires_when_the_cache_missed_as_often_as_it_hit_and_evicted(int hits, int misses, int evictions, bool fires)
    {
        string json = Analyzed("{\"Node Type\": \"Memoize\", \"Cache Hits\": " + hits + ", \"Cache Misses\": " + misses + ", \"Cache Evictions\": " + evictions
            + ", \"Actual Rows\": 1, \"Actual Loops\": 1}");

        Codes(json).Contains("P14").Should().Be(fires);
    }

    [Fact]
    public void P14_is_not_judged_without_ANALYZE_and_reads_only_memoize()
    {
        Codes(Plain("{\"Node Type\": \"Memoize\", \"Cache Misses\": 10, \"Cache Evictions\": 5}")).Should().NotContain("P14");
        Codes(Analyzed("{\"Node Type\": \"Materialize\", \"Cache Misses\": 10, \"Cache Evictions\": 5, \"Actual Rows\": 1, \"Actual Loops\": 1}")).Should().NotContain("P14");
    }

    // ---- The registry --------------------------------------------------------------------------------------------------

    [Fact]
    public void The_six_are_registered_in_code_order_and_every_one_needs_ANALYZE()
    {
        // 0.10-A added P15 to P20 after them (PlanFactsInsightsTests); the first fourteen are what this class is about.
        PlanInsights.All.Take(14).Select(static x => x.Code).Should().Equal("P01", "P02", "P03", "P04", "P05", "P06", "P07", "P08", "P09", "P10", "P11", "P12", "P13", "P14");
        PlanInsights.All.Skip(8).Take(6).Should().OnlyContain(static x => x.NeedsAnalyze);
    }

    [Fact]
    public void An_insight_reports_at_most_five_findings_of_the_six_too()
    {
        string children = string.Join(",", Enumerable.Range(1, 9).Select(static i =>
            "{\"Node Type\": \"Index Only Scan\", \"Heap Fetches\": " + (2000 + i) + ", \"Actual Rows\": 100, \"Actual Loops\": 1}"));

        List<PlanInsightFinding> findings =
        [
            .. Evaluate(Analyzed("{\"Node Type\": \"Append\", \"Actual Rows\": 1, \"Actual Loops\": 1, \"Plans\": [" + children + "]}")).Where(static x => x.Insight.Code == "P09"),
        ];

        findings.Should().HaveCount(PlanInsights.MaxPerInsight);
        findings[0].Message.Should().Contain("2,009 times", "the worst first");
    }
}
