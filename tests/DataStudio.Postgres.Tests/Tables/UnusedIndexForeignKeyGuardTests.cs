using static DataStudio.Postgres.Tests.Tables.LintBuilders;

using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Sources;

namespace DataStudio.Postgres.Tests.Tables;

/// <summary>T05 never reports an index whose removal would leave a foreign key less covered, at any table size.</summary>
public class UnusedIndexForeignKeyGuardTests
{
    private const string OneKept =
        "1 index nothing has scanned is not reported: a foreign key's lookup reads it when a referenced row is deleted or its key changes.";

    private static HealthForeignKeyRow Key(StudioTable table, short[] attributes, string[] columns, string referencedTable = "parent", short[]? partitionKey = null) =>
        new(table.Schema, table.Table, table.Table + "_" + string.Join("_", columns) + "_fkey", attributes, columns, "app", referencedTable, ["id"], partitionKey ?? [], 0, true);

    private static HealthIndexRow Unscanned(StudioTable table, string name, params short[] keys) =>
        IndexRow(table, name, keys) with { Scans = 0, Bytes = 4 * 1024 * 1024 };

    private static TableFacts Written(StudioTable table) => Table(table, 100_000, row => row with { Inserts = 1_000_000 });

    private static HealthVerdict Run(StudioTable table, IReadOnlyList<HealthForeignKeyRow> keys, params HealthIndexRow[] rows) =>
        new UnusedIndexCheck().Evaluate(
            new UnusedIndexFacts(Now, [.. rows.Select(x => Index(table, x))], [Written(table)], new DatabaseStatistics(Now.AddDays(-30), true, 2)) { Keys = keys },
            Covered());

    [Fact]
    public void An_index_that_is_the_only_cover_of_a_key_is_kept_and_counted_never_named()
    {
        StudioTable child = Host("child");

        HealthVerdict verdict = Run(child, [Key(child, [2], ["parent_id"])], Unscanned(child, "child_parent_id_idx", 2));

        verdict.Findings.Should().BeEmpty("dropping it would make T15 report the key");
        verdict.Note.Should().Be(OneKept).And.NotContain("child_parent_id_idx").And.NotContain("child");
    }

    [Fact]
    public void An_unscanned_index_that_serves_a_key_only_in_another_collation_is_not_kept_by_the_guard()
    {
        StudioTable child = Host("child");

        // (code COLLATE "C") on a column of the default collation: the lookup cannot use it, so dropping it changes nothing for the key.
        HealthIndexRow inC = Unscanned(child, "child_code_c", 2) with { Collations = [950], KeyColumnCollations = [100] };

        HealthVerdict verdict = Run(child, [Key(child, [2], ["code"])], inC);

        verdict.Findings.Should().ContainSingle().Which.Subject.Should().Be("app.child.child_code_c");
        verdict.Note.Should().BeNull();

        HealthIndexRow own = Unscanned(child, "child_code", 2) with { Collations = [100], KeyColumnCollations = [100] };
        Run(child, [Key(child, [2], ["code"])], own).Findings.Should().BeEmpty("an index in the column's own collation is the key's cover");
    }

    [Fact]
    public void An_index_on_a_column_the_lookup_casts_is_not_kept_by_the_guard_but_one_on_another_column_of_the_key_is()
    {
        StudioTable child = Host("child");
        HealthForeignKeyRow cast = Key(child, [2], ["parent_id"]) with { CastAttributes = [2], CastTypes = ["numeric"] };

        Run(child, [cast], Unscanned(child, "child_parent_id_idx", 2)).Findings.Should().ContainSingle("no index on a cast column serves the key, so none is kept for it");

        HealthForeignKeyRow pair = Key(child, [2, 3], ["region", "parent_id"]) with { CastAttributes = [3], CastTypes = ["numeric"] };
        Run(child, [pair], Unscanned(child, "child_region_idx", 2)).Findings.Should().BeEmpty("it narrows the lookup (Partly), and dropping it would make it None");
    }

