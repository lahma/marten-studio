using static DataStudio.Postgres.Tests.Tables.LintBuilders;

using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Sources;

namespace DataStudio.Postgres.Tests.Tables;

/// <summary>
/// T04, T05 and T25 judge an index built on one partition of a partitioned table, attached to none of the table's own indexes, as an index
/// of that partition (#178): its own size and scans, against the partition's own writes, and never the table's.
/// </summary>
public class PartitionIndexChecksTests
{
    private const long MiB = 1024 * 1024;

    private static readonly StudioTable Events = Host("events");

    private static HealthIndexRow OnPartition(string partition, string name, params short[] keys) =>
        IndexRow(Events, name, keys) with { PartitionSchema = "parts", Partition = partition, PartitionWrites = 500_000, Scans = 0, Bytes = 4 * MiB };

    private static IndexFacts PartIndex(HealthIndexRow row) => Index(Events, row);

    private static TableFacts Written(int leaves = 3) =>
        Table(Events, 100_000, row => row with { Kind = "p", PartitionLeaves = leaves, Inserts = 1_000_000 });

    private static HealthForeignKeyRow Key(short[] attributes, string[] columns) =>
        new(Events.Schema, Events.Table, "events_" + string.Join("_", columns) + "_fkey", attributes, columns, "app", "parent", ["id"], [], 0, true);

    private static UnusedIndexFacts Unused(IReadOnlyList<IndexFacts> own, IReadOnlyList<IndexFacts> partitions, TableFacts? table = null, params HealthForeignKeyRow[] keys) =>
        new(Now, own, [table ?? Written()], new DatabaseStatistics(Now.AddDays(-30), true, 2)) { PartitionIndexes = partitions, Keys = keys };

    // ---- T25 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void T25_reports_a_bloated_partition_index_with_the_partition_words_and_a_reindex_in_the_partitions_schema()
    {
        HealthIndexRow bloated = OnPartition("events_p1", "events_p1_by_c", 1) with { Bytes = 100 * MiB, EstimatedTuples = 1_000, KeyWidths = [4], KeyTypes = ["integer"] };

        HealthFinding finding = new BloatedIndexCheck().Evaluate(new BloatedIndexFacts([]) { PartitionIndexes = [PartIndex(bloated)] }, Evaluation()).Findings.Should().ContainSingle().Subject;

        finding.Subject.Should().Be("app.events.events_p1_by_c");
        finding.Title.Should().StartWith("Index events_p1_by_c on partition parts.events_p1 of app.events is ");
        finding.Evidence.Select(static x => x.Label).Should().StartWith(["Index", "Table", "Partition", "Size"]);
        finding.Evidence.Should().Contain(new HealthEvidence("Partition", "parts.events_p1 (an index built on this partition alone, not attached to an index of the table)"));
        finding.Remedy!.Code.Should().Be("REINDEX INDEX CONCURRENTLY \"parts\".\"events_p1_by_c\";");
        finding.GatedSchemas.Should().Equal("parts");
    }

    [Fact]
    public void T25_says_nothing_new_of_an_index_of_the_table_and_gates_a_partition_in_the_tables_own_schema_on_nothing_more()
    {
        HealthIndexRow own = IndexRow(Events, "events_by_c", 1) with { Bytes = 100 * MiB, EstimatedTuples = 1_000 };
        HealthIndexRow sameSchema = OnPartition("events_p1", "events_p1_by_c", 1) with { PartitionSchema = "app", Bytes = 100 * MiB, EstimatedTuples = 1_000 };

        IReadOnlyList<HealthFinding> findings = new BloatedIndexCheck()
            .Evaluate(new BloatedIndexFacts([Index(Events, own)]) { PartitionIndexes = [PartIndex(sameSchema)] }, Evaluation()).Findings;

        findings.Should().HaveCount(2);
        findings[0].Title.Should().StartWith("Index events_by_c on app.events is ");
        findings[0].Evidence.Select(static x => x.Label).Should().NotContain("Partition");
        findings[1].GatedSchemas.Should().BeEmpty("the partition is in the table's own schema");
    }

