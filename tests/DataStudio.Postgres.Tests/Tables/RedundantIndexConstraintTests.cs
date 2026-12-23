using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Schema;
using DataStudio.Postgres.Services.Sources;
using static DataStudio.Postgres.Tests.Tables.LintBuilders;
using RedundancyKind = DataStudio.Database.Services.Schema.RedundancyKind;

namespace DataStudio.Postgres.Tests.Tables;

/// <summary>
/// T04 (#184): of two unique duplicates it reports the one that can go - never one a foreign key depends on or the
/// replica identity - words a constraint's index's removal, and calls an INCLUDE cover one.
/// </summary>
public sealed class RedundantIndexConstraintTests
{
    private static readonly StudioTable Parent = Host("parent");

    private const string Moves = " Meanwhile every insert, every update that is not HOT and every delete maintains both, and both take space in the buffer cache.";

    /// <summary>A valid b-tree on <paramref name="columns" />, the first <paramref name="keys" /> of them keys.</summary>
    private static HealthIndexRow Row(string name, string[] columns, int? keys = null, bool unique = false) => new()
    {
        Schema = Parent.Schema,
        Table = Parent.Table,
        Name = name,
        AccessMethod = "btree",
        Definition = "CREATE INDEX " + name + " ON " + Parent.Key + " USING btree (" + string.Join(", ", columns) + ")",
        Columns = columns,
        KeyColumnCount = keys ?? columns.Length,
        OperatorClasses = [.. columns.Take(keys ?? columns.Length).Select(static _ => 3126u)],
        Collations = [.. columns.Take(keys ?? columns.Length).Select(static _ => 100u)],
        Options = [.. columns.Take(keys ?? columns.Length).Select(static _ => (short) 0)],
        IsUnique = unique,
        Bytes = 8192,
        Scans = 1,
    };

    private static HealthIndexRow Email(string name, string? constraint = null, int keys = 0, bool replica = false) =>
        Row(name, ["email"], unique: true) with { ConstraintName = constraint, ReferencingKeys = keys, IsReplicaIdentity = replica };

    private static HealthVerdict Judge(params HealthIndexRow[] rows) =>
        new RedundantIndexCheck().Evaluate(new RedundantIndexFacts([.. rows.Select(x => LintBuilders.Index(Parent, x))]), Evaluation());

    [Theory]
    [InlineData("parent_email_key", "parent_email_idx")]
    [InlineData("a_email_key", "parent_email_idx")]
    public void A_plain_unique_index_is_reported_over_a_constraint_s_in_either_name_order(string constraintIndex, string plain)
    {
        HealthFinding finding = Judge(Email(constraintIndex, constraint: constraintIndex), Email(plain)).Findings.Should().ContainSingle().Subject;

        finding.Subject.Should().EndWith("." + plain);
        finding.WhyItMatters.Should().Be(
            "The index is an exact duplicate of " + constraintIndex + ", with the same predicate, operator classes, collations and order, "
            + "so every query that could use it can use " + constraintIndex + " instead." + Moves
            + " Keep " + constraintIndex + ": it backs the constraint " + constraintIndex + ". This one is a plain unique index, "
            + "which DROP INDEX removes while " + constraintIndex + " goes on refusing the same duplicates.");
        finding.Remedy.Should().BeNull("a unique index is never offered a drop statement");
    }

    [Fact]
    public void A_plain_index_a_foreign_key_depends_on_is_kept_and_the_constraint_s_index_reported_with_its_own_words()
    {
        HealthFinding finding = Judge(Email("parent_email_key", constraint: "parent_email_key"), Email("parent_email_idx", keys: 1))
            .Findings.Should().ContainSingle().Subject;

        finding.Subject.Should().EndWith(".parent_email_key");
        finding.WhyItMatters.Should().Be(
            "The index is an exact duplicate of parent_email_idx, with the same predicate, operator classes, collations and order, "
            + "so every query that could use it can use parent_email_idx instead." + Moves
            + " It backs the constraint parent_email_key, so Postgres refuses DROP INDEX: ALTER TABLE app.parent DROP CONSTRAINT "
            + "parent_email_key removes the constraint and its index, and parent_email_idx goes on refusing the same duplicates.");
        finding.Remedy.Should().BeNull();
    }

