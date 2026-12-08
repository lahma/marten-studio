using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Diagnostics;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Sources;

using Microsoft.Extensions.Logging.Abstractions;

using static DataStudio.Postgres.Tests.Diagnostics.DiagnosticsTestFacts;

namespace DataStudio.Postgres.Tests.Diagnostics;

/// <summary>
/// The indexes section of the studio's download (packet 760-IX): the Storage page's rule for a table's name - a table in a schema the
/// database browser withholds from this visitor has its indexes left out and counted - and the browser's for a definition - it is
/// structure, shown through the gate's mask - over a real <see cref="DatabaseGate" />, never the diagnostics API's gate.
/// </summary>
public class VisitorIndexInventoryTests
{
    private static readonly StudioTable Orders = new("public", "orders", StudioTableKind.Relational, StudioTableOwnership.Owned);
    private static readonly StudioTable Salaries = new("hr", "salaries", StudioTableKind.Relational, StudioTableOwnership.Other) { GatedSchemas = ["hr"] };

    private sealed class HiddenDocument;

    /// <summary>A gate that admits <c>public</c> only: <c>hr</c> is live and withheld.</summary>
    private static DatabaseGate PublicOnly() => new(
        ["public"],
        [new CatalogSchema("public", true, false), new CatalogSchema("hr", true, false)],
        ["public"],
        capabilityEnabled: true,
        readOnly: false,
        authorized: true,
        new DatabaseObjectClassifier([]),
        PostgresText.Instance,
        PostgresEngine.ForRole());

    private static IndexFacts Index(StudioTable table, string name, string definition, params string[] columns) =>
        new(
            table,
            new HealthIndexRow
            {
                Schema = table.Schema,
                Table = table.Table,
                Name = name,
                AccessMethod = "btree",
                Definition = definition,
                Columns = columns,
                KeyColumnCount = columns.Length,
                Bytes = 100,
                Scans = 1,
            },
            IndexOrigin.Host);

    private static HealthSweep SweepOf(StudioTable[] tables, params IndexFacts[] indexes) =>
        Sweep() with
        {
            Shared = new Dictionary<string, object>
            {
                [HealthTables.SetKey] = new FakeSet(tables),
                [HealthTables.IndexesKey] = new HealthIndexRead(indexes, new HashSet<string>(StringComparer.Ordinal)),
            },
        };

    private static IndexInventoryResult Visitor(HealthSweep sweep, DatabaseGate? gate, Func<Type, bool>? visible = null)
    {
        (Func<StudioTable, bool> mayName, Func<string, string> redact) = VisitorIndexInventory.Screen(gate);
        return IndexInventory.FromSweep(sweep, mayName, redact, visible);
    }

    private static VisitorIndexInventory Service() =>
        new(PostgresSettings.Of(new PostgresOptions()), null!, null!, null!, null!, null!, NullLogger<VisitorIndexInventory>.Instance);

    [Fact]
    public void A_table_in_a_schema_the_browser_withholds_has_its_indexes_left_out_and_counted()
    {
        HealthSweep sweep = SweepOf(
            [Orders, Salaries],
            Index(Orders, "orders_pkey", "CREATE UNIQUE INDEX orders_pkey ON public.orders USING btree (id)", "id"),
            Index(Salaries, "salaries_pkey", "CREATE UNIQUE INDEX salaries_pkey ON hr.salaries USING btree (id)", "id"));

        IndexInventoryResult result = Visitor(sweep, PublicOnly());

        result.Section.Indexes.Select(static x => x.Name).Should().Equal("orders_pkey");
        result.TablesWithheld.Should().Be(1);
        ToJson(result).Should().NotContain("salaries", "a withheld table is never half-named");
    }

    [Fact]
    public void A_withheld_schemas_name_inside_a_definition_or_a_column_is_masked_by_the_gate()
    {
        HealthSweep sweep = SweepOf(
            [Orders],
            Index(Orders, "orders_expr", "CREATE INDEX orders_expr ON public.orders USING btree (hr.salary_band(amount)) INCLUDE (total)", "hr.salary_band(amount)", "total"));

        PostgresIndex index = Visitor(sweep, PublicOnly()).Section.Indexes.Single();

        index.Definition.Should().Contain(WithheldNames.Token).And.NotContain("hr.");
        index.KeyColumns.Should().Equal(WithheldNames.Token + ".salary_band(amount)", "total");
        index.Name.Should().Be("orders_expr");
    }

