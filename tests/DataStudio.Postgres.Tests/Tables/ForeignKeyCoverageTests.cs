using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Schema;

namespace DataStudio.Postgres.Tests.Tables;

/// <summary>
/// The one rule T15 and the database browser's Keys badge share (<see cref="ForeignKeyCoverage.IsCovered" />), over B0 §9's
/// shapes - measured on 14, 17 and 18 - and the refinements around them, unit-tested once.
/// </summary>
public class ForeignKeyCoverageTests
{
    private static CoveringIndexCandidate BTree(params short[] keys) => new(keys, IsValid: true, IsPartial: false, "btree");

    private static CoveringIndexCandidate Partial(short[] keys, short[] notNull, string method = "btree") => new(keys, IsValid: true, IsPartial: true, method, notNull);

    [Fact]
    public void A_conjoined_Marten_key_on_its_member_and_tenant_id_is_covered_by_the_members_index_where_tenant_id_trails()
    {
        // ForeignKey<TRef> between two conjoined types: key (customer_id = 3, tenant_id = 4), index (customer_id) only - the
        // review's 13-buffer bitmap index scan, not a read of the whole table (W5-B1 review F1).
        ForeignKeyCoverage.Judge([3, 4], [], [BTree(1), BTree(3)], trailing: [4]).Should().Be(ForeignKeyCover.Covered);

        ForeignKeyCoverage.Judge([3, 4], [], [BTree(1), BTree(3)]).Should().Be(ForeignKeyCover.Partly, "without the source's word, an index on some of the key narrows it");
        ForeignKeyCoverage.Judge([3, 4], [], [BTree(1)], trailing: [4]).Should().Be(ForeignKeyCover.None, "nothing leads with customer_id or tenant_id");
        ForeignKeyCoverage.Judge([4], [], [BTree(1)], trailing: [4]).Should().Be(ForeignKeyCover.None, "a key that is all trailing column is judged whole");
        ForeignKeyCoverage.Judge([3, 4], [], [BTree(3, 4)]).Should().Be(ForeignKeyCover.Covered, "TenancyScope.PerTenant's (customer_id, tenant_id)");
    }

    [Fact]
    public void An_index_leading_with_some_of_the_keys_columns_partly_covers_it_and_one_leading_with_none_does_not()
    {
        ForeignKeyCoverage.Judge([2, 3], [], [BTree(2)]).Should().Be(ForeignKeyCover.Partly);
        ForeignKeyCoverage.Judge([2, 3], [], [BTree(3, 7)]).Should().Be(ForeignKeyCover.Partly);
        ForeignKeyCoverage.Judge([2, 3], [], [BTree(7, 2)]).Should().Be(ForeignKeyCover.None, "an index that does not lead with a key column is no help");
        ForeignKeyCoverage.Judge([2, 3], [], [BTree(2) with { IsValid = false }]).Should().Be(ForeignKeyCover.None, "an invalid index is never used");
        ForeignKeyCoverage.Judge([2, 3], [], [BTree(2) with { IsPartial = true }]).Should().Be(ForeignKeyCover.None);
        ForeignKeyCoverage.Judge([2], [], []).Should().Be(ForeignKeyCover.None);
    }

    [Fact]
    public void A_key_with_no_index_on_its_table_is_not_covered()
    {
        ForeignKeyCoverage.IsCovered([2], [], []).Should().BeFalse("store.child (parent_id), with no index: B0 §9 flags it");
        ForeignKeyCoverage.IsCovered([2], [], [BTree(1)]).Should().BeFalse("the primary key on id does not lead with parent_id");
    }

    [Fact]
    public void An_index_leading_with_the_keys_columns_covers_it()
    {
        ForeignKeyCoverage.IsCovered([2], [], [BTree(2)]).Should().BeTrue("store.child2 has an index on parent_id");
        ForeignKeyCoverage.IsCovered([2], [], [BTree(2, 3)]).Should().BeTrue("a wider index that leads with it covers it too");
    }

    [Fact]
    public void The_DCB_tag_tables_primary_key_leads_with_value_and_does_not_cover_the_seq_id_key()
    {
        // mt_event_tag_x: pk (value, seq_id), fk (seq_id) -> mt_events - B0 §9 caught it on a fixture of the same shape.
        ForeignKeyCoverage.IsCovered([2], [], [BTree(1, 2)]).Should().BeFalse();

        // marten#5694 (Marten 9.51.0) declares idx_mt_event_tag_<suffix>_seq_id, which does.
        ForeignKeyCoverage.IsCovered([2], [], [BTree(1, 2), BTree(2)]).Should().BeTrue();
    }

