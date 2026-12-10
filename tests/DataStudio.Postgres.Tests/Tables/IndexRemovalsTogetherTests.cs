using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Schema;
using DataStudio.Postgres.Services.Sources;
using static DataStudio.Postgres.Tests.Tables.LintBuilders;

namespace DataStudio.Postgres.Tests.Tables;

/// <summary>
/// #192: T04 and T05 judge an unused index and the prefix it covers together, so between them they never advise dropping both of
/// two indexes that lead with the same columns.
/// </summary>
public sealed class IndexRemovalsTogetherTests
{
    private static readonly StudioTable Orders = Host("orders");

    private const string OneNote =
        "1 index another covers is not reported: the one that covers it is unused, and T05 reports that one instead - drop one of the two, never both.";

    private const string TwoNote =
        "2 indexes another covers are not reported: the one that covers each is unused, and T05 reports that one instead - drop one of each pair, never both.";

    private const string Shared = "the lookups they share.";

    private static HealthIndexRow Scanned(string name, params short[] keys) =>
        IndexRow(Orders, name, keys) with { Scans = 50, Bytes = 4 * 1024 * 1024 };

    private static HealthIndexRow Unused(string name, params short[] keys) =>
        IndexRow(Orders, name, keys) with { Scans = 0, Bytes = 4 * 1024 * 1024 };

    private static HealthForeignKeyRow Key(short[] attributes, string[] columns) =>
        new(Orders.Schema, Orders.Table, "orders_" + string.Join("_", columns) + "_fkey", attributes, columns, "app", "parent", ["id"], [], 0, true);

    private static UnusedIndexFacts T05Facts(IReadOnlyList<IndexFacts> indexes, IReadOnlyList<HealthForeignKeyRow>? keys = null) =>
        new(Now, indexes, [Table(Orders, 100_000, row => row with { Inserts = 1_000_000 })], new DatabaseStatistics(Now.AddDays(-30), true, 2))
        {
            Keys = keys ?? [],
        };

    private sealed record Both(HealthVerdict T04, HealthVerdict T05);

    private static Both Run(IReadOnlyList<HealthIndexRow> rows, IReadOnlyList<HealthForeignKeyRow>? keys = null, HealthEvaluation? evaluation = null, bool joint = true)
    {
        IndexFacts[] indexes = [.. rows.Select(static x => Index(Orders, x))];
        UnusedIndexFacts unused = T05Facts(indexes, keys);
        HealthEvaluation at = evaluation ?? Covered();

        return new Both(
            new RedundantIndexCheck().Evaluate(new RedundantIndexFacts(indexes) { Unused = joint ? unused : null }, at),
            new UnusedIndexCheck().Evaluate(unused, at));
    }

    private static string Sentence(string name) =>
        " Drop this index rather than " + name + ", whose keys lead this one's: T04 would call " + name
        + " redundant to this index, so it does not report it while this one is reported here - dropping both would leave neither for "
        + Shared;

    [Fact]
    public void A_scanned_prefix_beside_an_unused_wider_index_is_not_called_redundant_and_the_unused_one_says_to_keep_it()
    {
        Both both = Run([Scanned("orders_a", 2), Unused("orders_a_b", 2, 3)]);

        HealthFinding unused = both.T05.Findings.Should().ContainSingle().Subject;
        unused.Subject.Should().EndWith(".orders_a_b");
        unused.WhyItMatters.Should().Contain(" of statistics." + Sentence("orders_a"), "after the 'No query has used it' sentence, before any other");
        unused.WhyItMatters.Should().EndWith(Shared);

        both.T04.Findings.Should().BeEmpty("(a) is covered only by an index T05 reports");
        both.T04.Note.Should().Be(OneNote);
    }

    [Fact]
    public void Without_T05s_reads_T04_reports_the_prefix_as_it_always_did()
    {
        Both both = Run([Scanned("orders_a", 2), Unused("orders_a_b", 2, 3)], joint: false);

        both.T04.Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_a");
        both.T04.Note.Should().BeNull();
    }

