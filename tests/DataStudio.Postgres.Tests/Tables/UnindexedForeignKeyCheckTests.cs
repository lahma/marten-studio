using static DataStudio.Postgres.Tests.Tables.LintBuilders;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Sources;

namespace DataStudio.Postgres.Tests.Tables;

/// <summary>T15 over plain Postgres tables: the size line, the rule, a library's exemption, a locked table, and the remedy's quoting.</summary>
public class UnindexedForeignKeyCheckTests
{
    private const long Large = 10L * 1024 * 1024;

    private static HealthForeignKeyRow Key(StudioTable table, string name, short[] attributes, string[] columns, string referencedSchema = "app", string referencedTable = "parent", short[]? partitionKey = null, long? deletes = 1_234) =>
        new(table.Schema, table.Table, name, attributes, columns, referencedSchema, referencedTable, ["id"], partitionKey ?? [], deletes, true);

    private static UnindexedForeignKeyFacts Facts(StudioTable table, long heapBytes, IReadOnlyList<HealthForeignKeyRow> keys, params IndexFacts[] indexes) =>
        new([Table(table, heapBytes)], [table, Host("parent")], keys, indexes);

    [Fact]
    public void A_key_an_index_leads_with_part_of_is_info_that_says_the_lookup_is_narrowed_not_a_whole_table_read()
    {
        StudioTable child = Host("child");
        HealthFinding finding = new UnindexedForeignKeyCheck().Evaluate(
                Facts(child, Large, [Key(child, "child_region_parent_fkey", [2, 3], ["region", "parent_id"])], Index(child, IndexRow(child, "child_by_region", 2))),
                Evaluation())
            .Findings.Single();

        finding.Severity.Should().Be(HealthSeverity.Info, "W5-B1 review F1: an index on some of the key narrows the lookup");
        finding.Variant.Should().Be(UnindexedForeignKeyCheck.PartlyCoveredVariant);
        finding.Title.Should().EndWith("is only partly covered by an index");
        finding.WhyItMatters.Should().Contain("the index child_by_region leads with only some of (region, parent_id)")
            .And.Contain("narrower than the whole table").And.NotContain("reads the whole table");
        finding.Evidence.Should().Contain(new HealthEvidence("Narrowed by", "child_by_region (c2)"));
        finding.Remedy!.Code.Should().Be("CREATE INDEX CONCURRENTLY ON \"app\".\"child\" (\"region\", \"parent_id\");");
    }

    [Fact]
    public void An_index_in_another_collation_than_the_columns_leaves_the_key_uncovered_and_is_never_named_as_narrowing_it()
    {
        StudioTable child = Host("child");
        HealthIndexRow inC = IndexRow(child, "child_code_c", 2) with { Collations = [950], KeyColumnCollations = [100] };
        HealthIndexRow own = IndexRow(child, "child_code_own", 2) with { Collations = [100], KeyColumnCollations = [100] };

        HealthFinding uncovered = new UnindexedForeignKeyCheck().Evaluate(
                Facts(child, Large, [Key(child, "child_code_fkey", [2], ["code"])], Index(child, inC)),
                Evaluation())
            .Findings.Single();

        uncovered.Variant.Should().Be(UnindexedForeignKeyCheck.UncoveredVariant);
        uncovered.Caveat.Should().Contain("built in each column's own collation (an index in another collation is not used), on columns the lookup compares as they are "
            + "(one it casts, such as an integer column pointing at numeric, can use no index on the column); on a partitioned table");

        new UnindexedForeignKeyCheck().Evaluate(
                Facts(child, Large, [Key(child, "child_code_fkey", [2], ["code"])], Index(child, own)),
                Evaluation())
            .Findings.Should().BeEmpty();

        // (region, code) with the (code COLLATE "C") index: not named as narrowing; the one in the column's collation is.
        HealthFinding pair = new UnindexedForeignKeyCheck().Evaluate(
                Facts(child, Large, [Key(child, "child_pair_fkey", [2, 3], ["code", "region"])], Index(child, inC), Index(child, own with { Name = "child_code_own2" })),
                Evaluation())
            .Findings.Single();

        pair.Variant.Should().Be(UnindexedForeignKeyCheck.PartlyCoveredVariant);
        pair.Evidence.Should().Contain(new HealthEvidence("Narrowed by", "child_code_own2 (c2)"));
    }