    [Fact]
    public void A_partial_index_on_IS_NOT_NULL_of_the_keys_columns_covers_it()
    {
        // #177: `create index on child (parent_id) where parent_id is not null`. The lookup's strict = proves the predicate.
        ForeignKeyCoverage.IsCovered([2], [], [Partial([2], notNull: [2])]).Should().BeTrue();
        ForeignKeyCoverage.Judge([2], [], [Partial([2], notNull: [2])]).Should().Be(ForeignKeyCover.Covered);
        ForeignKeyCoverage.IsCovered([2, 3], [], [Partial([2, 3], notNull: [2, 3])]).Should().BeTrue("(a, b) where a is not null and b is not null");
        ForeignKeyCoverage.IsCovered([2, 3], [], [Partial([2, 3], notNull: [3])]).Should().BeTrue("a predicate on some of the key's columns is still implied by the lookup");
        ForeignKeyCoverage.IsCovered([2], [], [Partial([2], notNull: [2], method: "hash")]).Should().BeTrue("a partial one-column hash is used too");
        ForeignKeyCoverage.IsCovered([2, 3], [], [Partial([2, 3], notNull: [2], method: "hash")]).Should().BeFalse("a hash index answers one column only");
    }

    [Fact]
    public void A_partial_index_with_any_other_predicate_does_not_cover_it()
    {
        ForeignKeyCoverage.IsCovered([2], [], [new CoveringIndexCandidate([2], true, IsPartial: true, "btree")])
            .Should().BeFalse("store.partial_ref: the delete's lookup may match rows the predicate leaves out (NOT deleted, a comparison)");
        ForeignKeyCoverage.IsCovered([2], [], [Partial([2], notNull: [])]).Should().BeFalse("a decoded predicate that tests nothing counts for nothing");
        ForeignKeyCoverage.IsCovered([2], [], [Partial([2], notNull: [5])]).Should().BeFalse("a column outside the key: the lookup says nothing of it");
        ForeignKeyCoverage.IsCovered([2], [], [Partial([2], notNull: [2, 5])]).Should().BeFalse("one column outside the key leaves out rows");
        ForeignKeyCoverage.IsCovered([2], [], [Partial([2], notNull: [2]) with { IsValid = false }]).Should().BeFalse("an invalid index is never used");
        ForeignKeyCoverage.IsCovered([2], [], [Partial([2], notNull: [2], method: "gin")]).Should().BeFalse();
        ForeignKeyCoverage.Judge([2, 3], [], [Partial([2], notNull: [5])]).Should().Be(ForeignKeyCover.None);
    }

    [Fact]
    public void A_partial_index_judged_on_a_narrower_set_is_still_judged_against_the_whole_key()
    {
        // A conjoined key (customer_id = 3, tenant_id = 4), tenant_id trailing: the lookup names both, so a predicate on tenant_id is implied.
        ForeignKeyCoverage.Judge([3, 4], [], [Partial([3], notNull: [4])], trailing: [4]).Should().Be(ForeignKeyCover.Covered);
        ForeignKeyCoverage.Judge([3, 4], [], [Partial([3], notNull: [3])], trailing: [4]).Should().Be(ForeignKeyCover.Covered);
        ForeignKeyCoverage.Judge([3, 4], [], [Partial([3], notNull: [9])], trailing: [4]).Should().Be(ForeignKeyCover.None);

        // Partition pruning: key (2, 3), partitioned on 3; the index on the remainder (2) is partial on IS NOT NULL of 2.
        ForeignKeyCoverage.IsCovered([2, 3], [3], [Partial([2], notNull: [2])]).Should().BeTrue();
        ForeignKeyCoverage.IsCovered([2, 3], [3], [Partial([2], notNull: [3])]).Should().BeTrue("3 is one of the key's columns");
        ForeignKeyCoverage.IsCovered([2, 3], [3], [Partial([2], notNull: [8])]).Should().BeFalse();
    }

    [Fact]
    public void A_partial_index_on_IS_NOT_NULL_of_the_leading_column_partly_covers_a_wider_key()
    {
        ForeignKeyCoverage.Judge([2, 3], [], [Partial([2], notNull: [2])]).Should().Be(ForeignKeyCover.Partly);
        ForeignKeyCoverage.Judge([2, 3], [], [Partial([2], notNull: [7])]).Should().Be(ForeignKeyCover.None, "a predicate the lookup does not imply leaves the index unusable");
    }

    [Fact]
    public void The_health_index_row_becomes_a_candidate_with_what_its_predicate_tests()
    {
        HealthIndexRow row = new() { Schema = "s", Table = "t", Name = "i", KeyAttributes = [2], IsValid = true, IsPartial = true, AccessMethod = "btree", NotNullColumns = [2] };

        ForeignKeyCoverage.Candidate(row).Should().BeEquivalentTo(new CoveringIndexCandidate([2], true, true, "btree", [2]));
        ForeignKeyCoverage.IsCovered([2], [], [ForeignKeyCoverage.Candidate(row)]).Should().BeTrue();
    }