    [Fact]
    public void T25_judges_the_copy_attached_to_an_invalid_partitioned_index_once_and_the_invalid_parent_not_at_all()
    {
        // CREATE INDEX ... ON ONLY, halfway: the parent is invalid and holds the copies attached so far in its size.
        HealthIndexRow parent = IndexRow(Events, "events_by_c", 1) with { IsValid = false, IsPartitioned = true, Bytes = 100 * MiB, EstimatedTuples = 1_000 };
        HealthIndexRow attached = OnPartition("events_p1", "events_p1_by_c", 1) with { AttachedElsewhere = true, Bytes = 100 * MiB, EstimatedTuples = 1_000 };
        HealthIndexRow loose = OnPartition("events_p2", "events_p2_by_c", 1) with { Bytes = 1 * MiB, EstimatedTuples = 1_000 };

        IReadOnlyList<HealthFinding> findings = new BloatedIndexCheck()
            .Evaluate(new BloatedIndexFacts([Index(Events, parent)]) { PartitionIndexes = [PartIndex(attached), PartIndex(loose)] }, Evaluation()).Findings;

        findings.Should().ContainSingle("the parent is T03's, and its pages are counted on the partitions").Which.Subject.Should().Be("app.events.events_p1_by_c");
    }

    [Fact]
    public void A_partition_in_another_schema_the_source_owns_is_not_gated_and_one_outside_them_is()
    {
        IndexFacts inParts = PartIndex(OnPartition("events_p1", "events_p1_a", 1));
        IReadOnlySet<string> own = new HashSet<string>(["app", "parts"], StringComparer.Ordinal);

        TableText.GatedSchemas(inParts, own).Should().BeEmpty("the visitor may already see the schema the source owns");
        TableText.GatedSchemas(inParts, new HashSet<string>(["app"], StringComparer.Ordinal)).Should().Equal("parts");
        TableText.GatedSchemas(PartIndex(OnPartition("events_p1", "events_p1_a", 1) with { PartitionSchema = "app" }), new HashSet<string>(StringComparer.Ordinal))
            .Should().BeEmpty("the table's own schema is never added");

        // Through the checks: the read's own schemas decide.
        HealthIndexRow bloated = OnPartition("events_p1", "events_p1_by_c", 1) with { Bytes = 100 * MiB, EstimatedTuples = 1_000 };
        new BloatedIndexCheck().Evaluate(new BloatedIndexFacts([]) { PartitionIndexes = [PartIndex(bloated)], OwnSchemas = own }, Evaluation())
            .Findings.Single().GatedSchemas.Should().BeEmpty();
        new UnusedIndexCheck().Evaluate(Unused([], [PartIndex(OnPartition("events_p1", "events_p1_by_c", 1))]) with { OwnSchemas = own }, Covered())
            .Findings.Single().GatedSchemas.Should().BeEmpty();
        new RedundantIndexCheck().Evaluate(
                new RedundantIndexFacts([Index(Events, IndexRow(Events, "events_a_b", 1, 2), IndexOrigin.Declared)])
                {
                    PartitionIndexes = [PartIndex(OnPartition("events_p1", "events_p1_a", 1))],
                    OwnSchemas = own,
                },
                Evaluation())
            .Findings.Single().GatedSchemas.Should().BeEmpty();
    }

    // ---- T05 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void T05_reports_an_unscanned_partition_index_on_a_partition_with_writes_with_the_partitions_writes_and_a_drop_in_its_schema()
    {
        HealthFinding finding = new UnusedIndexCheck().Evaluate(Unused([], [PartIndex(OnPartition("events_p1", "events_p1_by_c", 1))]), Covered())
            .Findings.Should().ContainSingle().Subject;

        finding.Subject.Should().Be("app.events.events_p1_by_c");
        finding.Title.Should().Be("Index events_p1_by_c on partition parts.events_p1 of app.events has never been scanned, while the partition took 500,000 writes");
        finding.WhyItMatters.Should().Contain("every index on the partition - at most 500,000 entries into this one");
        finding.Evidence.Select(static x => x.Label).Should().StartWith(["Index", "Table", "Partition", "Size", "Index scans"]);
        finding.Evidence.Should().Contain(new HealthEvidence("Writes to the partition", "500,000 (inserts, updates and deletes)"))
            .And.NotContain(static x => x.Label == "Writes to the table");
        finding.Remedy!.Code.Should().Be("DROP INDEX CONCURRENTLY \"parts\".\"events_p1_by_c\";");
        finding.GatedSchemas.Should().Equal("parts");
    }