    [Fact]
    public void A_key_whose_lookup_casts_its_column_says_what_it_compares_has_no_remedy_and_says_what_would_serve_it()
    {
        StudioTable child = Host("child");
        HealthForeignKeyRow key = Key(child, "child_parent_id_fkey", [2], ["parent_id"]) with { CastAttributes = [2], CastTypes = ["numeric"] };

        HealthFinding finding = new UnindexedForeignKeyCheck().Evaluate(
                Facts(child, Large, [key], Index(child, IndexRow(child, "child_parent_id_idx", 2))),
                Evaluation())
            .Findings.Single();

        finding.Variant.Should().Be(UnindexedForeignKeyCheck.UncoveredVariant);
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.WhyItMatters.Should().Contain(
                "and the lookup compares parent_id as numeric - the type of the column it references - so no index on parent_id serves it: "
                + "that lookup reads the whole table, 10.0 MiB of it, once per row deleted. A join from the referenced table on the key reads it whole too.")
            .And.EndWith(" An index on what the lookup compares serves it - (parent_id::numeric) for each cast column - and so does giving parent_id "
                + "the referenced column's type, after which an index on the column serves it.");
        finding.Evidence.Select(static x => x.Label).Should().Equal("Foreign key", "Columns", "Compared as", "References", "Table", "Table size", "Deletes from the referenced table");
        finding.Evidence.Should().Contain(new HealthEvidence("Compared as", "parent_id as numeric (the lookup casts it to the referenced column's type)"));
        finding.Remedy.Should().BeNull("an index on the column does not serve the lookup");
    }

    [Fact]
    public void Two_cast_columns_are_listed_as_a_sentence_and_the_clause_is_plural()
    {
        StudioTable child = Host("child");
        HealthForeignKeyRow key = Key(child, "child_pair_fkey", [2, 3], ["a", "b"]) with { CastAttributes = [2, 3], CastTypes = ["numeric", "double precision"] };

        HealthFinding finding = new UnindexedForeignKeyCheck().Evaluate(Facts(child, Large, [key]), Evaluation()).Findings.Single();

        finding.WhyItMatters.Should().Contain("and the lookup compares a as numeric and b as double precision - the types of the columns they reference - so no index on those columns serves it: ");
        finding.Remedy.Should().BeNull();
    }

    [Fact]
    public void A_partly_covered_key_with_a_cast_column_adds_the_sentence_and_still_has_no_remedy()
    {
        StudioTable child = Host("child");
        HealthForeignKeyRow key = Key(child, "child_pair_fkey", [2, 3], ["region", "parent_id"]) with { CastAttributes = [3], CastTypes = ["numeric"] };

        HealthFinding finding = new UnindexedForeignKeyCheck().Evaluate(
                Facts(child, Large, [key], Index(child, IndexRow(child, "child_region_idx", 2, 3))),
                Evaluation())
            .Findings.Single();

        finding.Variant.Should().Be(UnindexedForeignKeyCheck.PartlyCoveredVariant);
        finding.WhyItMatters.Should().Contain("once per row deleted. It compares parent_id as numeric, as the referenced column's type, which no index on the column serves.");
        finding.Evidence.Should().Contain(new HealthEvidence("Narrowed by", "child_region_idx (c2, c3)"));
        finding.Remedy.Should().BeNull();
    }

    [Fact]
    public void A_partial_index_on_IS_NOT_NULL_of_the_key_leaves_it_covered_and_quiet()
    {
        StudioTable child = Host("child");
        HealthIndexRow partial = IndexRow(child, "child_parent_id_notnull", 2) with { IsPartial = true, NotNullColumns = [2] };

        new UnindexedForeignKeyCheck().Evaluate(
                Facts(child, Large, [Key(child, "child_parent_id_fkey", [2], ["parent_id"])], Index(child, partial)),
                Evaluation())
            .Findings.Should().BeEmpty("#177: the lookup's strict = implies parent_id IS NOT NULL, so the partial index serves it");
    }

