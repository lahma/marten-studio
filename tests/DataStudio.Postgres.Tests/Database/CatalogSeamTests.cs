using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Schema;

using Npgsql;

namespace DataStudio.Postgres.Tests.Database;

/// <summary>
/// The catalog seam of the database browser (D51, P204A): the neutral facts the kit reads are decoded once, where Postgres is read, so
/// every character a catalog spells a fact with maps to the one value the old code compared it with; the kit's gate takes "which
/// schema is the engine's own" from the engine it is built with; and the engine answers for its exceptions and its locator.
/// </summary>
public class CatalogSeamTests
{
    [Theory]
    [InlineData("r", "Table")]
    [InlineData("p", "PartitionedTable")]
    [InlineData("v", "View")]
    [InlineData("m", "MaterializedView")]
    [InlineData("f", "ForeignTable")]
    [InlineData("?", "Table")]
    public void A_relkind_decodes_to_the_kind_the_browser_lists(string relkind, string expected) =>
        CatalogDecoders.RelationKind(relkind).ToString().Should().Be(expected);

    [Theory]
    [InlineData("f", "Function")]
    [InlineData("p", "Procedure")]
    [InlineData("a", "Aggregate")]
    [InlineData("w", "WindowFunction")]
    public void A_prokind_decodes_to_the_kind_the_browser_lists(string prokind, string expected) =>
        CatalogDecoders.RoutineKind(prokind).ToString().Should().Be(expected);

    [Theory]
    [InlineData("e", "EnumType")]
    [InlineData("d", "DomainType")]
    [InlineData("r", "RangeType")]
    [InlineData("c", "CompositeType")]
    public void A_typtype_decodes_to_the_kind_the_browser_lists(string typtype, string expected) =>
        CatalogDecoders.TypeKind(typtype).ToString().Should().Be(expected);

    [Theory]
    [InlineData("p", "PrimaryKey")]
    [InlineData("u", "Unique")]
    [InlineData("c", "Check")]
    [InlineData("x", "Exclusion")]
    [InlineData("t", "ConstraintTrigger")]
    [InlineData("z", "Other")]
    public void A_contype_decodes_to_the_constraint_kind(string contype, string expected) =>
        CatalogDecoders.ConstraintKind(contype).ToString().Should().Be(expected);

    [Theory]
    [InlineData("f", "Function")]
    [InlineData("o", "Operator")]
    [InlineData("S", "Sequence")]
    [InlineData("t", "Type")]
    [InlineData("n", "Schema")]
    [InlineData("C", "Other")]
    [InlineData("T", "Other")]
    [InlineData("D", "Other")]
    public void A_dependency_kind_character_decodes_to_what_the_view_refers_to(string kind, string expected) =>
        CatalogDecoders.ReferenceKind(kind).ToString().Should().Be(expected);

    [Theory]
    [InlineData("r", "restrict")]
    [InlineData("c", "cascade")]
    [InlineData("n", "set null")]
    [InlineData("d", "set default")]
    [InlineData("a", "no action")]
    public void A_foreign_key_action_code_decodes_to_the_words_the_page_shows(string code, string expected) =>
        CatalogDecoders.ForeignKeyAction(code).Should().Be(expected);

    [Theory]
    [InlineData(17, "AFTER", new[] { "UPDATE" }, true)]
    [InlineData(23, "BEFORE", new[] { "INSERT", "UPDATE" }, true)]
    [InlineData(5, "AFTER", new[] { "INSERT" }, true)]
    [InlineData(69, "INSTEAD OF", new[] { "INSERT" }, true)]
    [InlineData(8 | 32, "AFTER", new[] { "DELETE", "TRUNCATE" }, false)]
    public void A_tgtype_decodes_to_timing_events_and_row_level(int tgtype, string timing, string[] events, bool row)
    {
        CatalogDecoders.TriggerTiming(tgtype).Should().Be(timing);
        CatalogDecoders.TriggerEvents(tgtype).Should().Equal(events);
        CatalogDecoders.TriggerForEachRow(tgtype).Should().Be(row);
    }

    [Fact]
    public void A_keys_cover_is_judged_where_the_catalog_is_read_and_a_key_with_no_columns_says_nothing()
    {
        CatalogDecoders.Covered([], [], [], []).Should().BeNull();
        CatalogDecoders.Covered([2], [], [], []).Should().BeFalse();
        CatalogDecoders.Covered([2], [], [new CoveringIndexCandidate([2], true, false, "btree")], []).Should().BeTrue();
        CatalogDecoders.Covered([2], [], [new CoveringIndexCandidate([2], true, false, "btree")], [2]).Should().BeFalse("the lookup casts the column, so no index on it serves it");
    }