    [Fact]
    public void Two_unused_indexes_are_both_reported_by_T05_and_neither_by_T04_with_no_note()
    {
        Both both = Run([Unused("orders_a", 2), Unused("orders_a_b", 2, 3)]);

        both.T05.Findings.Should().HaveCount(2);
        both.T05.Findings.Should().AllSatisfy(static x => x.WhyItMatters.Should().NotContain("Drop this index rather than"));
        both.T04.Findings.Should().BeEmpty();
        both.T04.Note.Should().BeNull();
    }

    [Fact]
    public void A_scanned_prefix_with_another_scanned_cover_is_still_redundant_and_T05_names_nothing()
    {
        Both both = Run([Scanned("orders_a", 2), Unused("orders_a_b", 2, 3), Scanned("orders_a_c", 2, 4)]);

        both.T04.Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_a");
        both.T04.Findings[0].Title.Should().Contain("orders_a_c already answers");
        both.T04.Note.Should().BeNull("(a) is reported, only to the cover that stays");
        both.T05.Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_a_b");
        both.T05.Findings[0].WhyItMatters.Should().NotContain("Drop this index rather than");
    }

    [Fact]
    public void Of_two_exact_duplicates_both_checks_report_the_unused_one_whichever_the_tie_break_would_keep()
    {
        // The unused one sorts last: T04 would report it anyway, T05 reports it, and nothing says to keep the other.
        Both loses = Run([Scanned("orders_dup_a", 2), Unused("orders_dup_b", 2)]);
        loses.T04.Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_dup_b");
        loses.T04.Note.Should().BeNull();
        loses.T05.Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_dup_b");
        loses.T05.Findings[0].WhyItMatters.Should().NotContain("Drop this index rather than");

        // The unused one sorts first, so the tie-break would keep it and report the scanned one: with T05 reporting the unused one,
        // T04 reports that one too, redundant to the scanned one (the two agree), and T05 says the other is the one it saves.
        Both wins = Run([Unused("orders_dup_a", 2), Scanned("orders_dup_b", 2)]);
        wins.T04.Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_dup_a");
        wins.T05.Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_dup_a");
        wins.T05.Findings[0].WhyItMatters.Should().Contain(Sentence("orders_dup_b"));
        wins.T04.Note.Should().Be(OneNote);
    }

    [Fact]
    public void A_key_on_the_leading_column_keeps_the_scanned_prefix_and_T05_reports_the_wider_index()
    {
        HealthIndexRow prefix = Scanned("orders_a", 2);
        HealthIndexRow wider = Unused("orders_a_b", 2, 3);
        HealthForeignKeyRow key = Key([2], ["c2"]);

        Both both = Run([prefix, wider], [key]);

        both.T05.Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_a_b");
        both.T04.Findings.Should().BeEmpty();
        both.T04.Note.Should().Be(OneNote);

        // What is left after both checks are followed still covers the key.
        ForeignKeyCoverage.Judge(key.Attributes, key.PartitionKey, [ForeignKeyCoverage.Candidate(prefix)], UnindexedForeignKeyCheck.Trailing(key, Orders))
            .Should().Be(ForeignKeyCover.Covered);
    }

    [Fact]
    public void A_withheld_window_leaves_T04_as_it_was()
    {
        Both both = Run([Scanned("orders_a", 2), Unused("orders_a_b", 2, 3)], evaluation: Evaluation(Window(TimeSpan.FromDays(3))));

        both.T05.Findings.Should().BeEmpty();
        both.T04.Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_a");
        both.T04.Note.Should().BeNull();
    }

    [Fact]
    public void An_unmeasured_window_leaves_T04_as_it_was_too()
    {
        Both both = Run([Scanned("orders_a", 2), Unused("orders_a_b", 2, 3)], evaluation: Evaluation());

        both.T05.Findings.Should().BeEmpty();
        both.T04.Findings.Should().ContainSingle().Which.Subject.Should().EndWith(".orders_a");
    }