    [Fact]
    public void A_partly_covered_key_names_the_partial_IS_NOT_NULL_index_that_narrows_it()
    {
        StudioTable child = Host("child");
        HealthIndexRow partial = IndexRow(child, "child_region_notnull", 2) with { IsPartial = true, NotNullColumns = [2] };

        HealthFinding finding = new UnindexedForeignKeyCheck().Evaluate(
                Facts(child, Large, [Key(child, "child_region_parent_fkey", [2, 3], ["region", "parent_id"])], Index(child, partial)),
                Evaluation())
            .Findings.Single();

        finding.Variant.Should().Be(UnindexedForeignKeyCheck.PartlyCoveredVariant);
        finding.Evidence.Should().Contain(new HealthEvidence("Narrowed by", "child_region_notnull (c2)"));
    }

    [Fact]
    public void An_index_with_any_other_predicate_leaves_the_key_uncovered_and_is_not_named_as_narrowing_it()
    {
        StudioTable child = Host("child");
        HealthIndexRow notDeleted = IndexRow(child, "child_parent_live", 2) with { IsPartial = true };
        HealthIndexRow elsewhere = IndexRow(child, "child_parent_other_notnull", 2) with { IsPartial = true, NotNullColumns = [5] };

        foreach (HealthIndexRow row in new[] { notDeleted, elsewhere })
        {
            HealthFinding finding = new UnindexedForeignKeyCheck().Evaluate(
                    Facts(child, Large, [Key(child, "child_parent_id_fkey", [2], ["parent_id"])], Index(child, row)),
                    Evaluation())
                .Findings.Single();

            finding.Variant.Should().Be(UnindexedForeignKeyCheck.UncoveredVariant);
            finding.Severity.Should().Be(HealthSeverity.Warning);
            finding.Caveat.Should().Contain("not partial unless its predicate only tests the key's own columns for IS NOT NULL");
        }
    }

    [Fact]
    public void A_key_whose_trailing_column_the_source_names_is_covered_by_an_index_on_the_rest()
    {
        // A conjoined Marten table's ForeignKey<TRef>: (customer_id, tenant_id), indexed on customer_id alone.
        StudioTable orders = Host("orders") with { TrailingKeyColumns = ["tenant_id"] };
        HealthForeignKeyRow key = Key(orders, "orders_customer_id_tenant_id_fkey", [3, 4], ["customer_id", "tenant_id"]);

        new UnindexedForeignKeyCheck().Evaluate(Facts(orders, Large, [key], Index(orders, IndexRow(orders, "orders_idx_customer_id", 3))), Evaluation())
            .Findings.Should().BeEmpty("W5-B1 review F1: the lookup is a bitmap index scan on customer_id, filtered on tenant_id");

        new UnindexedForeignKeyCheck().Evaluate(Facts(Host("orders"), Large, [key], Index(Host("orders"), IndexRow(Host("orders"), "orders_idx_customer_id", 3))), Evaluation())
            .Findings.Single().Severity.Should().Be(HealthSeverity.Info, "a table whose source names nothing trailing is judged partly covered");
    }

    [Fact]
    public void A_key_into_a_document_table_the_set_does_not_hold_is_never_described_nor_counted()
    {
        StudioTable child = Host("child");
        HealthVerdict verdict = new UnindexedForeignKeyCheck().Evaluate(
            Facts(child, Large, [Key(child, "child_secret_fkey", [2], ["secret_id"], "app", "mt_doc_secret", deletes: 99)]),
            Evaluation());

        verdict.Findings.Should().BeEmpty("D27, as the database browser drops a key into a hidden type's table (W5-B1 review F2)");
        (verdict.Note ?? string.Empty).Should().NotContainEquivalentOf("secret").And.NotContain("99");
    }