    [Fact]
    public void An_index_on_b_a_covers_a_key_on_a_b_in_any_order_and_one_on_a_alone_does_not()
    {
        ForeignKeyCoverage.IsCovered([2, 3], [], [BTree(3, 2)]).Should().BeTrue("store.pair_ref: (b, a) for fk (a, b) is not flagged");
        ForeignKeyCoverage.IsCovered([2, 3], [], [BTree(2)]).Should().BeFalse("an index on a alone reads every row of that a");
        ForeignKeyCoverage.IsCovered([2, 3], [], [BTree(2, 4, 3)]).Should().BeFalse("the key's columns must lead, not merely appear");
    }

    [Fact]
    public void A_partitioned_table_is_covered_by_its_partitioned_index()
    {
        // store.pref: partitioned, with a partitioned index on the key - B0 §9 does not flag it.
        ForeignKeyCoverage.IsCovered([2], [3], [BTree(2)]).Should().BeTrue();
    }

    [Fact]
    public void Partition_key_columns_of_the_key_are_left_to_pruning()
    {
        // Marten's tag table under archived partitioning: fk (seq_id, is_archived), partitioned on is_archived, index (seq_id).
        ForeignKeyCoverage.IsCovered([2, 3], [3], [BTree(2)]).Should().BeTrue("the lookup prunes to one partition on is_archived");
        ForeignKeyCoverage.IsCovered([2, 3], [], [BTree(2)]).Should().BeFalse("without the pruning the same index is a prefix only");
        ForeignKeyCoverage.IsCovered([3], [3], []).Should().BeFalse("a key that is all partition key still reads its partition whole");
        ForeignKeyCoverage.IsCovered([2, 3], [3, 4], [BTree(2)]).Should().BeFalse("a partition key column outside the key prunes nothing for it");
        ForeignKeyCoverage.IsCovered([2, 3], [0], [BTree(2)]).Should().BeFalse("an expression in the partition key is not one of the key's columns");
    }

    [Theory]
    [InlineData("gin", 1, false)]
    [InlineData("brin", 1, false)]
    [InlineData("hash", 1, true)]
    [InlineData("btree", 1, true)]
    public void Only_a_btree_or_a_one_column_hash_answers_the_lookup(string method, int columns, bool covers)
    {
        short[] keys = [.. Enumerable.Range(2, columns).Select(static x => (short) x)];
        ForeignKeyCoverage.IsCovered(keys, [], [new CoveringIndexCandidate(keys, true, false, method)]).Should().Be(covers);
    }

    [Fact]
    public void An_invalid_index_or_an_expression_among_the_leading_columns_does_not_cover_it()
    {
        ForeignKeyCoverage.IsCovered([2], [], [new CoveringIndexCandidate([2], IsValid: false, false, "btree")]).Should().BeFalse("a failed concurrent build is never used");
        ForeignKeyCoverage.IsCovered([2], [], [BTree(0)]).Should().BeFalse("an expression's attribute number is zero, never the key's");
        ForeignKeyCoverage.IsCovered([2], [], [BTree(2, 0)]).Should().BeTrue("an expression after the key's columns does not stop it");
    }

    [Fact]
    public void The_browsers_index_list_parses_as_the_rule_reads_it()
    {
        IReadOnlyList<CoveringIndexCandidate> parsed = CatalogForeignKey.ParseIndexes(
            "[{\"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true}, {\"k\": [1, 2], \"m\": \"btree\", \"p\": true, \"v\": true}, {\"k\": [3], \"m\": \"gin\", \"p\": false, \"v\": false}]");

        parsed.Should().HaveCount(3);
        parsed[0].Should().BeEquivalentTo(new CoveringIndexCandidate([2], true, false, "btree"));
        parsed[1].IsPartial.Should().BeTrue();
        parsed[2].IsValid.Should().BeFalse();
        parsed[2].AccessMethod.Should().Be("gin");

        new CatalogForeignKey("app", "child", ["parent_id"], "app", "parent", ["id"], "child_parent_fk", true, "a", "a")
        {
            Attributes = [2],
            Indexes = parsed,
        }.Covered.Should().BeTrue();

        new CatalogForeignKey("app", "child", ["parent_id"], "app", "parent", ["id"], "child_parent_fk", true, "a", "a")
            .Covered.Should().BeNull("a key whose columns were not read says nothing either way");
    }