    [Fact]
    public void An_unused_index_that_saves_two_says_so_with_the_names_in_order()
    {
        // (a) INCLUDE (b) and (a) INCLUDE (c) are each covered by the unused (a) INCLUDE (b, c), and by nothing else.
        HealthIndexRow x2 = IndexRow(Orders, "orders_x_c", 2, 4) with { KeyColumnCount = 1, Scans = 50, Bytes = 4 * 1024 * 1024 };
        HealthIndexRow x1 = IndexRow(Orders, "orders_x_b", 2, 3) with { KeyColumnCount = 1, Scans = 50, Bytes = 4 * 1024 * 1024 };
        HealthIndexRow wide = IndexRow(Orders, "orders_wide", 2, 3, 4) with { KeyColumnCount = 1, Scans = 0, Bytes = 4 * 1024 * 1024 };

        Both both = Run([x2, wide, x1]);

        HealthFinding finding = both.T05.Findings.Should().ContainSingle().Subject;
        finding.WhyItMatters.Should().EndWith(
            " Drop this index rather than orders_x_b and orders_x_c, whose keys lead this one's: T04 would call each of them redundant to this "
            + "index, so it does not report them while this one is reported here - dropping all of them would leave none for the lookups they share.");
        both.T04.Findings.Should().BeEmpty();
        both.T04.Note.Should().Be(TwoNote);
    }

    [Theory]
    [InlineData(new string[0], "")]
    [InlineData(new[] { "a" }, " Drop this index rather than a, whose keys lead this one's: T04 would call a redundant to this index, so it does not report it while this one is reported here - dropping both would leave neither for the lookups they share.")]
    [InlineData(new[] { "a", "b", "c" }, " Drop this index rather than a, b and c, whose keys lead this one's: T04 would call each of them redundant to this index, so it does not report them while this one is reported here - dropping all of them would leave none for the lookups they share.")]
    public void The_sentence_names_one_two_or_many_the_last_after_and(string[] names, string expected) =>
        UnusedIndexCheck.KeepInstead(names).Should().Be(expected);

    [Fact]
    public void The_note_counts_never_names_and_is_followed_by_the_locked_note()
    {
        Both both = Run([Scanned("orders_a", 2), Unused("orders_a_b", 2, 3)]);
        both.T04.Note.Should().NotContain("orders");

        IndexFacts[] indexes = [Index(Orders, Scanned("orders_a", 2)), Index(Orders, Unused("orders_a_b", 2, 3))];
        HealthVerdict locked = new RedundantIndexCheck().Evaluate(
            new RedundantIndexFacts(indexes)
            {
                Unused = T05Facts(indexes),
                LockedTables = new HashSet<string>(StringComparer.Ordinal) { "app.other" },
            },
            Covered());

        locked.Note.Should().Be(OneNote + " 1 table was locked for a schema change and not judged this sweep.");
    }

    [Fact]
    public void Find_never_takes_an_index_that_may_not_cover_as_a_cover()
    {
        HealthIndexRow prefix = IndexRow(Orders, "orders_a", 2);
        HealthIndexRow wider = IndexRow(Orders, "orders_a_b", 2, 3);

        IndexRedundancy.Find([prefix, wider]).Should().ContainSingle().Which.Index.Should().BeSameAs(prefix);
        IndexRedundancy.Find([prefix, wider], mayCover: static _ => true).Should().ContainSingle();
        IndexRedundancy.Find([prefix, wider], mayCover: row => !ReferenceEquals(row, wider)).Should().BeEmpty();
    }

    [Fact]
    public void Find_applies_the_duplicate_tie_break_only_when_both_may_cover()
    {
        HealthIndexRow first = IndexRow(Orders, "orders_dup_a", 2);
        HealthIndexRow last = IndexRow(Orders, "orders_dup_b", 2);

        // As today: the one whose name sorts last is reported.
        IndexRedundancy.Find([first, last]).Should().ContainSingle().Which.Index.Should().BeSameAs(last);
        IndexRedundancy.Find([first, last], mayCover: static _ => true).Should().ContainSingle().Which.Index.Should().BeSameAs(last);

        // The one that would be kept may not cover: it is reported, redundant to the other.
        RedundantIndex reported = IndexRedundancy.Find([first, last], mayCover: row => !ReferenceEquals(row, first)).Should().ContainSingle().Subject;
        reported.Index.Should().BeSameAs(first);
        reported.CoveredBy.Should().BeSameAs(last);

        // The one that would be reported may not cover: it stays reported, and the other is not.
        IndexRedundancy.Find([first, last], mayCover: row => !ReferenceEquals(row, last)).Should().ContainSingle().Which.Index.Should().BeSameAs(last);

        // Neither may cover: neither is anyone's.
        IndexRedundancy.Find([first, last], mayCover: static _ => false).Should().BeEmpty();
    }
}