    [Fact]
    public void A_definition_in_a_visible_schema_is_shown_as_it_is_and_needs_no_capability_of_its_own()
    {
        HealthSweep sweep = SweepOf(
            [Orders],
            Index(Orders, "orders_pkey", "CREATE UNIQUE INDEX orders_pkey ON public.orders USING btree (id)", "id"));

        Visitor(sweep, PublicOnly()).Section.Indexes.Single().Definition.Should().Be("CREATE UNIQUE INDEX orders_pkey ON public.orders USING btree (id)");
    }

    [Fact]
    public void A_gate_that_could_not_be_read_fails_closed_tables_beyond_the_sources_own_schemas_are_out_and_no_definition_is_shown()
    {
        HealthSweep sweep = SweepOf(
            [Orders, Salaries],
            Index(Orders, "orders_pkey", "CREATE UNIQUE INDEX orders_pkey ON public.orders USING btree (id)", "id"),
            Index(Salaries, "salaries_pkey", "CREATE UNIQUE INDEX salaries_pkey ON hr.salaries USING btree (id)", "id"));

        IndexInventoryResult result = Visitor(sweep, null);

        result.Section.Indexes.Select(static x => x.Name).Should().Equal("orders_pkey");
        result.TablesWithheld.Should().Be(1);
        result.Section.Indexes[0].Definition.Should().Be(VisitorIndexInventory.DefinitionNotShown);
        result.Section.Indexes[0].KeyColumns.Should().Equal(VisitorIndexInventory.DefinitionNotShown);
    }

    [Fact]
    public void A_hidden_document_types_table_is_absent_for_a_visitor_too_and_is_not_counted_as_a_withheld_schema()
    {
        StudioTable hidden = new("public", "mt_doc_hiddendocument", StudioTableKind.DocumentTable, StudioTableOwnership.Owned) { DocumentTypes = [typeof(HiddenDocument)] };
        HealthSweep sweep = SweepOf(
            [hidden, Orders],
            Index(hidden, "mt_doc_hiddendocument_pkey", "CREATE UNIQUE INDEX mt_doc_hiddendocument_pkey ON public.mt_doc_hiddendocument USING btree (id)", "id"),
            Index(Orders, "orders_pkey", "CREATE UNIQUE INDEX orders_pkey ON public.orders USING btree (id)", "id"));

        IndexInventoryResult result = Visitor(sweep, PublicOnly(), static type => type != typeof(HiddenDocument));

        result.Section.Indexes.Select(static x => x.Name).Should().Equal("orders_pkey");
        result.TablesWithheld.Should().Be(0);
        ToJson(result).Should().NotContain("hiddendocument");
    }

    [Fact]
    public void The_sentence_for_left_out_tables_names_what_the_browser_needs_or_that_its_gate_could_not_be_read()
    {
        VisitorIndexInventory service = Service();

        service.GatedReason(1, gateRead: true).Should()
            .StartWith("The indexes of 1 table are left out: it sits in a schema the database browser does not show you (it needs ")
            .And.Contain("BrowseDatabase")
            .And.Contain("the write policy and a BrowsableSchemas entry for that schema");
        service.GatedReason(3, gateRead: true).Should().StartWith("The indexes of 3 tables are left out: they sit in a schema the database browser does not show you");
        service.GatedReason(2, gateRead: false).Should().Contain("could not be checked against the database browser's gate for you");
    }

    private static string ToJson(IndexInventoryResult result) =>
        DiagnosticsJsonTests.Minimal().With(result.Section).ToJson();

    private sealed class FakeSet(IReadOnlyList<StudioTable> tables) : IStudioTableSet
    {
        public IReadOnlyList<StudioTable> Tables { get; } = tables;

        public string? Coverage => null;

        public StudioTable? Find(string schema, string table) => Tables.FirstOrDefault(x => x.Schema == schema && x.Table == table);

        public IndexOrigin OriginOf(HealthIndexRow index, StudioTable table) => IndexOrigin.Host;
    }
}

/// <summary>The indexes service of a component test that is not about indexes: the visitor is shown no section.</summary>
internal sealed class NoIndexes : IVisitorIndexInventory
{
    public Task<VisitorIndexesView> GetAsync(StudioScope scope, CancellationToken cancellationToken = default) => Task.FromResult(VisitorIndexesView.None);
}

internal static class SnapshotIndexExtensions
{
    /// <summary>The snapshot with this indexes section, for the JSON a download would hold.</summary>
    public static PostgresDiagnosticsSnapshot With(this PostgresDiagnosticsSnapshot snapshot, PostgresIndexesSection section) => snapshot with { Indexes = section };
}
