using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Relationships;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Relationships;

namespace DataStudio.Postgres.Tests.Database;

/// <summary>
/// The browser's row seam (D51, P204B): the kit's service judges a relation with no row estimate through the engine's row source - from the catalog facts in
/// hand, and only where the engine says so by a bounded probe - and Postgres answers exactly as the service did before the seam. What only a store's own
/// tables change in the Relationships graph is a rule the module registers, and the kit's default says none of them is anything.
/// </summary>
public class RowSeamTests
{
    private static CatalogRelation Relation(long? estimated, long sizeBytes = 0) =>
        new(1, "legacy", "things", DatabaseObjectKind.Table, estimated, sizeBytes, false, true, false, true, 0, null, null, true);

    // ---------------------------------------------------------------------------------------------------
    // The withhold judgement: Large and Small are the engine's answer, Probe runs the probe and only then
    // ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Large", true)]
    [InlineData("Small", false)]
    public async Task The_kit_takes_a_judgement_of_large_or_small_as_it_is_and_never_probes(string judgement, bool expected)
    {
        var rows = new JudgingRowSource(Enum.Parse<RowSizeJudgement>(judgement), probeSays: !expected);

        bool large = await TableRowService.NoEstimateIsLargeAsync(rows, Relation(null), () => rows.ProbeAsync(Relation(null), 100_000));

        large.Should().Be(expected);
        rows.Probes.Should().BeEmpty("the engine settled it from the catalog facts, so no statement runs");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_kit_runs_the_probe_only_when_the_engine_asks_for_one_and_takes_its_answer(bool above)
    {
        var rows = new JudgingRowSource(RowSizeJudgement.Probe, probeSays: above);

        bool large = await TableRowService.NoEstimateIsLargeAsync(rows, Relation(null), () => rows.ProbeAsync(Relation(null), 100_000));

        large.Should().Be(above);
        rows.Probes.Should().Equal(("legacy", "things", 100_000L));
    }

    [Fact]
    public void Postgres_walks_by_ctid_from_14_and_before_it_pages_by_offset_and_says_so()
    {
        RowWalkCapabilities thirteen = PostgresRowSource.Walk(new Version(13, 9));
        RowWalkCapabilities fourteen = PostgresRowSource.Walk(new Version(14, 0));

        thirteen.KeysetOnLocator.Should().BeFalse();
        thirteen.NoLocatorNote.Should().Be("Postgres before 14 cannot range-scan by ctid, so a table with no key pages by offset.");
        fourteen.KeysetOnLocator.Should().BeTrue();
        PostgresRowSource.Walk(new Version(18, 1)).KeysetOnLocator.Should().BeTrue();
    }

    [Fact]
    public void Postgres_judges_a_table_it_has_never_analysed_by_its_heap_alone_and_never_asks_for_a_probe()
    {
        long pages = CountEstimator.MaxSpeculativePages;

        PostgresRowSource.Judge(Relation(null, sizeBytes: pages * 8192L)).Should().Be(RowSizeJudgement.Small, "exactly the limit is not past it");
        PostgresRowSource.Judge(Relation(null, sizeBytes: (pages + 1) * 8192L)).Should().Be(RowSizeJudgement.Large);
        PostgresRowSource.Judge(Relation(null, sizeBytes: 0)).Should().Be(RowSizeJudgement.Small);
    }

    [Fact]
    public async Task D8s_rule_is_the_kits_and_the_probe_runs_for_an_unknown_estimate_only()
    {
        int probes = 0;
        Task<bool> Probe()
        {
            probes++;
            return Task.FromResult(false);
        }

        (await DatabaseCountPolicy.MayCountExactlyAsync(DocumentCount.Estimate(99), 100, Probe)).Should().BeTrue();
        (await DatabaseCountPolicy.MayCountExactlyAsync(DocumentCount.Estimate(101), 100, Probe)).Should().BeFalse();
        (await DatabaseCountPolicy.MayCountExactlyAsync(DocumentCount.Unavailable, 100, Probe)).Should().BeFalse();
        probes.Should().Be(0);

        (await DatabaseCountPolicy.MayCountExactlyAsync(DocumentCount.Unknown, 100, Probe)).Should().BeTrue("the probe said it is not above the threshold");
        probes.Should().Be(1);
    }

    // ---------------------------------------------------------------------------------------------------
    // The graph's rules: the kit's default keeps a table a table, the Postgres module's are today's
    // ---------------------------------------------------------------------------------------------------

    private static PhysicalForeignKey MartenKey() =>
        new("public", "mt_events", ["stream_id"], "public", "mt_streams", ["id"], "fk_events_stream", "NO ACTION", "NO ACTION");

    [Fact]
    public void The_kits_default_keeps_a_table_called_mt_something_and_the_Postgres_rules_drop_it_as_before()
    {
        // The source's own schema is "public", so both ends are in a schema the visitor is shown, and with no gate neither can be placed.
        var nodes = new RelationshipNodeSet([], [], ["public"]);

        RelationshipGraph plain = RelationshipGraphBuilder.Build(nodes, [], [MartenKey()], DateTimeOffset.UnixEpoch, PostgresText.Instance);
        RelationshipGraph marten = RelationshipGraphBuilder.Build(
            nodes, [], [MartenKey()], DateTimeOffset.UnixEpoch, PostgresText.Instance, new PostgresRelationshipGraphRules());

        plain.Unmatched.Should().ContainSingle("a host with no store's tables sees an mt_ table as any table: a key between two it cannot place is listed");
        marten.Unmatched.Should().BeEmpty("Marten's bookkeeping is never a relationship between the application's own tables");
        marten.Edges.Should().BeEmpty();
    }

    [Theory]
    [InlineData("mt_events", true)]
    [InlineData("MT_streams", true)]
    [InlineData("mt_doc_order", false)]
    [InlineData("orders", false)]
    public void The_Postgres_rules_say_what_is_bookkeeping_and_what_is_a_discovered_collection(string table, bool bookkeeping)
    {
        PostgresRelationshipGraphRules rules = new();

        rules.IsBookkeeping(table).Should().Be(bookkeeping);
        rules.IsDiscoveredCollection(table).Should().Be(table.StartsWith("mt_doc_", StringComparison.OrdinalIgnoreCase));
        RelationshipGraphRules.None.IsBookkeeping(table).Should().BeFalse();
        RelationshipGraphRules.None.IsDiscoveredCollection(table).Should().BeFalse();
    }

    [Fact]
    public void A_keys_own_column_is_the_first_that_is_not_the_tenant_under_the_Postgres_rules_and_the_first_under_the_default()
    {
        string[] columns = ["tenant_id", "customer_id"];

        new PostgresRelationshipGraphRules().PrimaryColumn(columns).Should().Be("customer_id");
        RelationshipGraphRules.None.PrimaryColumn(columns).Should().Be("tenant_id");
        RelationshipGraphRules.None.PrimaryColumn([]).Should().BeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------
    // The locator: the one name a page, a cell key and a note say
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void The_locator_is_named_once_by_the_engine_and_the_plan_says_it()
    {
        PostgresEngine engine = PostgresEngine.ForRole();
        CatalogRelation table = Relation(100);
        RowWalkCapabilities walk = new(KeysetOnLocator: true, "no");

        TableRowPlan plan = TableRowService.Plan(
            table, [], null, TableRowPagingPreference.Keyset, null, false, walk, engine, PostgresText.Instance);

        engine.LocatorName.Should().Be("ctid");
        plan.LocatorName.Should().Be(engine.LocatorName);
        plan.Mode.Should().Be(TableRowPagingMode.Locator);
        plan.Note.Should().Be("No key, so it pages by physical position (ctid). A row that is updated can move and appear again.");
        plan.Describe(0).OrderColumns.Should().Equal("ctid");

        engine.LocatorFor(table)!.Name.Should().Be(engine.LocatorName, "the plan's note and a cell's key are the one name, from either member");

        TableRowService.KeyOf(null, engine.LocatorFor(table), new Dictionary<string, string> { [engine.LocatorName] = "(0,1)" }, allowLocator: true, engine.IsQuotable)!
            .Locator.Should().Be("(0,1)");
    }

    // ---------------------------------------------------------------------------------------------------
    // What the reader decodes once, so a source never writes a Postgres letter
    // ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("", "None")]
    [InlineData("a", "Always")]
    [InlineData("d", "ByDefault")]
    public void An_identity_column_is_decoded_where_it_is_read(string attidentity, string expected) =>
        CatalogDecoders.Identity(attidentity).ToString().Should().Be(expected);

    [Theory]
    [InlineData("", "None")]
    [InlineData("s", "Stored")]
    [InlineData("v", "Virtual")]
    public void A_generated_column_is_decoded_where_it_is_read(string attgenerated, string expected) =>
        CatalogDecoders.Generated(attgenerated).ToString().Should().Be(expected);

    [Theory]
    [InlineData("i", "Immutable")]
    [InlineData("s", "Stable")]
    [InlineData("v", "Volatile")]
    public void A_routines_volatility_is_decoded_where_it_is_read(string provolatile, string expected) =>
        CatalogDecoders.Volatility(provolatile).ToString().Should().Be(expected);

    [Theory]
    [InlineData("O", "Enabled")]
    [InlineData("D", "Disabled")]
    [InlineData("R", "ReplicaOnly")]
    [InlineData("A", "Always")]
    public void A_triggers_state_is_decoded_where_it_is_read(string tgenabled, string expected) =>
        CatalogDecoders.TriggerState(tgenabled).ToString().Should().Be(expected);

    /// <summary>A row source that settles a size as it is told and records the probes it was asked for.</summary>
    private sealed class JudgingRowSource(RowSizeJudgement judgement, bool probeSays) : IDatabaseRowSource
    {
        public List<(string Schema, string Name, long Threshold)> Probes { get; } = [];

        public RowSizeJudgement JudgeSize(CatalogRelation relation) => judgement;

        /// <summary>The probe the service runs on the session it already has: recorded, never a read of its own.</summary>
        public Task<bool> ProbeAsync(CatalogRelation relation, long threshold)
        {
            Probes.Add((relation.Schema, relation.Name, threshold));
            return Task.FromResult(probeSays);
        }

        public IRowStatement BuildList(TableRowListSpec spec) => throw new NotSupportedException();

        public IRowStatement BuildRow(string schema, string name, IReadOnlyList<TableRowColumnRead> columns, IReadOnlyList<string> keyColumns, IReadOnlyList<string> keyValues, string? locator, TableRowCaps caps) => throw new NotSupportedException();

        public IRowStatement BuildCell(string schema, string name, TableRowColumnRead column, IReadOnlyList<string> keyColumns, IReadOnlyList<string> keyValues, string? locator, int cap) => throw new NotSupportedException();

        public IRowStatement BuildCount(string schema, string name, IReadOnlyList<RowFilterTerm> filter, long cap) => throw new NotSupportedException();

        public IRowStatement BuildKeyRead(string schema, string name, IReadOnlyList<string> keyColumns, IReadOnlyList<string> keyValues, IReadOnlyList<string> wanted, string? locator = null) => throw new NotSupportedException();

        public IRowStatement BuildExists(string schema, string name, IReadOnlyList<string> columns, IReadOnlyList<string> values) => throw new NotSupportedException();

        public IRowStatement BuildInboundCount(string schema, string table, IReadOnlyList<string> columns, IReadOnlyList<string> values) => throw new NotSupportedException();

        public SqlCellKind KindOf(string? type) => throw new NotSupportedException();

        public bool IsReadFailure(Exception exception) => throw new NotSupportedException();

        public TableRowError Describe(Exception exception, CatalogRelation? relation) => throw new NotSupportedException();

        public bool IsExpected(TableRowError error, Exception exception) => throw new NotSupportedException();

        public string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas, IEnumerable<string?> boundText) => throw new NotSupportedException();

        public Task<IDatabaseRowSession> BeginReadAsync(DatabaseRowGrant grant, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