    [Fact]
    public void The_browsers_index_list_reads_a_predicate_through_the_decoder_and_a_missing_or_null_one_as_none()
    {
        string predicate = System.Text.Json.JsonSerializer.Serialize(Pg15NotNull);
        string notDeleted = System.Text.Json.JsonSerializer.Serialize(Pg18NotDeleted);

        IReadOnlyList<CoveringIndexCandidate> parsed = CatalogForeignKey.ParseIndexes(
            "[{\"k\": [2], \"m\": \"btree\", \"p\": true, \"v\": true, \"q\": " + predicate + "},"
            + " {\"k\": [2], \"m\": \"btree\", \"p\": true, \"v\": true, \"q\": " + notDeleted + "},"
            + " {\"k\": [2], \"m\": \"btree\", \"p\": true, \"v\": true, \"q\": null},"
            + " {\"k\": [2], \"m\": \"btree\", \"p\": true, \"v\": true},"
            + " {\"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true, \"q\": null}]");

        parsed[0].NotNullColumns.Should().Equal(2);
        parsed[1].NotNullColumns.Should().BeNull();
        parsed[2].NotNullColumns.Should().BeNull();
        parsed[3].NotNullColumns.Should().BeNull("an older read without q leaves a partial index unusable");
        parsed[4].NotNullColumns.Should().BeNull();

        Covered([2], parsed[0]).Should().BeTrue();
        Covered([2], parsed[1]).Should().BeFalse();
    }

    // ---- #179: the column's own collation, and a lookup that casts the column ----

    [Fact]
    public void An_index_column_in_another_collation_than_the_tables_is_not_one_the_lookup_can_use()
    {
        // 950 is "C"; 100 is "default". The lookup compares in the column's own collation (attcollation).
        ForeignKeyCoverage.LookupKeys([2], [950], [100]).Should().Equal(0);
        ForeignKeyCoverage.LookupKeys([2], [100], [100]).Should().Equal([(short) 2], "COLLATE \"default\", or a plain index, is the column's own");
        ForeignKeyCoverage.LookupKeys([2], [12604], [100]).Should().Equal([(short) 0], "the database's own collation named explicitly is another OID");
        ForeignKeyCoverage.LookupKeys([2], [950], [950]).Should().Equal([(short) 2], "a plain index on a column declared COLLATE \"C\"");
        ForeignKeyCoverage.LookupKeys([2], [0], [0]).Should().Equal([(short) 2], "a type without a collation has none on either side");
        ForeignKeyCoverage.LookupKeys([2, 3], [100, 950], [100, 100]).Should().Equal(2, 0);
    }

    [Fact]
    public void An_expression_stays_an_expression_and_lists_that_were_not_read_keep_todays_keys()
    {
        ForeignKeyCoverage.LookupKeys([0, 3], [100, 950], [0, 100]).Should().Equal(0, 0);
        ForeignKeyCoverage.LookupKeys([2, 3], [], []).Should().Equal(2, 3);
        ForeignKeyCoverage.LookupKeys([2, 3], [950], [100]).Should().Equal([(short) 0, (short) 3], "the missing position stays as it is");
        ForeignKeyCoverage.LookupKeys([2, 3], [100, 950], [100]).Should().Equal(2, 3);
    }

    [Fact]
    public void A_candidate_masks_a_column_whose_collation_the_lookup_does_not_compare_in()
    {
        HealthIndexRow row = new()
        {
            Schema = "s", Table = "t", Name = "i", KeyAttributes = [2], IsValid = true, AccessMethod = "btree",
            Collations = [950], KeyColumnCollations = [100],
        };

        ForeignKeyCoverage.Candidate(row).KeyAttributes.Should().Equal(0);
        ForeignKeyCoverage.IsCovered([2], [], [ForeignKeyCoverage.Candidate(row)]).Should().BeFalse();
        ForeignKeyCoverage.IsCovered([2], [], [ForeignKeyCoverage.Candidate(row with { Collations = [100] })]).Should().BeTrue();
        ForeignKeyCoverage.IsCovered([2], [], [ForeignKeyCoverage.Candidate(row with { Collations = [], KeyColumnCollations = [] })]).Should().BeTrue("a read without collations is judged as before");
    }

    [Fact]
    public void The_browsers_index_list_reads_the_collations_c_and_t_and_without_them_keeps_the_keys()
    {
        IReadOnlyList<CoveringIndexCandidate> parsed = CatalogForeignKey.ParseIndexes(
            "[{\"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true, \"c\": [950], \"t\": [100]},"
            + " {\"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true, \"c\": [100], \"t\": [100]},"
            + " {\"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true},"
            + " {\"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true, \"c\": null, \"t\": \"x\"},"
            + " {\"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true, \"c\": [4294967295], \"t\": [4294967295]},"
            + " {\"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true, \"c\": [\"950\"], \"t\": [\"100\"]},"
            + " {\"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true, \"c\": [\"100\"], \"t\": [\"100\"]}]");

        parsed[0].KeyAttributes.Should().Equal(0);
        parsed[1].KeyAttributes.Should().Equal(2);
        parsed[2].KeyAttributes.Should().Equal(2);
        parsed[3].KeyAttributes.Should().Equal([(short) 2], "a value that is not an array is an empty list");
        parsed[4].KeyAttributes.Should().Equal([(short) 2], "an OID is unsigned");
        parsed[5].KeyAttributes.Should().Equal([(short) 0], "jsonb prints an oid as a string");
        parsed[6].KeyAttributes.Should().Equal([(short) 2]);

        Covered([2], parsed[0]).Should().BeFalse();
        Covered([2], parsed[1]).Should().BeTrue();
    }