    [Fact]
    public void An_uncovered_key_on_a_table_of_8_MiB_or_more_is_a_warning_with_a_concurrent_index_for_the_hosts_migrations()
    {
        StudioTable child = Host("child");
        HealthVerdict verdict = new UnindexedForeignKeyCheck().Evaluate(
            Facts(child, Large, [Key(child, "child_parent_id_fkey", [2], ["parent_id"])], Index(child, IndexRow(child, "child_pkey", 1))),
            Evaluation());

        HealthFinding finding = verdict.Findings.Should().ContainSingle().Subject;
        finding.Code.Should().Be("T15");
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Subject.Should().Be("app.child.child_parent_id_fkey");
        finding.Title.Should().Contain("child_parent_id_fkey").And.Contain("(parent_id)").And.Contain("no index that covers it");
        finding.Evidence.Should().Contain(new HealthEvidence("References", "app.parent (id)"));
        finding.Evidence.Should().Contain(new HealthEvidence("Deletes from the referenced table", "1,234 since the counters began - each one ran this lookup"));
        finding.WhyItMatters.Should().Contain("10.0 MiB").And.Contain("never a foreign key");
        finding.Remedy!.Kind.Should().Be(HealthRemedyKind.Migration);
        finding.Remedy.Code.Should().Be("CREATE INDEX CONCURRENTLY ON \"app\".\"child\" (\"parent_id\");");
        finding.GatedSchemas.Should().BeEmpty("both ends are in the source's own schema");
    }

    private const string DeletesLabel = "Deletes from the referenced table";

    private static HealthFinding Deletes(long? deletes, HealthEvaluation evaluation, UsageWindowReading? usage = null)
    {
        StudioTable child = Host("child");
        UnindexedForeignKeyFacts facts = Facts(child, Large, [Key(child, "child_parent_id_fkey", [2], ["parent_id"], deletes: deletes)], Index(child, IndexRow(child, "child_pkey", 1)))
            with { Usage = usage };

        return new UnindexedForeignKeyCheck().Evaluate(facts, evaluation).Findings.Single();
    }

    private static string DeletesEvidence(HealthFinding finding) => finding.Evidence.Single(static x => x.Label == DeletesLabel).Value;

    [Fact]
    public void The_deletes_evidence_without_a_window_is_the_old_text()
    {
        DeletesEvidence(Deletes(1_234, Evaluation())).Should().Be("1,234 since the counters began - each one ran this lookup");
    }

    [Fact]
    public void The_deletes_evidence_of_a_proven_window_says_since_when_and_for_how_long()
    {
        HealthFinding finding = Deletes(3, Evaluation(Window(TimeSpan.FromDays(35))));

        DeletesEvidence(finding).Should().Be("3 since 2026-09-21 09:00:00 UTC (pg_stat_checkpointer.stats_reset), 35 days - each one ran this lookup");
        finding.Severity.Should().Be(HealthSeverity.Warning);
    }

    [Fact]
    public void The_deletes_evidence_of_a_window_narrowed_by_the_oldest_record_says_so()
    {
        UsageWindowReading usage = new(
            new StatisticsReading
            {
                ReadAt = Now,
                ServerVersion = 170_000,
                DatabaseReset = null,
                SharedReset = Now.AddDays(-40),
                ArchiverReset = Now.AddDays(-40),
                ServerStartedAt = Now.AddDays(-41),
            },
            Now.AddHours(-5));

        DeletesEvidence(Deletes(3, Evaluation(), usage)).Should().Be(
            "3 since 2026-10-26 04:00:00 UTC (the oldest moment this database's statistics record), 5 h - each one ran this lookup");
    }

    [Fact]
    public void The_deletes_evidence_of_a_window_that_looks_reset_says_it_is_too_soon_to_say()
    {
        HealthFinding finding = Deletes(
            3,
            Evaluation(Window(TimeSpan.FromDays(400), looksReset: true, StatisticsResetReason.Failover, "the timeline went from 2 to 3 on a server that was already running at the last check")));

        DeletesEvidence(finding).Should().Be(
            "3 since the counters were reset (the timeline went from 2 to 3 on a server that was already running at the last check) - too recently to say how often app.parent deletes");
    }