    [Fact]
    public void T05_skips_a_partition_index_whose_partition_has_few_writes_though_the_table_has_many_and_one_with_no_count()
    {
        UnusedIndexCheck check = new();

        check.Evaluate(Unused([], [PartIndex(OnPartition("events_p1", "events_p1_by_c", 1) with { PartitionWrites = UnusedIndexCheck.MinWrites - 1 })]), Covered())
            .Findings.Should().BeEmpty("the table took a million writes, the partition under the line");
        check.Evaluate(Unused([], [PartIndex(OnPartition("events_p1", "events_p1_by_c", 1) with { PartitionWrites = null })]), Covered())
            .Findings.Should().BeEmpty();
        check.Evaluate(Unused([], [PartIndex(OnPartition("events_p1", "events_p1_by_c", 1) with { PartitionWrites = UnusedIndexCheck.MinWrites })]), Covered())
            .Findings.Should().ContainSingle();
    }

    [Fact]
    public void T05_never_reports_a_partition_index_attached_to_a_partitioned_index_and_does_not_count_it()
    {
        HealthVerdict verdict = new UnusedIndexCheck().Evaluate(
            Unused([], [PartIndex(OnPartition("events_p1", "events_p1_by_c", 1) with { AttachedElsewhere = true })], null, Key([1], ["c1"])),
            Covered());

        verdict.Findings.Should().BeEmpty("it cannot be dropped alone");
        verdict.Note.Should().BeNull("and it is not counted as kept for a key either");
    }

    [Fact]
    public void T05_keeps_a_partition_index_that_is_its_partitions_only_cover_of_a_key_and_reports_it_when_the_table_covers_the_key()
    {
        HealthForeignKeyRow key = Key([2], ["parent_id"]);
        IndexFacts only = PartIndex(OnPartition("events_p1", "events_p1_parent_id", 2));

        HealthVerdict kept = new UnusedIndexCheck().Evaluate(Unused([], [only], null, key), Covered());
        kept.Findings.Should().BeEmpty();
        kept.Note.Should().Contain("1 index nothing has scanned is not reported");

        // The table's own valid index leads with the key as well: the partition's copy of it covers p1, and this one adds nothing.
        IndexFacts covering = Index(Events, IndexRow(Events, "events_parent_id", 2), IndexOrigin.Declared);
        new UnusedIndexCheck().Evaluate(Unused([covering], [only], null, key), Covered()).Findings.Should().ContainSingle()
            .Which.Subject.Should().Be("app.events.events_p1_parent_id");
    }

    [Fact]
    public void T05_judges_a_partition_index_against_its_own_partition_never_another()
    {
        HealthForeignKeyRow key = Key([2], ["parent_id"]);

        // p2's index covers p2 only: p1's index is still p1's only cover, and p2's likewise.
        HealthVerdict verdict = new UnusedIndexCheck().Evaluate(
            Unused([], [PartIndex(OnPartition("events_p1", "events_p1_parent_id", 2)), PartIndex(OnPartition("events_p2", "events_p2_parent_id", 2))], null, key),
            Covered());

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().Contain("2 indexes nothing has scanned are not reported");
    }