    [Fact]
    public void A_key_whose_lookup_casts_a_column_is_never_covered_and_is_partly_only_by_an_index_on_a_column_it_does_not_cast()
    {
        ForeignKeyCoverage.Judge([2], [], [BTree(2)], cast: [2]).Should().Be(ForeignKeyCover.None, "a one-column key with an index on the cast column");
        ForeignKeyCoverage.Judge([2, 3], [], [BTree(2, 3)], cast: [3]).Should().Be(ForeignKeyCover.Partly, "(a, b) with b cast, an index (a, b)");
        ForeignKeyCoverage.Judge([2, 3], [], [BTree(2)], cast: [2]).Should().Be(ForeignKeyCover.None, "(a, b) with a cast, an index on (a)");
        ForeignKeyCoverage.Judge([2, 3], [], [BTree(3)], cast: [2]).Should().Be(ForeignKeyCover.Partly);
        ForeignKeyCoverage.Judge([2, 3], [3], [BTree(2)], cast: [3]).Should().Be(ForeignKeyCover.Partly, "pruning is not consulted");
        ForeignKeyCoverage.Judge([3, 4], [], [BTree(3)], trailing: [4], cast: [3]).Should().Be(ForeignKeyCover.None, "nor the trailing columns");
        ForeignKeyCoverage.Judge([2], [], [BTree(2)], cast: []).Should().Be(ForeignKeyCover.Covered, "an empty cast is as before");
        ForeignKeyCoverage.Judge([2], [], [BTree(2)], cast: null).Should().Be(ForeignKeyCover.Covered);

        new CatalogForeignKey("app", "child", ["parent_id"], "app", "parent", ["id"], "child_parent_fk", true, "a", "a")
        {
            Attributes = [2],
            Indexes = [BTree(2)],
            Cast = [2],
        }.Covered.Should().BeFalse("the browser's Keys badge reads the cast columns too");
    }

    private static bool? PartitionedCovered(short[] attributes, IReadOnlyList<CoveringIndexCandidate> indexes, int? partitions) =>
        new CatalogForeignKey("app", "child", ["parent_id"], "app", "parent", ["id"], "child_parent_fk", true, "a", "a")
        {
            Attributes = attributes,
            Indexes = indexes,
            Partitions = partitions,
        }.Covered;

    private static bool? Covered(short[] attributes, CoveringIndexCandidate index) =>
        new CatalogForeignKey("app", "child", ["parent_id"], "app", "parent", ["id"], "child_parent_fk", true, "a", "a")
        {
            Attributes = attributes,
            Indexes = [index],
        }.Covered;

    // ---- The decoder, over trees captured from real servers (15 to 19), verbatim ----

    private const string Pg15NotNull =
        "{NULLTEST :arg {VAR :varno 1 :varattno 2 :vartype 23 :vartypmod -1 :varcollid 0 :varlevelsup 0 :varnosyn 1 :varattnosyn 2 :location 122} :nulltesttype 1 :argisrow false :location 126}";

    private const string Pg15TwoNotNull =
        "{BOOLEXPR :boolop and :args ({NULLTEST :arg {VAR :varno 1 :varattno 2 :vartype 23 :vartypmod -1 :varcollid 0 :varlevelsup 0 :varnosyn 1 :varattnosyn 2 :location 222} :nulltesttype 1 :argisrow false :location 226} {NULLTEST :arg {VAR :varno 1 :varattno 1 :vartype 23 :vartypmod -1 :varcollid 0 :varlevelsup 0 :varnosyn 1 :varattnosyn 1 :location 242} :nulltesttype 1 :argisrow false :location 245}) :location -1}";

    private const string Pg16NotNull =
        "{NULLTEST :arg {VAR :varno 1 :varattno 2 :vartype 23 :vartypmod -1 :varcollid 0 :varnullingrels (b) :varlevelsup 0 :varnosyn 1 :varattnosyn 2 :location 122} :nulltesttype 1 :argisrow false :location 126}";