    [Fact]
    public void No_deletes_in_a_proven_window_say_the_lookup_has_not_run_and_stay_a_warning()
    {
        HealthFinding finding = Deletes(0, Evaluation(Window(TimeSpan.FromDays(35))));

        DeletesEvidence(finding).Should().Be(
            "none since 2026-09-21 09:00:00 UTC (pg_stat_checkpointer.stats_reset), 35 days: the lookup has not run in that time. "
            + "It runs once for every row deleted, the first time something deletes from app.parent or changes its key - a purge, a retention job, a cascade.");
        finding.Severity.Should().Be(HealthSeverity.Warning, "#180: the cost lands at the first purge, which no counter sees coming");
        finding.Variant.Should().Be(UnindexedForeignKeyCheck.UncoveredVariant);
    }

    [Fact]
    public void Deletes_the_collector_has_nothing_for_stay_not_counted_whatever_the_window()
    {
        DeletesEvidence(Deletes(null, Evaluation())).Should().Be("not counted: the statistics collector has nothing for it");
        DeletesEvidence(Deletes(null, Evaluation(Window(TimeSpan.FromDays(35))))).Should().Be("not counted: the statistics collector has nothing for it");
        DeletesEvidence(Deletes(null, Evaluation(Window(TimeSpan.FromDays(1), looksReset: true)))).Should().Be("not counted: the statistics collector has nothing for it");
    }

    [Fact]
    public void The_caveat_says_over_what_period_deletes_are_counted_and_what_they_miss()
    {
        Deletes(1, Evaluation()).Caveat.Should().EndWith(
            "Deletes are counted over the period the evidence names: a reset of one table's counters alone (pg_stat_reset_single_table_counters) "
            + "does not show in it, and key updates are not counted apart from other updates.");
    }

    [Fact]
    public void Below_8_MiB_a_covered_key_and_a_librarys_table_say_nothing()
    {
        StudioTable child = Host("child");
        new UnindexedForeignKeyCheck().Evaluate(Facts(child, UnindexedForeignKeyCheck.MinTableBytes - 1, [Key(child, "fk", [2], ["parent_id"])]), Evaluation())
            .Findings.Should().BeEmpty("a small table is read whole cheaply");

        new UnindexedForeignKeyCheck().Evaluate(
                Facts(child, Large, [Key(child, "fk", [2], ["parent_id"])], Index(child, IndexRow(child, "by_parent", 2))),
                Evaluation())
            .Findings.Should().BeEmpty();

        StudioTable triggers = LibraryTable("qrtz_triggers");
        new UnindexedForeignKeyCheck().Evaluate(Facts(triggers, Large, [Key(triggers, "fk", [2], ["job_name"])]), Evaluation())
            .Findings.Should().BeEmpty("a library's foreign keys are the library's to index (issue #8 G1)");
    }

    [Fact]
    public void A_locked_table_is_never_read_as_one_with_no_covering_index_and_is_counted()
    {
        StudioTable child = Host("child");
        HealthVerdict verdict = new UnindexedForeignKeyCheck().Evaluate(
            Facts(child, Large, [Key(child, "fk", [2], ["parent_id"])]) with { LockedTables = new HashSet<string>([child.Key], StringComparer.Ordinal) },
            Evaluation());

        verdict.Findings.Should().BeEmpty("its indexes were not read this sweep, so 'none covers it' is unknown, not true");
        verdict.Note.Should().Be(HealthTables.LockedNote(new HashSet<string>([child.Key], StringComparer.Ordinal)));
    }

    [Fact]
    public void A_partitioned_table_gets_a_plain_create_index_because_concurrently_is_not_allowed_there()
    {
        StudioTable events = Host("events");
        UnindexedForeignKeyFacts facts = new(
            [Table(events, Large, static row => row with { Kind = "p" })],
            [events, Host("parent")],
            [Key(events, "events_parent_fk", [2], ["parent_id"], partitionKey: [3])],
            []);

        HealthFinding finding = new UnindexedForeignKeyCheck().Evaluate(facts, Evaluation()).Findings.Single();
        finding.Remedy!.Code.Should().Be("CREATE INDEX ON \"app\".\"events\" (\"parent_id\");");
        finding.Remedy.Explanation.Should().Contain("ON ONLY").And.Contain("ATTACH PARTITION");
    }