    [Fact]
    public void T05_keeps_the_tables_own_unscanned_index_when_a_partition_would_lose_the_keys_cover_without_it()
    {
        HealthForeignKeyRow key = Key([2], ["parent_id"]);
        IndexFacts own = Index(Events, IndexRow(Events, "events_parent_id", 2) with { Scans = 0, Bytes = 4 * MiB }, IndexOrigin.Declared);

        // Two leaves, one with an index of its own: the other is covered by the table's index alone.
        HealthVerdict kept = new UnusedIndexCheck().Evaluate(
            Unused([own], [PartIndex(OnPartition("events_p1", "events_p1_parent_id", 2) with { Scans = 5 })], Written(2), key),
            Covered());

        kept.Findings.Should().BeEmpty("partition events_p2 would have no index leading with the key");
        kept.Note.Should().Contain("1 index nothing has scanned is not reported");

        // Every leaf has an index of its own: the table's no longer serves any partition, and is reported.
        new UnusedIndexCheck().Evaluate(
                Unused([own], [PartIndex(OnPartition("events_p1", "events_p1_parent_id", 2) with { Scans = 5 }), PartIndex(OnPartition("events_p2", "events_p2_parent_id", 2) with { Scans = 5 })], Written(2), key),
                Covered())
            .Findings.Should().ContainSingle().Which.Subject.Should().Be("app.events.events_parent_id");
    }

    [Fact]
    public void T05_reports_only_the_unattached_index_of_a_half_done_ON_ONLY_build_and_names_nothing_twice()
    {
        HealthIndexRow parent = IndexRow(Events, "events_by_c", 1) with { IsValid = false, IsPartitioned = true, Scans = 0, Bytes = 8 * MiB };
        HealthIndexRow attached = OnPartition("events_p1", "events_p1_by_c", 1) with { AttachedElsewhere = true };
        HealthIndexRow loose = OnPartition("events_p2", "events_p2_by_c", 1);

        HealthVerdict verdict = new UnusedIndexCheck().Evaluate(Unused([Index(Events, parent)], [PartIndex(attached), PartIndex(loose)]), Covered());

        verdict.Findings.Should().ContainSingle("the invalid parent is T03's and the attached copy cannot be dropped alone")
            .Which.Subject.Should().Be("app.events.events_p2_by_c");
    }

    [Fact]
    public void T05_sights_an_index_built_on_a_partition_like_any_other_so_a_young_one_is_not_judged_at_once()
    {
        HealthIndexRow young = OnPartition("events_p1", "events_p1_by_c", 1) with { Oid = 4242, RowXid = 900, SnapshotHorizon = 1_000 };
        UnusedIndexFacts facts = Unused([], [PartIndex(young)]) with { PreviousHorizon = 800 };

        // Without the sighting a partition index that appeared since the last sweep would be judged on the counters' whole window.

        new UnusedIndexCheck().Sample(facts).Where(static x => x.Remembered).Select(static x => x.Series).Should().Equal(UnusedIndexCheck.WatchSeries + "4242");
    }

    // ---- T04 ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void T04_reports_a_partition_index_a_valid_index_of_the_table_covers_and_names_the_tables_copy_on_the_partition()
    {
        IndexFacts own = Index(Events, IndexRow(Events, "events_a_b", 1, 2), IndexOrigin.Declared);
        IndexFacts onPartition = PartIndex(OnPartition("events_p1", "events_p1_a", 1) with { Scans = 3 });

        HealthFinding finding = new RedundantIndexCheck().Evaluate(new RedundantIndexFacts([own]) { PartitionIndexes = [onPartition] }, Evaluation())
            .Findings.Should().ContainSingle().Subject;

        finding.Subject.Should().Be("app.events.events_p1_a");
        finding.Title.Should().Be("Index events_p1_a on partition parts.events_p1 of app.events is redundant: events_a_b already answers every lookup it answers");
        finding.WhyItMatters.Should().Contain("The index is a leading prefix of events_a_b (its copy on this partition)'s keys");
        finding.Evidence.Select(static x => x.Label).Should().StartWith(["Index", "Covered by", "Table", "Partition", "How"]);
        finding.Evidence.Should().Contain(new HealthEvidence("Covered by", "events_a_b"));
        finding.Remedy!.Code.Should().Be("-- \"events_a_b\" already does this index's whole job:\nDROP INDEX CONCURRENTLY \"parts\".\"events_p1_a\";");
    }

