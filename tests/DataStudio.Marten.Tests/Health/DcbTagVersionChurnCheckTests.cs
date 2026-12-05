using DataStudio.Database.Services.Health;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Health.Checks;

using static DataStudio.Marten.Tests.Health.EventHealthFacts;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Tests.Health;

/// <summary>E08's judgement over stated collector counters, and its remedy at the floor and at the latest Marten.</summary>
public class DcbTagVersionChurnCheckTests
{
    private static DcbTagVersionFacts Facts(
        long rows = 200_000,
        long updates = 50_000,
        long hot = 40_000,
        string[]? options = null,
        int? declared = null,
        int tagTypes = 1) =>
        new(tagTypes, new DcbTagVersionRow(rows, rows, updates, hot, options ?? [], Now.AddDays(-2)), declared);

    private static HealthVerdict Evaluate(DcbTagVersionFacts facts, HealthHistoryView? history = null) =>
        new DcbTagVersionChurnCheck().Evaluate(facts, At(history));

    [Fact]
    public void No_tag_types_is_quiet()
    {
        HealthVerdict verdict = Evaluate(new DcbTagVersionFacts(0, null, null));

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().Contain("no DCB tag types");
    }

    [Fact]
    public void A_small_tag_set_is_quiet_because_the_fillfactor_makes_no_difference_there()
    {
        Evaluate(Facts(rows: 99_000, hot: 0)).Findings.Should().BeEmpty("#5622 measured 100% HOT at 50 rows whatever the fillfactor");
    }

    [Fact]
    public void Too_few_updates_to_judge_is_quiet()
    {
        Evaluate(Facts(updates: 9_999, hot: 0)).Findings.Should().BeEmpty();
    }

    [Fact]
    public void A_HOT_share_of_ninety_percent_is_quiet()
    {
        Evaluate(Facts(updates: 50_000, hot: 45_000)).Findings.Should().BeEmpty();
    }

    [Fact]
    public void Churn_is_a_warning_with_the_fillfactor_remedy()
    {
        HealthFinding finding = Evaluate(Facts()).Findings.Should().ContainSingle().Subject;

        finding.Code.Should().Be("E08");
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Title.Should().Contain("80%");
        finding.WhyItMatters.Should().Contain("92.9%").And.Contain("#5622");
        finding.Evidence.Should().Contain(new HealthEvidence("Table fillfactor", "100 (PostgreSQL's default)"));

        finding.Remedy!.Code.Should().Be("opts.Events.DcbTagVersionFillFactor = 70;");
        finding.Remedy.Requires.Should().BeNull("Events.DcbTagVersionFillFactor is in every Marten the studio supports (9.47+)");
    }

    [Fact]
    public void Two_samples_measure_the_window_rather_than_the_counters_since_the_reset()
    {
        // Since the reset: 50,000 updates at 80% HOT. In the window: 20,000 more, every one of them HOT.
        HealthHistoryView history = new(
        [
            Sample(Now.AddMinutes(-10), updates: 30_000, hot: 20_000),
            Sample(Now, updates: 50_000, hot: 40_000),
        ]);

        (double updates, double hot, string over) = DcbTagVersionChurnCheck.Measure(Facts().Table!, At(history));

        updates.Should().Be(20_000);
        hot.Should().Be(20_000);
        over.Should().Be("in the last 10 min");
        Evaluate(Facts(), history).Findings.Should().BeEmpty("the window's updates were all heap-only");
    }

    [Fact]
    public void A_counter_reset_between_samples_falls_back_to_the_counters_since_the_reset()
    {
        HealthHistoryView history = new(
        [
            Sample(Now.AddMinutes(-10), updates: 900_000, hot: 900_000),
            Sample(Now, updates: 50_000, hot: 40_000),
        ]);

        (double updates, _, string over) = DcbTagVersionChurnCheck.Measure(Facts().Table!, At(history));

        updates.Should().Be(50_000);
        over.Should().StartWith("since the statistics were reset");
    }

    [Fact]
    public void A_declared_fillfactor_already_on_the_table_is_an_info_about_unrewritten_pages()
    {
        HealthFinding finding = Evaluate(Facts(options: ["fillfactor=70"], declared: 70)).Findings.Should().ContainSingle().Subject;

        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.Remedy.Should().BeNull("the line is already there");
        finding.WhyItMatters.Should().Contain("does not rewrite the pages already written");
        finding.Evidence.Should().Contain(new HealthEvidence("Table fillfactor", "70"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_declared_fillfactor_not_yet_on_the_table_is_a_warning_to_apply_the_migration(bool tableSetsAnother)
    {
        string[]? options = tableSetsAnother ? ["fillfactor=100"] : null;

        HealthFinding finding = Evaluate(Facts(options: options, declared: 70)).Findings.Should().ContainSingle().Subject;

        finding.Severity.Should().Be(HealthSeverity.Warning, "the store asks for the fillfactor and the table does not have it yet");
        finding.Title.Should().Contain("has not been applied");
        finding.Remedy!.Code.Should().Contain("ApplyAllDatabaseChangesOnStartup").And.Contain("db-apply")
            .And.NotContain("DcbTagVersionFillFactor =", "the line is already there - what is missing is the migration");
        finding.WhyItMatters.Should().Contain("the schema change that sets it is pending");
        finding.WhyItMatters.Should().Contain("apply every pending change in the database, under AutoCreate.CreateOrUpdate - which is not additive")
            .And.Contain("drops indexes and columns the configuration does not declare")
            .And.Contain("Review the whole patch with db-patch first", "hard rule 14: an apply is never described as touching only this table");
        finding.Remedy.Code.Should().Contain("db-patch pending.sql");
        finding.Remedy.Code.IndexOf("db-patch", StringComparison.Ordinal).Should().BeLessThan(
            finding.Remedy.Code.IndexOf("ApplyAllDatabaseChangesOnStartup", StringComparison.Ordinal), "the review comes before the apply");
        finding.Remedy.Code.Should().NotContainEquivalentOf("alter table", "the studio prints no DDL for a table Marten manages");
    }

    [Theory]
    [InlineData(new[] { "fillfactor=70" }, 70)]
    [InlineData(new[] { "autovacuum_enabled=false", "FILLFACTOR = 80" }, 80)]
    [InlineData(new[] { "autovacuum_enabled=false" }, null)]
    public void The_tables_fillfactor_is_read_from_reloptions(string[] options, int? expected)
    {
        Facts(options: options).TableFillFactor.Should().Be(expected);
    }

    [Fact]
    public void Its_samples_are_the_two_counters()
    {
        new DcbTagVersionChurnCheck().Sample(Facts()).Should().BeEquivalentTo(
        [
            new HealthSamplePart(DcbTagVersionChurnCheck.UpdatesSeries, 50_000),
            new HealthSamplePart(DcbTagVersionChurnCheck.HotUpdatesSeries, 40_000),
        ]);
    }

    private static HealthSample Sample(DateTimeOffset at, double updates, double hot) =>
        new(at, new Dictionary<string, double>(StringComparer.Ordinal)
        {
            [DcbTagVersionChurnCheck.UpdatesSeries] = updates,
            [DcbTagVersionChurnCheck.HotUpdatesSeries] = hot,
        });
}