    [Fact]
    public void The_same_index_without_a_key_is_reported()
    {
        StudioTable child = Host("child");

        HealthVerdict verdict = Run(child, [], Unscanned(child, "child_parent_id_idx", 2));

        verdict.Findings.Should().ContainSingle().Which.Subject.Should().Be("app.child.child_parent_id_idx");
        verdict.Note.Should().BeNull();
    }

    [Fact]
    public void A_table_far_below_T15s_size_line_still_keeps_the_index()
    {
        StudioTable child = Host("child");
        TableFacts tiny = Table(child, 8192, row => row with { Inserts = 1_000_000 });

        new UnusedIndexCheck().Evaluate(
                new UnusedIndexFacts(Now, [Index(child, Unscanned(child, "child_parent_id_idx", 2))], [tiny], new DatabaseStatistics(Now.AddDays(-30), true, 2))
                {
                    Keys = [Key(child, [2], ["parent_id"])],
                },
                Covered())
            .Findings.Should().BeEmpty("T15's 8 MiB line decides whether T15 speaks, not whether the index is needed");
    }

    [Fact]
    public void An_index_another_index_also_covers_the_key_with_is_reported()
    {
        StudioTable child = Host("child");
        HealthIndexRow other = IndexRow(child, "child_parent_id_other", 2);

        HealthVerdict verdict = Run(child, [Key(child, [2], ["parent_id"])], Unscanned(child, "child_parent_id_idx", 2), other);

        verdict.Findings.Should().ContainSingle().Which.Subject.Should().Be("app.child.child_parent_id_idx");
        verdict.Note.Should().BeNull();
    }

    [Fact]
    public void Two_unscanned_indexes_that_cover_one_key_report_the_narrower_and_keep_the_wider()
    {
        StudioTable child = Host("child");

        HealthVerdict verdict = Run(
            child,
            [Key(child, [2], ["parent_id"])],
            Unscanned(child, "child_parent_created", 2, 4),
            Unscanned(child, "child_parent", 2));

        verdict.Findings.Should().ContainSingle().Which.Subject.Should().Be("app.child.child_parent", "the narrower is the one T04 calls redundant");
        verdict.Note.Should().Be(OneKept, "the wider one now serves the key alone");
    }

    [Fact]
    public void The_order_of_the_facts_does_not_decide_which_of_two_covers_is_kept_and_equal_widths_go_by_size_then_name()
    {
        StudioTable child = Host("child");
        HealthIndexRow small = Unscanned(child, "child_a", 2) with { Bytes = 2 * 1024 * 1024 };
        HealthIndexRow large = Unscanned(child, "child_b", 2) with { Bytes = 6 * 1024 * 1024 };

        // The largest goes first: it is the one reported, and the smaller is kept as the key's cover.
        Run(child, [Key(child, [2], ["parent_id"])], small, large).Findings.Should().ContainSingle().Which.Subject.Should().Be("app.child.child_b");
        Run(child, [Key(child, [2], ["parent_id"])], large, small).Findings.Should().ContainSingle().Which.Subject.Should().Be("app.child.child_b");

        // Equal size: by name.
        HealthIndexRow first = Unscanned(child, "child_a", 2);
        HealthIndexRow second = Unscanned(child, "child_b", 2);
        Run(child, [Key(child, [2], ["parent_id"])], second, first).Findings.Should().ContainSingle().Which.Subject.Should().Be("app.child.child_a");
    }

    [Fact]
    public void Two_unscanned_indexes_that_each_partly_cover_a_key_only_one_goes()
    {
        StudioTable child = Host("child");

        HealthVerdict verdict = Run(
            child,
            [Key(child, [2, 3], ["region", "parent_id"])],
            Unscanned(child, "child_region", 2),
            Unscanned(child, "child_parent", 3));

        // Dropping the first leaves the other, Partly, as it was; dropping both would leave None.
        verdict.Findings.Should().ContainSingle("only one of the two may go, or the key is uncovered");
        verdict.Note.Should().Be(OneKept);
    }