    private const string Pg18NotIsNull =
        "{BOOLEXPR :boolop not :args ({NULLTEST :arg {VAR :varno 1 :varattno 2 :vartype 20 :vartypmod -1 :varcollid 0 :varnullingrels (b) :varlevelsup 0 :varreturningtype 0 :varnosyn 1 :varattnosyn 2 :location -1} :nulltesttype 0 :argisrow false :location -1}) :location -1}";

    private const string Pg18NotDeleted =
        "{BOOLEXPR :boolop not :args ({VAR :varno 1 :varattno 3 :vartype 16 :vartypmod -1 :varcollid 0 :varnullingrels (b) :varlevelsup 0 :varreturningtype 0 :varnosyn 1 :varattnosyn 3 :location -1}) :location -1}";

    private const string Pg18Comparison =
        "{OPEXPR :opno 419 :opfuncid 477 :opresulttype 16 :opretset false :opcollid 0 :inputcollid 0 :args ({VAR :varno 1 :varattno 2 :vartype 20 :vartypmod -1 :varcollid 0 :varnullingrels (b) :varlevelsup 0 :varreturningtype 0 :varnosyn 1 :varattnosyn 2 :location -1} {CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location -1 :constvalue 4 [ 0 0 0 0 0 0 0 0 ]}) :location -1}";

    private const string Pg18NotNullOrComparison =
        "{BOOLEXPR :boolop or :args ({NULLTEST :arg {VAR :varno 1 :varattno 2 :vartype 20 :vartypmod -1 :varcollid 0 :varnullingrels (b) :varlevelsup 0 :varreturningtype 0 :varnosyn 1 :varattnosyn 2 :location -1} :nulltesttype 1 :argisrow false :location -1} {OPEXPR :opno 521 :opfuncid 147 :opresulttype 16 :opretset false :opcollid 0 :inputcollid 0 :args ({VAR :varno 1 :varattno 4 :vartype 23 :vartypmod -1 :varcollid 0 :varnullingrels (b) :varlevelsup 0 :varreturningtype 0 :varnosyn 1 :varattnosyn 4 :location -1} {CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location -1 :constvalue 4 [ 5 0 0 0 0 0 0 0 ]}) :location -1}) :location -1}";

    private const string Pg19NotNull =
        "{NULLTEST :arg {VAR :varno 1 :varattno 2 :vartype 23 :vartypmod -1 :varcollid 0 :varnullingrels (b) :varlevelsup 0 :varreturningtype 0 :varnosyn 1 :varattnosyn 2 :location -1} :nulltesttype 1 :argisrow false :location -1}";

    public static TheoryData<string, short[]> Captured => new()
    {
        { Pg15NotNull, [2] },
        { Pg15TwoNotNull, [2, 1] },
        { Pg16NotNull, [2] },
        { Pg18NotIsNull, [2] },
        { Pg19NotNull, [2] },
    };

    [Theory]
    [MemberData(nameof(Captured))]
    public void The_decoder_reads_the_attribute_numbers_an_IS_NOT_NULL_predicate_tests(string tree, short[] expected) =>
        ForeignKeyCoverage.NotNullColumns(tree).Should().Equal(expected);