    [Fact]
    public void Nothing_is_reported_when_a_foreign_key_holds_both()
    {
        Judge(Email("parent_email_key", constraint: "parent_email_key", keys: 1), Email("parent_email_idx", keys: 1))
            .Findings.Should().BeEmpty();
    }

    [Fact]
    public void Of_two_constraints_the_name_that_sorts_last_is_reported_with_the_drop_constraint_words()
    {
        HealthFinding finding = Judge(Email("p_email_key", constraint: "p_email_key"), Email("p_email_key1", constraint: "p_email_key1"))
            .Findings.Should().ContainSingle().Subject;

        finding.Subject.Should().EndWith(".p_email_key1");
        finding.WhyItMatters.Should().Contain("ALTER TABLE app.parent DROP CONSTRAINT p_email_key1 removes the constraint and its index");
    }

    [Theory]
    [InlineData("a_twin", "z_replica")]
    [InlineData("z_twin", "a_replica")]
    public void The_replica_identity_index_is_kept_and_its_twin_reported(string twin, string replica)
    {
        HealthFinding finding = Judge(Email(replica, replica: true), Email(twin)).Findings.Should().ContainSingle().Subject;

        finding.Subject.Should().EndWith("." + twin);
        finding.WhyItMatters.Should().EndWith(
            " Keep " + replica + ": it is the table's replica identity. This one is a plain unique index, which DROP INDEX removes while "
            + replica + " goes on refusing the same duplicates.");
    }

    [Fact]
    public void Nothing_is_reported_when_one_is_held_by_a_key_and_the_other_is_the_replica_identity()
    {
        Judge(Email("a_held", keys: 2), Email("z_replica", replica: true)).Findings.Should().BeEmpty("neither can be dropped");
    }

    [Fact]
    public void An_index_that_only_adds_INCLUDE_columns_is_called_one_and_not_an_exact_duplicate()
    {
        HealthIndexRow plain = Row("by_a", ["a"], keys: 1);
        HealthIndexRow covering = Row("by_a_with_c", ["a", "c"], keys: 1);

        HealthFinding finding = Judge(plain, covering).Findings.Should().ContainSingle().Subject;

        finding.Subject.Should().EndWith(".by_a");
        finding.WhyItMatters.Should().StartWith(
            "The index has the same keys as by_a_with_c, which carries c besides as an INCLUDE column, with the same predicate, "
            + "operator classes, collations and order, so every query that could use it - an index-only scan too - can use by_a_with_c instead.");
        finding.Evidence.Should().Contain(new HealthEvidence("How", "the same keys, and the other carries INCLUDE (c) besides"));
    }

    [Fact]
    public void Several_INCLUDE_columns_are_listed_in_the_cover_s_order()
    {
        HealthFinding finding = Judge(Row("by_a", ["a"], keys: 1), Row("by_a_wide", ["a", "d", "c"], keys: 1)).Findings.Should().ContainSingle().Subject;

        finding.WhyItMatters.Should().StartWith("The index has the same keys as by_a_wide, which carries d, c besides as INCLUDE columns, ");
        finding.Evidence.Should().Contain(new HealthEvidence("How", "the same keys, and the other carries INCLUDE (d, c) besides"));
    }

    [Fact]
    public void INCLUDE_columns_in_another_order_are_a_duplicate()
    {
        HealthIndexRow first = Row("a_by_a", ["a", "b", "c"], keys: 1);
        HealthIndexRow second = Row("z_by_a", ["a", "c", "b"], keys: 1);

        IndexRedundancy.Covers(first, second).Should().Be(RedundancyKind.Duplicate);
        IndexRedundancy.Covers(second, first).Should().Be(RedundancyKind.Duplicate);
        IndexRedundancy.Find([first, second]).Should().ContainSingle().Which.Index.Should().BeSameAs(second);
    }