    [Fact]
    public void A_referenced_document_table_the_set_does_not_hold_is_never_named_and_another_schemas_table_is_gated()
    {
        StudioTable child = Host("child");
        Dictionary<string, StudioTable> judged = new(StringComparer.Ordinal) { [child.Key] = child };
        HashSet<string> own = new(["app"], StringComparer.Ordinal);

        UnindexedForeignKeyCheck.Referenced(Key(child, "fk", [2], ["doc_id"], "app", "mt_doc_secret"), child, judged, own).Name
            .Should().Be(UnindexedForeignKeyCheck.UnshownDocumentTable, "it may be a hidden document type's table");

        var elsewhere = UnindexedForeignKeyCheck.Referenced(Key(child, "fk", [2], ["code"], "hr", "codes"), child, judged, own);
        elsewhere.Name.Should().Be("hr.codes");
        elsewhere.GatedSchemas.Should().Equal("hr");

        StudioTable codes = new("hr", "codes", StudioTableKind.Relational, StudioTableOwnership.Other) { GatedSchemas = ["hr"] };
        judged[codes.Key] = codes;
        UnindexedForeignKeyCheck.Referenced(Key(child, "fk", [2], ["code"], "hr", "codes"), child, judged, own).GatedSchemas
            .Should().ContainSingle().Which.Should().Be("hr", "a judged table brings the set's own gating");
    }

    [Fact]
    public void A_hostile_name_is_quoted_and_one_that_cannot_be_printed_gets_no_statement()
    {
        StudioTable odd = Host("Order Lines; drop table x", "Sales");
        HealthFinding finding = new UnindexedForeignKeyCheck().Evaluate(
            new UnindexedForeignKeyFacts([Table(odd, Large)], [odd], [Key(odd, "fk", [2], ["Parent \"Id\""], "Sales", "parent")], []),
            Evaluation()).Findings.Single();

        finding.Remedy.Should().BeNull("a name with a double quote in it gets no statement rather than an escaped one");

        HealthFinding quoted = new UnindexedForeignKeyCheck().Evaluate(
            new UnindexedForeignKeyFacts([Table(odd, Large)], [odd], [Key(odd, "fk", [2], ["Parent Id"], "Sales", "parent")], []),
            Evaluation()).Findings.Single();

        quoted.Remedy!.Code.Should().Be("CREATE INDEX CONCURRENTLY ON \"Sales\".\"Order Lines; drop table x\" (\"Parent Id\");");
        MigrationSqlText.CreateIndexConcurrently("app", "t", ["a‮b"]).Should().BeNull("a format character makes the text say something else");
        MigrationSqlText.CreateIndexConcurrently("app", "t", []).Should().BeNull();
    }

    // ---- #178: the indexes built on a partition ----

    private static HealthIndexRow OnPartition(StudioTable table, string partition, string name, params short[] keys) =>
        IndexRow(table, name, keys) with { PartitionSchema = table.Schema, Partition = partition };

    private static UnindexedForeignKeyFacts PartitionedFacts(StudioTable table, int leaves, IReadOnlyList<HealthForeignKeyRow> keys, IReadOnlyList<IndexFacts> own, IReadOnlyList<IndexFacts> onPartitions) =>
        new([Table(table, Large, row => row with { Kind = "p", PartitionLeaves = leaves })], [table, Host("parent")], keys, own) { PartitionIndexes = onPartitions };

    [Fact]
    public void A_partitioned_table_whose_every_partition_has_an_index_of_its_own_on_the_key_is_quiet()
    {
        StudioTable child = Host("child");

        new UnindexedForeignKeyCheck().Evaluate(
                PartitionedFacts(
                    child,
                    3,
                    [Key(child, "child_parent_id_fkey", [2], ["parent_id"])],
                    [Index(child, IndexRow(child, "child_pkey", 1))],
                    [Index(child, OnPartition(child, "c1", "c1_parent_id_idx", 2)), Index(child, OnPartition(child, "c2", "c2_parent_id_idx", 2)), Index(child, OnPartition(child, "c3", "c3_parent_id_idx", 2))]),
                Evaluation())
            .Findings.Should().BeEmpty("#178: an index built on each partition serves the lookup on that partition");
    }