    /// <summary>V2ST: the read gives a partition row its own constraint, and T04 words it as the partition's, with no statement to run.</summary>
    [Fact]
    public void T04_words_a_partition_indexs_constraint_as_the_partitions_own_with_no_remedy_sql()
    {
        IndexFacts own = Index(Events, IndexRow(Events, "events_k_pk_key", 1, 2) with { IsUnique = true, ConstraintName = "events_k_pk_key" }, IndexOrigin.Declared);
        IndexFacts onPartition = PartIndex(OnPartition("events_p1", "p1_local", 1, 2) with { IsUnique = true, ConstraintName = "p1_local" });

        HealthFinding finding = new RedundantIndexCheck().Evaluate(new RedundantIndexFacts([own]) { PartitionIndexes = [onPartition] }, Evaluation())
            .Findings.Should().ContainSingle().Subject;

        finding.Subject.Should().Be("app.events.p1_local");
        finding.WhyItMatters.Should().Contain(" It backs the constraint p1_local, so Postgres refuses DROP INDEX: ALTER TABLE parts.events_p1 DROP CONSTRAINT p1_local removes the constraint and its index, ");
        finding.Remedy.Should().BeNull("a constraint's index is never offered a DROP INDEX statement");
    }

    /// <summary>V2ST: a foreign key that references the partition directly counts on the partition's index, and T04 never reports such an index.</summary>
    [Fact]
    public void T04_never_reports_a_partition_index_a_foreign_key_into_the_partition_depends_on()
    {
        IndexFacts own = Index(Events, IndexRow(Events, "events_k_pk_key", 1, 2) with { IsUnique = true }, IndexOrigin.Declared);

        new RedundantIndexCheck().Evaluate(
                new RedundantIndexFacts([own]) { PartitionIndexes = [PartIndex(OnPartition("events_p1", "p1_k", 1, 2) with { IsUnique = true, ReferencingKeys = 1 })] },
                Evaluation())
            .Findings.Should().BeEmpty("a foreign key depends on it");

        new RedundantIndexCheck().Evaluate(
                new RedundantIndexFacts([own]) { PartitionIndexes = [PartIndex(OnPartition("events_p1", "p1_k", 1, 2) with { IsUnique = true })] },
                Evaluation())
            .Findings.Should().ContainSingle("the same index with no key depending on it is reported");
    }

    [Fact]
    public void T04_never_reports_a_table_index_because_of_a_partitions_which_covers_one_partition_only()
    {
        IndexFacts own = Index(Events, IndexRow(Events, "events_a", 1), IndexOrigin.Declared);
        IndexFacts wider = PartIndex(OnPartition("events_p1", "events_p1_a_b", 1, 2));

        new RedundantIndexCheck().Evaluate(new RedundantIndexFacts([own]) { PartitionIndexes = [wider] }, Evaluation()).Findings.Should().BeEmpty();
    }

    [Fact]
    public void T04_reports_one_of_two_identical_indexes_of_one_partition_by_its_own_choice_and_none_across_partitions()
    {
        IndexFacts first = PartIndex(OnPartition("events_p1", "events_p1_a", 1));
        IndexFacts second = PartIndex(OnPartition("events_p1", "events_p1_a_again", 1));

        HealthFinding finding = new RedundantIndexCheck().Evaluate(new RedundantIndexFacts([]) { PartitionIndexes = [first, second] }, Evaluation())
            .Findings.Should().ContainSingle().Subject;

        finding.Subject.Should().Be("app.events.events_p1_a_again", "of two equals the one whose name sorts last goes");
        finding.WhyItMatters.Should().NotContain("its copy on this partition");

        new RedundantIndexCheck().Evaluate(
                new RedundantIndexFacts([]) { PartitionIndexes = [first, PartIndex(OnPartition("events_p2", "events_p2_a_b", 1, 2))] }, Evaluation())
            .Findings.Should().BeEmpty("an index of one partition covers that partition only");
    }