    [Fact]
    public void An_exact_duplicate_is_chosen_over_a_wider_INCLUDE_cover()
    {
        HealthIndexRow narrow = Row("z_by_a", ["a"], keys: 1);
        HealthIndexRow copy = Row("y_by_a", ["a"], keys: 1);
        HealthIndexRow wide = Row("a_by_a_with_c", ["a", "c"], keys: 1);

        RedundantIndex found = IndexRedundancy.Find([wide, narrow, copy]).Should().ContainSingle(x => x.Index == narrow).Subject;

        found.CoveredBy.Should().BeSameAs(copy);
        found.Kind.Should().Be(RedundancyKind.Duplicate);
    }

    [Fact]
    public void Keys_that_differ_only_in_direction_or_access_method_are_not_reported()
    {
        HealthIndexRow descending = Row("by_b_desc", ["b"], keys: 1) with { Options = [3] };
        HealthIndexRow pair = Row("by_b_a", ["b", "a"]);
        Judge(descending, pair).Findings.Should().BeEmpty();

        HealthIndexRow hash = Row("by_b_hash", ["b"]) with { AccessMethod = "hash" };
        HealthIndexRow btree = Row("by_b", ["b"]);
        Judge(hash, btree).Findings.Should().BeEmpty();
    }

    [Fact]
    public void Covers_and_IncludedBeyond_read_the_non_key_columns_as_sets()
    {
        HealthIndexRow a = Row("a", ["a"], keys: 1);
        HealthIndexRow ab = Row("ab", ["a", "b"], keys: 1);
        HealthIndexRow abc = Row("abc", ["a", "b", "c"], keys: 1);

        IndexRedundancy.Covers(ab, a).Should().Be(RedundancyKind.Include);
        IndexRedundancy.Covers(a, ab).Should().BeNull("the index's INCLUDE column b is not among the cover's");
        IndexRedundancy.Covers(abc, ab).Should().Be(RedundancyKind.Include);
        IndexRedundancy.Covers(ab, abc).Should().BeNull();
        IndexRedundancy.Covers(a, a with { Name = "a2" }).Should().Be(RedundancyKind.Duplicate);

        IndexRedundancy.IncludedBeyond(a, abc).Should().Equal("b", "c");
        IndexRedundancy.IncludedBeyond(ab, abc).Should().Equal("c");
        IndexRedundancy.IncludedBeyond(a, a).Should().BeEmpty();
    }

    [Fact]
    public void The_keep_rank_puts_a_key_before_the_replica_identity_before_the_origin_before_a_constraint()
    {
        int plain = RedundantIndexCheck.KeepRank(LintBuilders.Index(Parent, Email("p"), IndexOrigin.Host));
        int constraint = RedundantIndexCheck.KeepRank(LintBuilders.Index(Parent, Email("c", constraint: "c"), IndexOrigin.Host));
        int structural = RedundantIndexCheck.KeepRank(LintBuilders.Index(Parent, Email("s"), IndexOrigin.Structural));
        int eventStore = RedundantIndexCheck.KeepRank(LintBuilders.Index(Parent, Email("e"), IndexOrigin.EventStore));
        int replica = RedundantIndexCheck.KeepRank(LintBuilders.Index(Parent, Email("r", replica: true), IndexOrigin.Undeclared));
        int held = RedundantIndexCheck.KeepRank(LintBuilders.Index(Parent, Email("h", keys: 1), IndexOrigin.Undeclared));

        constraint.Should().BeGreaterThan(plain, "among equal origins a constraint's index outranks a plain one");
        structural.Should().BeGreaterThan(constraint, "the origin outranks a constraint");
        eventStore.Should().BeGreaterThan(constraint, "the origin outranks a constraint");
        replica.Should().BeGreaterThan(structural, "the replica identity outranks any origin");
        held.Should().BeGreaterThan(replica, "a key outranks the replica identity");
    }
}