    [Fact]
    public void A_partition_with_no_index_leading_with_the_key_makes_the_finding_count_the_partitions_that_have_none()
    {
        StudioTable child = Host("child");

        HealthFinding finding = new UnindexedForeignKeyCheck().Evaluate(
                PartitionedFacts(
                    child,
                    4,
                    [Key(child, "child_parent_id_fkey", [2], ["parent_id"])],
                    [Index(child, IndexRow(child, "child_pkey", 1))],
                    [Index(child, OnPartition(child, "c1", "c1_parent_id_idx", 2)), Index(child, OnPartition(child, "c2", "c2_parent_id_idx", 2)), Index(child, OnPartition(child, "c3", "c3_parent_id_idx", 2))]),
                Evaluation())
            .Findings.Single();

        finding.Variant.Should().Be(UnindexedForeignKeyCheck.UncoveredVariant);
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.WhyItMatters.Should().Contain(
                "and on 1 of its 4 partitions no index leads with any of (parent_id), so on each of those the lookup reads the whole partition, once per row deleted. "
                + "An index built on one partition serves the lookup on that partition only.")
            .And.EndWith(" CREATE INDEX on the partitioned table attaches each partition's own matching index instead of building a second one.");
        finding.WhyItMatters.Should().NotContain("reads the whole table");
        finding.Evidence.Select(static x => x.Label).Should().Equal("Foreign key", "Columns", "References", "Table", "Table size", "Partitions", "Deletes from the referenced table");
        finding.Evidence.Should().Contain(new HealthEvidence("Partitions", "1 of 4 with no index leading with the key's columns; 3 with indexes of their own, not attached to an index of the table"));
        finding.Remedy.Should().NotBeNull();
    }

    [Fact]
    public void Partitions_an_index_leads_with_only_some_of_the_key_in_are_info_and_narrowed_by_the_weakest_ones_index()
    {
        StudioTable child = Host("child");

        HealthFinding finding = new UnindexedForeignKeyCheck().Evaluate(
                PartitionedFacts(
                    child,
                    2,
                    [Key(child, "child_pair_fkey", [2, 3], ["region", "parent_id"])],
                    [Index(child, IndexRow(child, "child_pkey", 1))],
                    [Index(child, OnPartition(child, "c1", "c1_region_idx", 2)), Index(child, OnPartition(child, "c2", "c2_region_idx", 2))]),
                Evaluation())
            .Findings.Single();

        finding.Variant.Should().Be(UnindexedForeignKeyCheck.PartlyCoveredVariant);
        finding.Severity.Should().Be(HealthSeverity.Info);
        finding.WhyItMatters.Should().Contain(
            "and on 2 of its 2 partitions the best index leads with only some of (region, parent_id), so on each of those the lookup reads the rows that match "
            + "those and filters them on the rest, once per row deleted. An index built on one partition serves the lookup on that partition only.");
        finding.Evidence.Should().Contain(new HealthEvidence("Partitions", "2 of 2 with an index leading with only some of them; 2 with indexes of their own, not attached to an index of the table"));
        finding.Evidence.Should().Contain(new HealthEvidence("Narrowed by", "c1_region_idx (c2)"), "the first weakest partition's index, by name");
    }

    [Fact]
    public void An_index_of_the_table_that_covers_the_key_leaves_it_quiet_whatever_the_partitions_hold_and_a_table_without_partition_rows_keeps_todays_words()
    {
        StudioTable child = Host("child");
        UnindexedForeignKeyCheck check = new();

        check.Evaluate(
                PartitionedFacts(
                    child,
                    3,
                    [Key(child, "child_parent_id_fkey", [2], ["parent_id"])],
                    [Index(child, IndexRow(child, "child_by_parent", 2))],
                    [Index(child, OnPartition(child, "c1", "c1_other", 7))]),
                Evaluation())
            .Findings.Should().BeEmpty();

        HealthFinding today = check.Evaluate(
                PartitionedFacts(child, 3, [Key(child, "child_parent_id_fkey", [2], ["parent_id"])], [Index(child, IndexRow(child, "child_pkey", 1))], []),
                Evaluation())
            .Findings.Single();

        today.WhyItMatters.Should().Contain("and with no index leading with any of (parent_id) that lookup reads the whole table, 10.0 MiB of it, once per row deleted. ")
            .And.NotContain("partitions").And.NotContain("attaches each partition");
        today.Evidence.Select(static x => x.Label).Should().NotContain("Partitions");
    }