    public static TheoryData<string> Refused => new()
    {
        { string.Empty },
        { "   \n\t " },
        { Pg18NotDeleted },
        { Pg18Comparison },
        { Pg18NotNullOrComparison },
        { Pg15NotNull.Replace(":nulltesttype 1", ":nulltesttype 0", StringComparison.Ordinal) },
        { Pg15NotNull.Replace(":argisrow false", ":argisrow true", StringComparison.Ordinal) },
        { Pg15NotNull.Replace(":varlevelsup 0", ":varlevelsup 1", StringComparison.Ordinal) },
        { Pg15NotNull.Replace(":varattno 2", ":varattno 0", StringComparison.Ordinal) },
        { Pg15NotNull.Replace(":varattno 2", ":varattno -1", StringComparison.Ordinal) },
        { Pg15NotNull.Replace(":varno 1", ":varno 2", StringComparison.Ordinal) },
        { Pg18NotIsNull.Replace(":nulltesttype 0", ":nulltesttype 1", StringComparison.Ordinal) },
        { Pg15NotNull[..60] },
        { Pg15NotNull + "}" },
        { Pg15NotNull + " junk" },
        { Pg15NotNull.Replace("{VAR", "{CONST", StringComparison.Ordinal) },
        { "{NULLTEST :arg {VAR" },
        { "{BOOLEXPR :boolop and :args ()}" },
        { "{BOOLEXPR :boolop and :args (" + Pg15NotNull + " " + Pg18NotDeleted + ") :location -1}" },
        { "{BOOLEXPR :boolop not :args (" + Pg18NotIsNull + ") :location -1}" },
        { "{BOOLEXPR :boolop and :args (" + Pg15NotNull + ")" },
        { "}{" },
        { ")(" },
        { "{{{{" },
        { "{NULLTEST :arg" },
        { "{NULLTEST :arg :nulltesttype 1}" },
        { "{NULLTEST :nulltesttype 1 :nulltesttype 1}" },
        { new string('{', 20 * 1024) },
        { string.Concat(Enumerable.Repeat("{BOOLEXPR :boolop and :args (", 400)) + Pg15NotNull },
        { "{BOOLEXPR :boolop and :args (" + Pg15NotNull + new string(' ', 20 * 1024) + ") :location -1}" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void The_decoder_refuses_every_other_shape_and_never_throws(string tree) =>
        ForeignKeyCoverage.NotNullColumns(tree).Should().BeNull();

    [Fact]
    public void The_decoder_reads_no_predicate_as_none() =>
        ForeignKeyCoverage.NotNullColumns(null).Should().BeNull();

    [Fact]
    public void The_decoder_reads_an_AND_of_ANDs_and_a_repeated_column_once()
    {
        string nested = "{BOOLEXPR :boolop and :args (" + Pg15TwoNotNull + " " + Pg18NotIsNull + ") :location -1}";

        ForeignKeyCoverage.NotNullColumns(nested).Should().Equal(2, 1);
    }

    [Fact]
    public void The_decoder_ignores_fields_it_does_not_know_and_takes_no_field_by_position()
    {
        string future = Pg19NotNull.Replace(":varreturningtype 0", ":varreturningtype 0 :varnewfield (x y) :varnewer -1", StringComparison.Ordinal);

        ForeignKeyCoverage.NotNullColumns(future).Should().Equal(2);
        ForeignKeyCoverage.NotNullColumns(Pg19NotNull.Replace(":varno 1 :varattno 2", ":varattno 2 :varno 1", StringComparison.Ordinal)).Should().Equal(2);
    }

    // ---- #178: the indexes built on a partition that none of the table's own indexes holds ----

    private static CoveringIndexCandidate OnPartition(string partition, params short[] keys) => BTree(keys) with { Partition = partition };

    [Fact]
    public void A_partitions_attributes_are_mapped_to_the_tables_by_name_and_a_dropped_or_missing_one_is_zero()
    {
        // pchild_2 was built apart: parent_id is its attribute 4 and the parent's 2; its attribute 2 is a dropped column.
        short[] map = [1, 0, 3, 2];

        ForeignKeyCoverage.MapAttributes([4], map).Should().Equal(2);
        ForeignKeyCoverage.MapAttributes([4, 1], map).Should().Equal(2, 1);
        ForeignKeyCoverage.MapAttributes([2], map).Should().Equal(0);
        ForeignKeyCoverage.MapAttributes([9, 0, -1], map).Should().Equal(0, 0, 0);
        ForeignKeyCoverage.MapAttributes([2], []).Should().Equal(0);
    }

    [Fact]
    public void The_browsers_index_list_maps_an_index_on_a_partition_through_a_and_names_its_partition_through_l()
    {
        string predicate = System.Text.Json.JsonSerializer.Serialize(Pg15NotNull);
        string testsAttribute3 = System.Text.Json.JsonSerializer.Serialize(Pg15NotNull.Replace(":varattno 2", ":varattno 3", StringComparison.Ordinal));

        IReadOnlyList<CoveringIndexCandidate> parsed = CatalogForeignKey.ParseIndexes(
            "[{\"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true},"
            + " {\"l\": \"16500\", \"a\": [1, 0, 3, 2], \"k\": [4, 1], \"m\": \"btree\", \"p\": false, \"v\": true},"
            + " {\"l\": 16501, \"a\": [1, 0, 3, 2], \"k\": [4], \"m\": \"btree\", \"p\": true, \"v\": true, \"q\": " + predicate + "},"
            + " {\"l\": 16502, \"a\": [1, 0, 3, 2], \"k\": [4], \"m\": \"btree\", \"p\": true, \"v\": true, \"q\": " + testsAttribute3 + "},"
            + " {\"l\": null, \"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true}]");

        parsed[0].Partition.Should().BeNull();
        parsed[0].KeyAttributes.Should().Equal(2);
        parsed[1].Partition.Should().Be("16500");
        parsed[1].KeyAttributes.Should().Equal(2, 1);
        parsed[2].Partition.Should().Be("16501", "an oid as a number or as the string jsonb prints is one partition");
        parsed[2].NotNullColumns.Should().BeNull("the predicate tests the partition's attribute 2, a column the table has no live namesake of");
        parsed[3].NotNullColumns.Should().Equal(3);
        parsed[3].KeyAttributes.Should().Equal(2);
        parsed[4].Partition.Should().BeNull("a null l is an index on the table");
    }

    [Fact]
    public void Every_partition_with_a_covering_index_of_its_own_covers_the_key_and_one_without_is_the_weakest()
    {
        CoveringIndexCandidate[] all = [OnPartition("a", 2), OnPartition("b", 2), OnPartition("c", 2)];

        PartitionedCover covered = ForeignKeyCoverage.JudgeAcrossPartitions([2], [], all, 3);
        covered.Cover.Should().Be(ForeignKeyCover.Covered);
        covered.AtCover.Should().Be(3);
        covered.WithOwnIndexes.Should().Be(3);

        PartitionedCover one = ForeignKeyCoverage.JudgeAcrossPartitions([2], [], [OnPartition("a", 2), OnPartition("b", 1), OnPartition("c", 2)], 3);
        one.Cover.Should().Be(ForeignKeyCover.None);
        one.AtCover.Should().Be(1);
        one.WeakestPartition.Should().Be("b");
        one.WithOwnIndexes.Should().Be(3);
    }

    [Fact]
    public void Partitions_with_no_index_of_their_own_are_judged_by_the_tables_alone_and_counted()
    {
        PartitionedCover cover = ForeignKeyCoverage.JudgeAcrossPartitions([2], [], [BTree(1), OnPartition("a", 2)], 4);

        cover.Cover.Should().Be(ForeignKeyCover.None);
        cover.AtCover.Should().Be(3, "four partitions, one of which has an index of its own");
        cover.WithOwnIndexes.Should().Be(1);
        cover.WeakestPartition.Should().BeNull("only partitions with no index of their own are at the weakest cover");

        PartitionedCover both = ForeignKeyCoverage.JudgeAcrossPartitions([2], [], [BTree(1), OnPartition("a", 1), OnPartition("b", 2)], 3);
        both.AtCover.Should().Be(2, "partition a has an index that does not lead with the key's column, and c has none");
        both.WeakestPartition.Should().Be("a");
    }

    [Fact]
    public void A_partition_attached_between_the_two_reads_never_makes_the_groups_outnumber_the_partitions()
    {
        PartitionedCover cover = ForeignKeyCoverage.JudgeAcrossPartitions([2], [], [OnPartition("a", 1), OnPartition("b", 1), OnPartition("c", 2)], 2);

        cover.Partitions.Should().Be(3, "the table read counted two, the index read found three with indexes of their own");
        cover.AtCover.Should().Be(2);
        cover.WithOwnIndexes.Should().Be(3);
        ForeignKeyCoverage.JudgeAcrossPartitions([2], [], [BTree(1)], 0).Partitions.Should().Be(0, "no groups: the count stands");
    }

    [Fact]
    public void An_index_of_the_table_that_covers_covers_every_partition_whatever_the_groups_hold()
    {
        PartitionedCover cover = ForeignKeyCoverage.JudgeAcrossPartitions([2], [], [BTree(2), OnPartition("a", 1), OnPartition("b", 7)], 5);

        cover.Cover.Should().Be(ForeignKeyCover.Covered);
        cover.AtCover.Should().Be(5);
    }

    [Fact]
    public void With_no_index_on_any_partition_it_is_exactly_the_plain_judgement()
    {
        foreach (CoveringIndexCandidate[] own in new[] { Array.Empty<CoveringIndexCandidate>(), [BTree(1)], [BTree(2)], [BTree(2, 3)], [BTree(3)] })
        {
            PartitionedCover across = ForeignKeyCoverage.JudgeAcrossPartitions([2, 3], [], own, 7);

            across.Cover.Should().Be(ForeignKeyCoverage.Judge([2, 3], [], own));
            across.AtCover.Should().Be(7);
            across.WithOwnIndexes.Should().Be(0);
            across.WeakestPartition.Should().BeNull();
        }
    }

    [Fact]
    public void The_badge_judges_partition_by_partition_only_when_the_table_has_partitions_and_an_index_on_one()
    {
        // The reproduction: parent_id on four partitions, each indexed on its own.
        IReadOnlyList<CoveringIndexCandidate> parsed = CatalogForeignKey.ParseIndexes(
            "[{\"l\": \"1\", \"a\": [1, 2], \"k\": [2], \"m\": \"btree\", \"p\": false, \"v\": true},"
            + " {\"l\": \"2\", \"a\": [1, 0, 3, 2], \"k\": [4], \"m\": \"btree\", \"p\": false, \"v\": true}]");

        PartitionedCovered([2], parsed, partitions: 2).Should().BeTrue();
        PartitionedCovered([2], parsed, partitions: 3).Should().BeFalse("a third partition has no index of its own");
        PartitionedCovered([2], parsed, partitions: null).Should().BeTrue("an unpartitioned table is judged as before: any usable index");
        PartitionedCovered([2], [BTree(1)], partitions: 3).Should().BeFalse();
        PartitionedCovered([2], [BTree(2)], partitions: 3).Should().BeTrue();
    }
}