    [Fact]
    public void T04_never_reports_an_attached_partition_index_but_lets_it_cover_one_built_alone()
    {
        IndexFacts attached = PartIndex(OnPartition("events_p1", "events_p1_a_b", 1, 2) with { AttachedElsewhere = true });
        IndexFacts narrower = PartIndex(OnPartition("events_p1", "events_p1_a", 1));

        HealthFinding finding = new RedundantIndexCheck().Evaluate(new RedundantIndexFacts([]) { PartitionIndexes = [attached, narrower] }, Evaluation())
            .Findings.Should().ContainSingle().Subject;
        finding.Subject.Should().Be("app.events.events_p1_a");

        // The same two, the narrower attached: it cannot be dropped alone, so nothing is reported.
        new RedundantIndexCheck().Evaluate(
                new RedundantIndexFacts([]) { PartitionIndexes = [PartIndex(OnPartition("events_p1", "events_p1_a", 1) with { AttachedElsewhere = true }), PartIndex(OnPartition("events_p1", "events_p1_a_b", 1, 2))] },
                Evaluation())
            .Findings.Should().BeEmpty();

        // Two exact duplicates, one attached: the one that can go is reported whatever the names say.
        new RedundantIndexCheck().Evaluate(
                new RedundantIndexFacts([]) { PartitionIndexes = [PartIndex(OnPartition("events_p1", "events_p1_z", 1) with { AttachedElsewhere = true }), PartIndex(OnPartition("events_p1", "events_p1_a", 1))] },
                Evaluation())
            .Findings.Should().ContainSingle().Which.Subject.Should().Be("app.events.events_p1_a");
    }

    [Fact]
    public void T04_does_not_take_an_invalid_parent_for_a_cover_nor_report_it_and_names_nothing_of_the_half_done_build_twice()
    {
        HealthIndexRow parent = IndexRow(Events, "events_a", 1) with { IsValid = false, IsPartitioned = true };
        IndexFacts attached = PartIndex(OnPartition("events_p1", "events_p1_a", 1) with { AttachedElsewhere = true });
        IndexFacts loose = PartIndex(OnPartition("events_p2", "events_p2_a", 1));

        new RedundantIndexCheck().Evaluate(new RedundantIndexFacts([Index(Events, parent)]) { PartitionIndexes = [attached, loose] }, Evaluation())
            .Findings.Should().BeEmpty("the invalid parent is no one's cover, and it is T03's");

        // A valid parent: the copy on p1 is attached and stays, the one built alone on p2 duplicates it and is reported.
        HealthIndexRow valid = parent with { IsValid = true };
        new RedundantIndexCheck().Evaluate(new RedundantIndexFacts([Index(Events, valid)]) { PartitionIndexes = [loose] }, Evaluation())
            .Findings.Should().ContainSingle().Which.Subject.Should().Be("app.events.events_p2_a");
    }

    [Fact]
    public void T04_and_T05_judge_together_for_a_partition_index_too()
    {
        // (a) is scanned and built alone on p1; (a, b) is the table's own, never scanned and big: T05 reports (a, b), so it is not (a)'s cover.
        IndexFacts own = Index(Events, IndexRow(Events, "events_a_b", 1, 2) with { Scans = 0, Bytes = 4 * MiB }, IndexOrigin.Declared);
        IndexFacts onPartition = PartIndex(OnPartition("events_p1", "events_p1_a", 1) with { Scans = 9 });
        UnusedIndexFacts selection = Unused([own], [onPartition]);

        HealthVerdict t04 = new RedundantIndexCheck().Evaluate(new RedundantIndexFacts([own]) { PartitionIndexes = [onPartition], Unused = selection }, Covered());
        t04.Findings.Should().BeEmpty("T05 reports the table's (a, b); dropping both would leave no index on a");
        t04.Note.Should().Contain("1 index another covers is not reported");
    }

    [Fact]
    public void An_invalid_own_index_is_judged_by_none_of_the_three()
    {
        HealthIndexRow invalid = IndexRow(Events, "events_by_c", 1) with { IsValid = false, IsPartitioned = true, Scans = 0, Bytes = 100 * MiB, EstimatedTuples = 1_000 };
        IndexFacts parent = Index(Events, invalid);

        new RedundantIndexCheck().Evaluate(new RedundantIndexFacts([parent, Index(Events, IndexRow(Events, "events_by_c_twin", 1))]), Evaluation()).Findings.Should().BeEmpty();
        new UnusedIndexCheck().Evaluate(Unused([parent], []), Covered()).Findings.Should().BeEmpty();
        new BloatedIndexCheck().Evaluate(new BloatedIndexFacts([parent]), Evaluation()).Findings.Should().BeEmpty();
    }
}