    [Fact]
    public async Task A_failed_read_of_the_statistics_window_leaves_the_finding_without_a_period_and_not_the_check_without_its_findings()
    {
        // REVIEW-FK-7 N1: the window only dates the delete counts. Seeded here as the sweep's shared reads, one of which fails.
        StudioTable child = Host("child");
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        await using NpgsqlDataSource source = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=orders;Username=none");
        (HealthCheckContext context, HealthConnection connection) = Context(source, services);
        await using HealthConnection owned = connection;

        IStudioTableSet set = new FixedSet(child);
        IReadOnlyList<TableFacts> tables = [Table(child, Large)];
        IReadOnlyList<HealthForeignKeyRow> keys = [Key(child, "child_parent_id_fkey", [2], ["parent_id"])];
        await context.Shared(HealthTables.SetKey, _ => Task.FromResult(set));
        await context.Shared(HealthTables.TablesKey, _ => Task.FromResult(tables));
        await context.Shared(HealthTables.IndexesKey, _ => Task.FromResult(HealthIndexRead.Empty));
        await context.Shared(HealthTables.ForeignKeysKey, _ => Task.FromResult(keys));
        Task<StatisticsReading> refused = Task.FromException<StatisticsReading>(new HealthCheckUnavailableException("pg_stat_database has no row"));
        _ = context.Shared(StatisticsWindow.ReadingKey, _ => refused);

        UnindexedForeignKeyFacts facts = await new UnindexedForeignKeyCheck().GatherAsync(context, TestContext.Current.CancellationToken);

        facts.Usage.Should().BeNull();
        facts.Keys.Should().ContainSingle();
        HealthFinding finding = new UnindexedForeignKeyCheck().Evaluate(facts, Evaluation()).Findings.Single();
        DeletesEvidence(finding).Should().Be("1,234 since the counters began - each one ran this lookup");
    }

    private static (HealthCheckContext Context, HealthConnection Connection) Context(NpgsqlDataSource source, IServiceProvider services)
    {
        FixedDatabase target = new(source);
        ResolvedSource resolved = new(new StudioScope("default", "default", null), new StudioSourceRegistration("default", "Default", StudioSourceKind.DataSource), target);
        HealthConnection connection = new(target);

        HealthCheckContext context = new(
            resolved,
            PostgresSettings.Of(Microsoft.Extensions.Options.Options.Create(new PostgresOptions())),
            NoStudioRuntime.Instance,
            services,
            new HealthSqlRunner(connection, new ReadOnlySqlOptions(), null),
            Now,
            new HealthSweepMemo(),
            TestContext.Current.CancellationToken);

        return (context, connection);
    }

    private sealed class FixedDatabase(NpgsqlDataSource dataSource) : IStudioDatabase
    {
        public string Identity => "default";

        public string Name => "fixed";

        public string Server => "127.0.0.1:1";

        public System.Data.Common.DbDataSource? DataSource => dataSource;

        public System.Data.Common.DbConnection CreateConnection(StudioConnectionUsage usage) => dataSource.CreateConnection();
    }

    private sealed class FixedSet(params StudioTable[] tables) : IStudioTableSet
    {
        public IReadOnlyList<StudioTable> Tables => tables;

        public string? Coverage => null;

        public StudioTable? Find(string schema, string table) => tables.FirstOrDefault(x => x.Schema == schema && x.Table == table);

        public IndexOrigin OriginOf(HealthIndexRow index, StudioTable table) => IndexOrigin.Host;
    }
}