    [Fact]
    public void The_kits_gate_takes_which_schema_is_a_system_schema_from_its_engine_and_not_from_Postgres()
    {
        // An engine that calls "sys_" its own: "pg_catalog" is an ordinary name to it, and "sys_a" is never browsable.
        DatabaseGate gate = new(
            ["public"],
            [new CatalogSchema("public", true, false), new CatalogSchema("sys_a", true, false), new CatalogSchema("pg_catalog", true, false)],
            ["*"],
            capabilityEnabled: true,
            readOnly: false,
            authorized: true,
            new DatabaseObjectClassifier([], hidesDocumentTypes: false),
            PostgresText.Instance,
            new SysPrefixEngine());

        gate.VisibleSchemas.Should().Contain("pg_catalog", "the engine does not call it its own").And.NotContain("sys_a", "the engine does");
        gate.IsWithheld("sys_a").Should().BeFalse("a system schema is not withheld: it is never listed at all");
        gate.WithheldSchemas.Should().NotContain("sys_a");

        // The same live list over Postgres's own rule is the other way round.
        DatabaseGate postgres = new(
            ["public"],
            [new CatalogSchema("public", true, false), new CatalogSchema("sys_a", true, false), new CatalogSchema("pg_catalog", true, false)],
            ["*"],
            capabilityEnabled: true,
            readOnly: false,
            authorized: true,
            new DatabaseObjectClassifier([], hidesDocumentTypes: false),
            PostgresText.Instance,
            PostgresEngine.ForRole());

        postgres.VisibleSchemas.Should().Contain("sys_a").And.NotContain("pg_catalog");
    }

    [Fact]
    public void The_engine_knows_a_catalog_failure_a_scope_failure_and_its_own_locator()
    {
        PostgresEngine engine = PostgresEngine.ForRole("reader");

        engine.ReadIdentity.Should().Be("reader");
        PostgresEngine.ForRole().ReadIdentity.Should().BeEmpty();

        engine.IsCatalogFailure(new NpgsqlException("down")).Should().BeTrue();
        engine.IsCatalogFailure(new TimeoutException()).Should().BeTrue();
        engine.IsCatalogFailure(new OperationCanceledException()).Should().BeFalse("a cancellation is not a failure to render");
        engine.IsCatalogFailure(new ArgumentException("bug")).Should().BeFalse();

        engine.ClassifyScopeFailure(new NpgsqlException("down")).Kind.Should().Be(DatabaseEngineFailure.Unreachable);
        engine.ClassifyScopeFailure(new KeyNotFoundException("host")).Kind.Should().Be(DatabaseEngineFailure.None);

        engine.LocatorName.Should().Be("ctid");

        CatalogRelation Relation(DatabaseObjectKind kind) =>
            new(1, "public", "t", kind, null, 0, false, true, false, true, 0, null, null, false);

        engine.LocatorFor(Relation(DatabaseObjectKind.Table))!.Name.Should().Be("ctid");
        engine.LocatorFor(Relation(DatabaseObjectKind.MaterializedView)).Should().NotBeNull();
        engine.LocatorFor(Relation(DatabaseObjectKind.View)).Should().BeNull();
        engine.LocatorFor(Relation(DatabaseObjectKind.PartitionedTable)).Should().BeNull("a ctid repeats from one partition to the next");
        engine.LocatorFor(Relation(DatabaseObjectKind.ForeignTable)).Should().BeNull();
    }

    private sealed class SysPrefixEngine : IDatabaseEngine
    {
        public string ReadIdentity => string.Empty;

        public string LocatorName => "rowid";

        public bool IsSystemSchema(string schema) => schema.StartsWith("sys_", StringComparison.Ordinal);

        public bool IsQuotable(string? name) => name is not null;

        public bool IsCatalogFailure(Exception exception) => false;

        public string DescribeCatalogFailure(Exception exception, IReadOnlySet<string>? withheldSchemas) => exception.Message;

        public string? DescribeEngineFailure(Exception exception) => null;

        public string FailureTitle(DataStudio.Database.Services.Database.TableRowError error, bool rowSecurity) => "The read failed";

        public string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas) => message;

        public DatabaseEngineFailureInfo ClassifyScopeFailure(Exception exception) => DatabaseEngineFailureInfo.Other;

        public bool IsKeyValue(string key) => true;

        public KeyPresentation PresentKey(string key) => new(key, false);

        public string? KeyFromCell(DataStudio.Database.Services.Query.SqlCell cell) => cell.Text;

        public RowLocator? LocatorFor(CatalogRelation relation) => null;
    }
}