    [Fact]
    public void Two_unscanned_indexes_each_serving_a_key_of_its_own_are_both_kept()
    {
        StudioTable child = Host("child");

        HealthVerdict verdict = Run(
            child,
            [Key(child, [2], ["parent_id"]), Key(child, [3], ["owner_id"])],
            Unscanned(child, "child_parent", 2),
            Unscanned(child, "child_owner", 3));

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().StartWith("2 indexes nothing has scanned are not reported:");
    }

    [Fact]
    public void An_index_whose_removal_turns_partly_covered_into_uncovered_is_kept()
    {
        StudioTable child = Host("child");

        // (region) narrows the key (region, parent_id): Partly. Without it, None.
        Run(child, [Key(child, [2, 3], ["region", "parent_id"])], Unscanned(child, "child_region_idx", 2)).Findings
            .Should().BeEmpty();

        // With a covering index too, the narrowing one only goes from Covered to Covered: reported.
        Run(child, [Key(child, [2, 3], ["region", "parent_id"])], Unscanned(child, "child_region_idx", 2), IndexRow(child, "child_both", 2, 3)).Findings
            .Should().ContainSingle();
    }

    [Fact]
    public void A_covering_index_is_kept_when_the_other_one_only_narrows_the_key()
    {
        StudioTable child = Host("child");

        HealthVerdict verdict = Run(child, [Key(child, [2, 3], ["region", "parent_id"])], Unscanned(child, "child_both", 2, 3), IndexRow(child, "child_region", 2));

        verdict.Findings.Should().BeEmpty("without it the key falls from Covered to Partly");
        verdict.Note.Should().Be(OneKept);
    }

    [Fact]
    public void The_trailing_tenant_column_path_keeps_the_index_on_the_rest()
    {
        StudioTable orders = Host("orders") with { TrailingKeyColumns = ["tenant_id"] };

        HealthVerdict verdict = Run(orders, [Key(orders, [3, 4], ["customer_id", "tenant_id"])], Unscanned(orders, "orders_idx_customer_id", 3));

        verdict.Findings.Should().BeEmpty("the key is Covered through customer_id alone, and without the index it is None");
        verdict.Note.Should().Be(OneKept);
    }

    [Fact]
    public void A_key_into_a_table_the_studio_may_not_name_still_protects_its_index_and_names_nothing()
    {
        StudioTable child = Host("child");

        HealthVerdict verdict = Run(child, [Key(child, [2], ["secret_id"], "mt_doc_secret")], Unscanned(child, "child_secret_idx", 2));

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().Be(OneKept).And.NotContainEquivalentOf("secret");
    }

    [Fact]
    public void Several_kept_indexes_are_counted_and_the_locked_note_follows()
    {
        StudioTable child = Host("child");
        StudioTable line = Host("line");
        HealthIndexRow a = Unscanned(child, "child_parent_idx", 2);
        HealthIndexRow b = Unscanned(line, "line_parent_idx", 2);

        HealthVerdict verdict = new UnusedIndexCheck().Evaluate(
            new UnusedIndexFacts(Now, [Index(child, a), Index(line, b)], [Written(child), Written(line)], new DatabaseStatistics(Now.AddDays(-30), true, 2))
            {
                Keys = [Key(child, [2], ["parent_id"]), Key(line, [2], ["parent_id"])],
                LockedTables = new HashSet<string>(StringComparer.Ordinal) { "app.other" },
            },
            Covered());

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().Be(
            "2 indexes nothing has scanned are not reported: a foreign key's lookup reads each when a referenced row is deleted or its key changes. "
            + "1 table was locked for a schema change and not judged this sweep.");
    }

    [Fact]
    public void The_count_stays_on_a_verdict_that_has_findings_too()
    {
        StudioTable child = Host("child");

        HealthVerdict verdict = Run(child, [Key(child, [2], ["parent_id"])], Unscanned(child, "child_parent_id_idx", 2), Unscanned(child, "child_note_idx", 5));

        verdict.Findings.Should().ContainSingle().Which.Subject.Should().Be("app.child.child_note_idx");
        verdict.Note.Should().Be(OneKept);
    }
}
