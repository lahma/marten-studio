using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

using Marten;
using Marten.Schema;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Query;
using DataStudio.Marten.Tests.Conventions;
using DataStudio.Marten.Tests.Sql;

using DataStudio.Postgres.Services.Query;

namespace DataStudio.Marten.Tests.Statements;

/// <summary>A document the plan insights are judged against: a plain member, a nested one and a number.</summary>
public sealed class PlanDoc
{
    public Guid Id { get; set; }

    public string Color { get; set; } = string.Empty;

    public int Number { get; set; }

    public PlanAddress Address { get; set; } = new();

    public List<string> Tags { get; set; } = [];

    public List<PlanChild> Children { get; set; } = [];
}

/// <summary>An element of <see cref="PlanDoc.Children" />.</summary>
public sealed class PlanChild
{
    public string Name { get; set; } = string.Empty;
}

/// <summary>A nested member of <see cref="PlanDoc" />.</summary>
public sealed class PlanAddress
{
    public string City { get; set; } = string.Empty;
}

/// <summary>A document with a GIN index on its data.</summary>
public sealed class GinDoc
{
    public Guid Id { get; set; }

    public string Color { get; set; } = string.Empty;
}

/// <summary>A conjoined-tenant document, with a computed index.</summary>
public sealed class TenantPlanDoc
{
    public Guid Id { get; set; }

    public string Color { get; set; } = string.Empty;
}

/// <summary>A soft-deleted document, with a computed index.</summary>
public sealed class SoftPlanDoc
{
    public Guid Id { get; set; }

    public string Color { get; set; } = string.Empty;
}

/// <summary>A document two of whose members are written under one key.</summary>
public sealed class ClashingDoc
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("Name")]
    public string Alias { get; set; } = string.Empty;

    [JsonPropertyName("shade")]
    public string Colour { get; set; } = string.Empty;

    [JsonIgnore]
    public string Secret { get; set; } = string.Empty;
}

/// <summary>
/// 1.0-P3C: Data Studio's plan insights P26 to P28 - judged against the document tables a store declares, from plans in the shape
/// Marten's own statements have, with no Postgres and no store connection.
/// </summary>
public class MartenPlanInsightsTests
{
    private const string Schema = SqlTestStore.Schema;

    private static MartenPlanTable Table<T>(Action<StoreOptions>? configure = null, JsonNamingPolicy? naming = null) =>
        MartenPlanTable.From(SqlTestStore.DocumentType<T>(configure), naming);

    private static string Plain(string root) => "[{\"Plan\": " + root + "}]";

    private static string Analyzed(string root) => "[{\"Plan\": " + root + ", \"Planning Time\": 0.1, \"Execution Time\": 1.0}]";

    private static QueryPlan Fixture(string name) =>
        QueryPlanReader.Read(File.ReadAllText(RepositoryRoot.Combine("tests", "DataStudio.Marten.Tests", "Statements", name + ".json"))).Plan
        ?? throw new InvalidOperationException(name + " is not a plan");

    private static string Seq(string table, string filter, bool analyzed = true, int kept = 480, int removed = 99_520, string schema = Schema, int planRows = 500) =>
        (analyzed ? Analyzed : (Func<string, string>) Plain)(
            "{\"Node Type\": \"Seq Scan\", \"Schema\": \"" + schema + "\", \"Relation Name\": \"" + table + "\", \"Alias\": \"d\", \"Plan Rows\": " + planRows + ", \"Filter\": \""
            + filter.Replace("\"", "\\\"", StringComparison.Ordinal) + "\""
            + (analyzed ? ", \"Actual Rows\": " + kept + ", \"Actual Loops\": 1, \"Rows Removed by Filter\": " + removed : string.Empty) + "}");

    private static QueryPlan Plan(string json) =>
        QueryPlanReader.Read(json).Plan ?? throw new InvalidOperationException("not a plan");

    private static List<PlanInsightFinding> Findings(QueryPlan plan, params MartenPlanTable[] tables) =>
        [.. MartenPlanInsights.Evaluate(plan, null, tables).Findings];

    // -----------------------------------------------------------------------------------------------
    // P26
    // -----------------------------------------------------------------------------------------------

    [Fact]
    public void P26_fires_on_a_sequential_scan_filtering_a_json_member_and_writes_the_Duplicate_line()
    {
        QueryPlan plan = Fixture("p26-fires");

        PlanInsightFinding finding = Findings(plan, Table<PlanDoc>()).Should().ContainSingle().Subject;

        finding.Insight.Should().BeSameAs(MartenPlanInsights.JsonFilterWithoutIndex);
        finding.Insight.Code.Should().Be("P26");
        finding.Remedy.Should().Contain("options.Schema.For<PlanDoc>().Duplicate(x => x.Color);");
        finding.Remedy.Should().Contain("drops an index its configuration does not declare");
        finding.Message.Should().Contain("PlanDoc documents").And.Contain("Color").And.Contain("100,000").And.Contain("480");
        finding.Remedy.Should().NotContain("CREATE INDEX", "a remedy is a StoreOptions line, never DDL");
    }

    [Fact]
    public void P26_fires_on_a_plain_plan_too()
    {
        MartenPlanInsights.Evaluate(Plan(Seq("mt_doc_plandoc", "((d.data ->> 'Color'::text) = $1)", analyzed: false)), Estimated(1_000_000), [Table<PlanDoc>()])
            .Findings.Should().ContainSingle(static x => x.Insight.Code == "P26");
    }

    private static List<MartenTableEstimate> Rows(double? rows, string table = "mt_doc_plandoc") => [new MartenTableEstimate(Schema, table, rows)];

    [Fact]
    public void P26_on_a_plain_plan_judges_by_the_estimates_the_contributor_read_and_says_so()
    {
        MartenPlanTable table = Table<PlanDoc>();

        List<PlanInsightFinding> Judge(IReadOnlyList<MartenTableEstimate>? estimates, PlanFacts? facts = null) =>
            [.. MartenPlanInsights.Evaluate(Plan(Seq("mt_doc_plandoc", ColorFilter, analyzed: false)), facts, [table], estimates).Findings];

        Judge(Rows(1_000_000)).Should().ContainSingle(static x => x.Insight.Code == "P26").Which.Message
            .Should().Contain("(the planner expects 500 of the table's ~1,000,000 rows to match)");
        Judge(Rows(50)).Should().BeEmpty("a table of fifty documents is read whole by any plan: the issue's case");
        Judge(Rows(null)).Should().ContainSingle(static x => x.Insight.Code == "P26").Which.Message
            .Should().Contain("(the studio has no row estimate for this table here, so it cannot tell whether the table is small enough that reading it whole is the right plan)");
        Judge(null).Should().ContainSingle(static x => x.Insight.Code == "P26").Which.Message
            .Should().Contain("the studio has no row estimate for this table here");
        Judge(Rows(1_000_000, "mt_doc_other")).Should().ContainSingle().Which.Message.Should().Contain("the studio has no row estimate");

        // The facts win where they cover the scan: the contributor's estimate is not consulted.
        Judge(Rows(50), Estimated(1_000_000)).Should().ContainSingle().Which.Message.Should().Contain("~1,000,000 rows to match");
        Judge(Rows(1_000_000), Estimated(50)).Should().BeEmpty();
    }

    [Fact]
    public void P26_under_ANALYZE_says_what_it_read_and_kept_and_over_loops_says_about()
    {
        MartenPlanTable table = Table<PlanDoc>();

        Findings(Plan(Seq("mt_doc_plandoc", ColorFilter)), table).Single().Message
            .Should().Contain("(it read 100,000 rows to keep 480)").And.Contain("100,000").And.Contain("480");

        string looped = Analyzed(
            "{\"Node Type\": \"Seq Scan\", \"Schema\": \"" + Schema + "\", \"Relation Name\": \"mt_doc_plandoc\", \"Alias\": \"d\", \"Filter\": \""
            + ColorFilter + "\", \"Actual Rows\": 0, \"Actual Loops\": 1000, \"Rows Removed by Filter\": 1000}");

        Findings(Plan(looped), table).Single().Message.Should().Contain("(it read about 1,000,000 rows to keep at most 500)");
    }

    [Fact]
    public void P28_over_more_than_one_loop_says_about_and_at_most()
    {
        PlanInsightFinding finding = Findings(
                Plan(IndexLoops("(d.tenant_id = 'a'::text)", "0", 100, 500).Replace("mt_doc_plandoc", "mt_doc_tenantplandoc", StringComparison.Ordinal)),
                Table<TenantPlanDoc>(Tenanted))
            .Single(static x => x.Insight.Code == "P28");

        finding.Message.Should().Contain("returned at most 50 rows and threw away about 50,000 more with its filter, which tests");

        Findings(Plan(P28("mt_doc_tenantplandoc", "mt_doc_tenantplandoc_pkey", "(d.tenant_id = 'acme'::text)")), Table<TenantPlanDoc>(Tenanted))
            .Single().Message.Should().NotContain("about").And.NotContain("at most");
    }

    [Fact]
    public void EstimatesWanted_lists_the_tables_of_unserved_plain_scans_the_facts_do_not_cover()
    {
        MartenPlanTable table = Table<PlanDoc>();
        QueryPlan plain = Plan(Seq("mt_doc_plandoc", ColorFilter, analyzed: false));

        MartenPlanInsights.EstimatesWanted(plain, null, [table]).Should().ContainSingle().Which.Should().BeSameAs(table);
        MartenPlanInsights.EstimatesWanted(Plan(Seq("mt_doc_plandoc", ColorFilter)), null, [table]).Should().BeEmpty("an analyzed plan is judged by what it read");
        MartenPlanInsights.EstimatesWanted(plain, Estimated(1_000_000), [table]).Should().BeEmpty("the facts cover the scan");
        MartenPlanInsights.EstimatesWanted(plain, null, null).Should().BeEmpty("no declarations learned");
        MartenPlanInsights.EstimatesWanted(plain, null, []).Should().BeEmpty("an undeclared table");
        MartenPlanInsights.EstimatesWanted(Plan(Seq("mt_doc_plandoc", "((d.data ->> 'Color'::text) = $1)", analyzed: false)), null, [Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().Index(x => x.Color))])
            .Should().BeEmpty("a served filter");
        MartenPlanInsights.EstimatesWanted(Plan(Seq("mt_doc_plandoc", "((d.data ->> 'Color'::text) = $1)", analyzed: false)), null, [Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().Duplicate(x => x.Color))])
            .Should().ContainSingle("PL-4: a duplicated member read from the JSON is not served by its column");
        MartenPlanInsights.EstimatesWanted(Plan(Seq("mt_doc_plandoc", "(d.id IS NOT NULL)", analyzed: false)), null, [table]).Should().BeEmpty("a filter that reads no JSON");
    }

    /// <summary>The facts the Plan page reads beside a plan: <c>reltuples</c> of <paramref name="table" />, or none when it is <see langword="null" />.</summary>
    private static PlanFacts Estimated(double? reltuples, string table = "mt_doc_plandoc") =>
        new(DateTimeOffset.UnixEpoch, [new PlanRelationFacts(Schema, table, PlanRelationState.Read) { EstimatedRows = reltuples }], [])
        {
            Requested = new Dictionary<PlanRelationRef, int> { [new PlanRelationRef(Schema, table)] = 0 },
        };

    private const string ColorFilter = "((d.data ->> 'Color'::text) = $1)";

    [Fact]
    public void P26_judges_a_sequential_scan_under_ANALYZE_as_P04_does()
    {
        MartenPlanTable table = Table<PlanDoc>();

        // A fifty-document collection read whole: nothing to index for.
        Findings(Plan(Seq("mt_doc_plandoc", ColorFilter, kept: 50, removed: 0)), table).Should().BeEmpty();
        Findings(Plan(Seq("mt_doc_plandoc", ColorFilter, kept: 5, removed: 45)), table).Should().BeEmpty("fifty rows is under P04's large table");

        // 200,000 read, 1% kept.
        Findings(Plan(Seq("mt_doc_plandoc", ColorFilter, kept: 2_000, removed: 198_000)), table).Should().ContainSingle(static x => x.Insight.Code == "P26");

        // P04's boundaries: 100,000 read and a tenth kept is selective, one row more kept or one fewer read is not.
        Findings(Plan(Seq("mt_doc_plandoc", ColorFilter, kept: 10_000, removed: 90_000)), table).Should().ContainSingle();
        Findings(Plan(Seq("mt_doc_plandoc", ColorFilter, kept: 10_001, removed: 89_999)), table).Should().BeEmpty("a tenth is the most it may keep");
        Findings(Plan(Seq("mt_doc_plandoc", ColorFilter, kept: 100, removed: 99_899)), table).Should().BeEmpty("99,999 rows is under the large table");

        // Mostly kept: a filter that discards little is no case for an index.
        Findings(Plan(Seq("mt_doc_plandoc", ColorFilter, kept: 60_000, removed: 40_000)), table).Should().BeEmpty();
    }

    [Fact]
    public void P26_judges_a_sequential_scans_loops_at_the_bounds_their_rounding_allows()
    {
        MartenPlanTable table = Table<PlanDoc>();

        static string Scan(string rows, int loops, int removed) => Analyzed(
            "{\"Node Type\": \"Seq Scan\", \"Schema\": \"" + Schema + "\", \"Relation Name\": \"mt_doc_plandoc\", \"Alias\": \"d\", \"Filter\": \""
            + ColorFilter + "\", \"Actual Rows\": " + rows + ", \"Actual Loops\": " + loops + ", \"Rows Removed by Filter\": " + removed + "}");

        // 3 removed a loop over a million loops, none kept: the truth may be 13% kept, so it is not judged selective.
        Findings(Plan(Scan("0", 1_000_000, 3)), table).Should().BeEmpty();
        Findings(Plan(Scan("0", 1_000, 1_000)), table).Should().ContainSingle(static x => x.Insight.Code == "P26");
    }

    [Fact]
    public void P26_judges_a_sequential_scan_on_a_plain_plan_by_the_planners_estimate_against_the_tables_own()
    {
        MartenPlanTable table = Table<PlanDoc>();

        List<PlanInsightFinding> Judge(double? reltuples, int planRows = 100) =>
            [.. MartenPlanInsights.Evaluate(Plan(Seq("mt_doc_plandoc", ColorFilter, analyzed: false, planRows: planRows)), reltuples is null ? null : Estimated(reltuples), [table]).Findings];

        Judge(50).Should().BeEmpty("a table of fifty rows is read whole by any plan");
        Judge(99_999).Should().BeEmpty("under P04's large table");
        Judge(1_000_000).Should().ContainSingle(static x => x.Insight.Code == "P26");
        Judge(100_000, planRows: 10_000).Should().ContainSingle("a tenth of the table is selective");
        Judge(100_000, planRows: 10_001).Should().BeEmpty("more than a tenth of the table is not");
        Judge(1_000_000, planRows: 900_000).Should().BeEmpty("the scan is expected to keep most of the table");

        // Where the table's estimate is not known, the scan is judged as it was before: reported. A plan with no facts (Query's Mode A,
        // LINQ mode, the console's Explain, a pasted plan), a table never analyzed, and facts that hold another table's only.
        Judge(null).Should().ContainSingle(static x => x.Insight.Code == "P26", "no facts: Query's own plans keep their advice");
        MartenPlanInsights.Evaluate(Plan(Seq("mt_doc_plandoc", ColorFilter, analyzed: false, planRows: 100)), Estimated(null), [table]).Findings
            .Should().ContainSingle(static x => x.Insight.Code == "P26", "never analyzed: no estimate to judge by");
        MartenPlanInsights.Evaluate(Plan(Seq("mt_doc_plandoc", ColorFilter, analyzed: false, planRows: 100)), Estimated(1_000_000, "mt_doc_other"), [table]).Findings
            .Should().ContainSingle(static x => x.Insight.Code == "P26");

        Judge(1_000_000).Single().Message.Should().Contain("PlanDoc documents").And.Contain("Color");
    }

    [Fact]
    public void P26_scales_a_parallel_scans_planned_rows_by_the_processes_that_share_it()
    {
        MartenPlanTable table = Table<PlanDoc>();

        // A parallel-aware scan's rows are per process: 41,667 under a Gather of two workers is 125,000 for the scan - 12.5% of a million.
        static string Parallel(int planRows, int workers) => Plain(
            "{\"Node Type\": \"Gather\", \"Workers Planned\": " + workers + ", \"Plans\": [{\"Node Type\": \"Seq Scan\", \"Parallel Aware\": true, \"Schema\": \"" + Schema
            + "\", \"Relation Name\": \"mt_doc_plandoc\", \"Alias\": \"d\", \"Plan Rows\": " + planRows + ", \"Filter\": \"" + ColorFilter + "\"}]}");

        Findings(Plan(Parallel(41_667, 2)), table).Should().ContainSingle(static x => x.Insight.Code == "P26", "no facts: reported as always");
        MartenPlanInsights.Evaluate(Plan(Parallel(41_667, 2)), Estimated(1_000_000), [table]).Findings.Should().BeEmpty();
        MartenPlanInsights.Evaluate(Plan(Parallel(33_333, 2)), Estimated(1_000_000), [table]).Findings.Should().ContainSingle(static x => x.Insight.Code == "P26");
        MartenPlanInsights.Evaluate(Plan(Parallel(25_001, 3)), Estimated(1_000_000), [table]).Findings.Should().BeEmpty();
    }

    private static string IndexLoops(string filter, string rows, int loops, int removed) => Analyzed(
        "{\"Node Type\": \"Index Scan\", \"Schema\": \"" + Schema + "\", \"Relation Name\": \"mt_doc_plandoc\", \"Index Name\": \"mt_doc_plandoc_pkey\", "
        + "\"Index Cond\": \"(d.id > $1)\", \"Filter\": \"" + filter + "\", \"Actual Rows\": " + rows + ", \"Actual Loops\": " + loops
        + ", \"Rows Removed by Filter\": " + removed + "}");

    [Theory]
    [InlineData("0", 60_000, 1, false)]     // 24,000 kept and 36,000 removed, in truth: the printed 0 and 1 are rounded per loop
    [InlineData("0", 100, 500, true)]
    [InlineData("0.33", 60_000, 1, false)]  // 18's two decimals
    [InlineData("10", 1, 200_000, true)]    // one loop: exact
    [InlineData("0.00", 60_000, 1, true)]   // 18 prints two decimals always: 0.00 is 0.005 at most
    [InlineData("1.00", 50_000, 12, true)]
    public void P26s_index_branch_judges_the_per_loop_counts_as_P10_does(string rows, int loops, int removed, bool fires)
    {
        Findings(Plan(IndexLoops(ColorFilter, rows, loops, removed)), Table<PlanDoc>()).Any(static x => x.Insight.Code == "P26").Should().Be(fires);
    }

    [Theory]
    [InlineData("0", 60_000, 1, false)]
    [InlineData("0", 100, 500, true)]
    [InlineData("0.33", 60_000, 1, false)]
    [InlineData("10", 1, 200_000, true)]
    [InlineData("0.00", 60_000, 1, true)]
    [InlineData("1.00", 50_000, 12, true)]
    public void P28_judges_the_per_loop_counts_as_P10_does(string rows, int loops, int removed, bool fires)
    {
        Findings(Plan(IndexLoops("(d.tenant_id = 'a'::text)", rows, loops, removed).Replace("mt_doc_plandoc", "mt_doc_tenantplandoc", StringComparison.Ordinal)), Table<TenantPlanDoc>(Tenanted))
            .Any(static x => x.Insight.Code == "P28").Should().Be(fires);
    }

    [Fact]
    public void P26_maps_a_nested_path_back_to_its_members()
    {
        QueryPlan plan = Plan(Seq("mt_doc_plandoc", "(((d.data -> 'Address'::text) ->> 'City'::text) = $1)"));

        Findings(plan, Table<PlanDoc>()).Single().Remedy.Should().Contain("Duplicate(x => x.Address.City);");
    }

    [Fact]
    public void P26_reads_the_JSON_name_through_the_serializers_casing()
    {
        QueryPlan plan = Plan(Seq("mt_doc_plandoc", "((d.data ->> 'color'::text) = $1)"));

        Findings(plan, Table<PlanDoc>(naming: JsonNamingPolicy.CamelCase)).Single().Remedy.Should().Contain("Duplicate(x => x.Color);");

        // Under the default casing there is no member written as 'color': the studio does not guess one.
        PlanInsightFinding ambiguous = Findings(plan, Table<PlanDoc>()).Single();
        ambiguous.Remedy.Should().Contain("The JSON path color is not exactly one member of PlanDoc").And.NotContain("x.Color").And.NotContain("Duplicate(x =>");
    }

    [Fact]
    public void P26_names_the_JSON_path_when_two_members_are_written_under_one_key_or_none_is()
    {
        MartenPlanTable table = Table<ClashingDoc>();

        Findings(Plan(Seq("mt_doc_clashingdoc", "((d.data ->> 'Name'::text) = $1)")), table).Single().Remedy
            .Should().Contain("The JSON path Name is not exactly one member of ClashingDoc");

        // [JsonPropertyName] writes Colour as 'shade', and [JsonIgnore] leaves Secret out of the JSON altogether.
        Findings(Plan(Seq("mt_doc_clashingdoc", "((d.data ->> 'shade'::text) = $1)")), table).Single().Remedy
            .Should().Contain("Duplicate(x => x.Colour);");
        Findings(Plan(Seq("mt_doc_clashingdoc", "((d.data ->> 'Secret'::text) = $1)")), table).Single().Remedy
            .Should().Contain("The JSON path Secret is not exactly one member");
    }

    [Fact]
    public void P26_asks_for_a_computed_index_for_a_pattern_and_for_a_gin_index_for_containment()
    {
        // PL-4: a LIKE prefix is served by text_pattern_ops (or the C collation, or a trigram index), so the line carries the mask.
        Findings(Plan(Seq("mt_doc_plandoc", "((d.data ->> 'Color'::text) ~~ 'red%'::text)")), Table<PlanDoc>()).Single().Remedy
            .Should().Contain("Index(x => x.Color, i => i.Mask = \"? text_pattern_ops\");").And.NotContain("Duplicate(x =>");

        Findings(Plan(Seq("mt_doc_plandoc", "(d.data @> '{\"Color\": \"red\"}'::jsonb)")), Table<PlanDoc>()).Single().Remedy
            .Should().Contain("options.Schema.For<PlanDoc>().GinIndexJsonData();");
    }

    // -----------------------------------------------------------------------------------------------
    // PL-4: patterns and duplicated members read from the JSON
    // -----------------------------------------------------------------------------------------------

    private static void PlainColor(StoreOptions o) => o.Schema.For<PlanDoc>().Index(x => x.Color);

    private static void PatternOpsColor(StoreOptions o) => o.Schema.For<PlanDoc>().Index(x => x.Color, i => i.Mask = "? text_pattern_ops");

    [Fact]
    public void P26_says_a_default_btree_serves_a_LIKE_prefix_only_on_a_C_collation_and_offers_text_pattern_ops()
    {
        PlanInsightFinding finding = P26Of("((d.data ->> 'Color'::text) ~~ 'red%'::text)", Table<PlanDoc>(PlainColor)).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();

        finding.Remedy.Should().Contain("A LIKE on Color that starts with fixed text is served by a b-tree only with the text_pattern_ops operator class or the C collation, or by a trigram index.")
            .And.Contain("starts with this expression with the default operator class, which serves a LIKE prefix only when the database's collation is C.")
            .And.Contain("options.Schema.For<PlanDoc>().Index(x => x.Color, i => i.Mask = \"? text_pattern_ops\");");
    }

    [Fact]
    public void P26_is_quiet_for_a_LIKE_prefix_beside_text_pattern_ops()
    {
        P26Of("((d.data ->> 'Color'::text) ~~ 'red%'::text)", Table<PlanDoc>(PatternOpsColor)).Should().BeNull();
        P26Of("((d.data ->> 'Color'::text) ~~ $1)", Table<PlanDoc>(PatternOpsColor)).Should().BeNull("a prefix or not, the operator class serves the one it can");
        P26Of("((d.data ->> 'Color'::text) = $1)", Table<PlanDoc>(PatternOpsColor)).Should().BeNull("text_pattern_ops serves equality too");
    }

    [Fact]
    public void P26_says_only_a_trigram_index_serves_a_pattern_and_offers_no_line()
    {
        PlanInsightFinding finding = P26Of("((d.data ->> 'Color'::text) ~~* '%red%'::text)", Table<PlanDoc>(PlainColor)).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();

        finding.Remedy.Should().Contain("is served only by a trigram index")
            .And.NotContain("options.Schema.For<PlanDoc>().Index(")
            .And.NotContain("Duplicate(");

        P26Of("((d.data ->> 'Color'::text) ~~ '%red'::text)", Table<PlanDoc>(PatternOpsColor)).Should().NotBeNull("a leading wildcard is no prefix");
    }

    [Fact]
    public void P26_says_it_cannot_tell_whether_a_parameter_pattern_starts_with_fixed_text()
    {
        PlanInsightFinding finding = P26Of("((d.data ->> 'Color'::text) ~~ $1)", Table<PlanDoc>(PlainColor)).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();

        finding.Remedy.Should().Contain("The pattern on Color is a parameter, so the studio cannot tell whether it starts with fixed text");
    }

    [Theory]
    [InlineData("((d.data ->> 'Color'::text) !~~ 'x%'::text)")]
    [InlineData("((d.data ->> 'Color'::text) <> $1)")]
    [InlineData("((d.data ->> 'Color'::text) !~~* $1)")]
    public void P26_does_not_report_a_not_equal_or_a_NOT_LIKE_test(string filter)
    {
        P26Of(filter, Table<PlanDoc>()).Should().BeNull("no index serves it, and no line helps");
    }

    [Fact]
    public void P26_says_a_duplicated_member_read_from_the_JSON_is_not_served_by_its_column()
    {
        MartenPlanTable table = Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().Duplicate(x => x.Color));

        PlanInsightFinding finding = P26Of(ColorFilter, table).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();

        finding.Remedy.Should().Contain("Color is duplicated into the column")
            .And.Contain("but this statement reads it from the JSON, which no index on the column serves: compare ")
            .And.NotContain("Duplicate(x =>")
            .And.NotContain("options.Schema.For<PlanDoc>().Index(");
    }

    [Fact]
    public void P26_judges_a_filter_longer_than_the_bound_by_each_members_own_operand()
    {
        string list = string.Join(",", Enumerable.Repeat("opened", 1500));
        string filter = "((d.data ->> 'Color'::text) = ANY ('{" + list + "}'::text[]))";
        filter.Length.Should().BeGreaterThan(PlanConditionText.MaxCharacters);

        P26Of(filter, Table<PlanDoc>(PlainColor)).Should().BeNull("the declared index serves it");

        PlanInsightFinding finding = P26Of(filter, Table<PlanDoc>()).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();
        finding.Message.Should().Contain("on Color in the JSON");
    }

    [Fact]
    public void P27_is_quiet_for_a_partial_GIN_index_whose_predicate_the_scan_does_not_test()
    {
        MartenPlanTable table = Table<GinDoc>(static o => o.Schema.For<GinDoc>().GinIndexJsonData(i => i.Predicate = "mt_deleted = false"));
        string Scan(string filter) => Plain("{\"Node Type\": \"Seq Scan\", \"Schema\": \"" + Schema + "\", \"Relation Name\": \"mt_doc_gindoc\", \"Alias\": \"d\", \"Plan Rows\": 500, \"Filter\": \"" + filter + "\"}");

        Findings(Plan(Scan("(d.data @> $1)")), table).Should().NotContain(static x => x.Insight.Code == "P27");
        Findings(Plan(Scan("((NOT d.mt_deleted) AND (d.data @> $1))")), table).Should().Contain(static x => x.Insight.Code == "P27");
    }

    [Fact]
    public void P26_does_not_offer_the_jsonb_path_ops_index_for_a_key_existence_test()
    {
        PlanInsightFinding finding = Findings(Plan(Seq("mt_doc_plandoc", "(d.data ? 'Color'::text)")), Table<PlanDoc>()).Single();

        finding.Message.Should().Contain("key-existence");
        finding.Remedy.Should().Contain("jsonb_path_ops").And.NotContain("options.Schema.For<PlanDoc>().GinIndexJsonData();");
    }

    [Fact]
    public void P26_is_quiet_when_the_store_declares_an_index_that_serves_the_filter()
    {
        QueryPlan plan = Plan(Seq("mt_doc_plandoc", "((d.data ->> 'Color'::text) = $1)"));

        // PL-4: a duplicated member read from the JSON is not served by the column (it moved to P26_says_a_duplicated_member_read_from_the_JSON_is_not_served_by_its_column).
        Findings(plan, Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().Index(x => x.Color))).Should().NotContain(static x => x.Insight.Code == "P26");
        Findings(Plan(Seq("mt_doc_gindoc", "(d.data @> $1)")), Table<GinDoc>(static o => o.Schema.For<GinDoc>().GinIndexJsonData()))
            .Should().NotContain(static x => x.Insight.Code == "P26");
    }

    [Fact]
    public void P26_is_quiet_for_a_filter_that_reads_no_json()
    {
        Findings(Plan(Seq("mt_doc_plandoc", "(d.id = $1)")), Table<PlanDoc>()).Should().BeEmpty();
        Findings(Plan(Seq("mt_doc_plandoc", "((d.data ->> $2) = $1)")), Table<PlanDoc>()).Should().BeEmpty("a key that is a placeholder names nothing");
    }

    [Fact]
    public void P26_on_an_indexed_scan_needs_the_filter_to_discard_most_rows_at_P10s_threshold()
    {
        static string Index(int kept, int removed) => Analyzed(
            "{\"Node Type\": \"Index Scan\", \"Schema\": \"" + Schema + "\", \"Relation Name\": \"mt_doc_plandoc\", \"Index Name\": \"mt_doc_plandoc_pkey\", "
            + "\"Index Cond\": \"(d.id > $1)\", \"Filter\": \"((d.data ->> 'Color'::text) = $2)\", \"Actual Rows\": " + kept + ", \"Actual Loops\": 1, \"Rows Removed by Filter\": " + removed + "}");

        MartenPlanTable table = Table<PlanDoc>();

        Findings(Plan(Index(1_000, 10_000)), table).Should().ContainSingle(static x => x.Insight.Code == "P26");
        Findings(Plan(Index(1_000, 9_999)), table).Should().BeEmpty("below P10's ten thousand rows");
        Findings(Plan(Index(1_001, 10_000)), table).Should().BeEmpty("fewer than ten discarded for each one kept");

        // A plain plan prints no counts, so an indexed scan cannot be judged by what it threw away.
        MartenPlanInsights.Evaluate(
            Plan(Plain("{\"Node Type\": \"Index Scan\", \"Schema\": \"" + Schema + "\", \"Relation Name\": \"mt_doc_plandoc\", \"Filter\": \"((d.data ->> 'Color'::text) = $2)\"}")),
            null,
            [table]).Findings.Should().BeEmpty();
    }

    [Fact]
    public void P26_to_P28_never_fire_for_a_table_the_store_does_not_declare_or_a_hidden_type()
    {
        QueryPlan plan = Plan(Seq("mt_doc_plandoc", "((d.data ->> 'Color'::text) = $1)"));

        // A hidden type has no MartenPlanTable at all (MartenPlanTables.Read leaves it out), so its table is any table.
        PlanContribution contribution = MartenPlanInsights.Evaluate(plan, null, [Table<GinDoc>()]);

        contribution.Findings.Should().BeEmpty();
        contribution.NotJudged.Select(static x => x.Code).Should().Equal("P26", "P27", "P28");
    }

    [Fact]
    public void A_relation_the_facts_withhold_is_never_judged_or_named()
    {
        QueryPlan plan = Fixture("p26-fires");
        PlanFacts facts = new(DateTimeOffset.UnixEpoch, [new PlanRelationFacts(string.Empty, string.Empty, PlanRelationState.Withheld)], [])
        {
            Requested = new Dictionary<PlanRelationRef, int> { [new PlanRelationRef(Schema, "mt_doc_plandoc")] = 0 },
        };

        PlanContribution contribution = MartenPlanInsights.Evaluate(plan, facts, [Table<PlanDoc>()]);

        contribution.Findings.Should().BeEmpty();
        contribution.NotJudged.Should().NotBeEmpty();
    }

    [Fact]
    public void A_pasted_plan_without_a_schema_is_not_judged_and_says_nothing_of_the_store()
    {
        // No VERBOSE: the scan names no schema, and an unqualified name would resolve through somebody's search_path.
        QueryPlan plan = Plan(Analyzed("{\"Node Type\": \"Seq Scan\", \"Relation Name\": \"mt_doc_plandoc\", \"Filter\": \"((data ->> 'Color'::text) = $1)\", \"Actual Rows\": 1, \"Actual Loops\": 1, \"Rows Removed by Filter\": 100000}"));

        PlanContribution contribution = MartenPlanInsights.Evaluate(plan, null, [Table<PlanDoc>()]);

        contribution.Findings.Should().BeEmpty();
        contribution.NotJudged.Select(static x => x.Code).Should().Equal("P26", "P27", "P28");
        contribution.NotJudged.Should().OnlyContain(static x => !x.Title.Contains("store", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_plan_that_reads_no_document_table_is_neither_judged_nor_listed()
    {
        QueryPlan plan = Plan(Analyzed("{\"Node Type\": \"Seq Scan\", \"Schema\": \"public\", \"Relation Name\": \"orders\", \"Filter\": \"(data ->> 'Color') = 'x'\", \"Actual Rows\": 1, \"Actual Loops\": 1, \"Rows Removed by Filter\": 100000}"));

        MartenPlanInsights.Evaluate(plan, null, [Table<PlanDoc>()]).Should().BeSameAs(PlanContribution.None);
        MartenPlanInsights.Evaluate(plan, null, null).Should().BeSameAs(PlanContribution.None);
    }

    [Fact]
    public void A_scope_whose_store_could_not_be_learned_is_not_judged()
    {
        PlanContribution contribution = MartenPlanInsights.Evaluate(Fixture("p26-fires"), null, null);

        contribution.Findings.Should().BeEmpty();
        contribution.NotJudged.Select(static x => x.Code).Should().Equal("P26", "P27", "P28");
    }

    [Fact]
    public void A_plain_plan_leaves_P28_to_the_list_of_insights_that_need_ANALYZE()
    {
        PlanContribution contribution = MartenPlanInsights.Evaluate(Plan(Seq("mt_doc_plandoc", "(d.id = $1)", analyzed: false)), null, null);

        contribution.NotJudged.Select(static x => x.Code).Should().Equal("P26", "P27");
        MartenPlanInsights.FilteredAfterIndex.NeedsAnalyze.Should().BeTrue();
    }

    // -----------------------------------------------------------------------------------------------
    // P27
    // -----------------------------------------------------------------------------------------------

    [Fact]
    public void P27_fires_on_a_sequential_scan_testing_containment_when_the_type_declares_a_GIN_index()
    {
        MartenPlanTable table = Table<GinDoc>(static o => o.Schema.For<GinDoc>().GinIndexJsonData());

        PlanInsightFinding finding = Findings(Fixture("p27-fires"), table).Should().ContainSingle().Subject;

        finding.Insight.Code.Should().Be("P27");
        finding.Message.Should().Contain("GIN index on data").And.Contain("gindoc_idx_data").And.Contain("40,000");
        finding.Remedy.Should().Contain("jsonb_path_ops").And.Contain("stale").And.Contain("small");
        finding.Remedy.Should().NotContain("CREATE INDEX");
    }

    [Fact]
    public void P27_is_quiet_without_a_declared_GIN_index_and_P26_is_quiet_for_a_scan_that_kept_most_of_what_it_read()
    {
        List<PlanInsightFinding> findings = Findings(Fixture("p27-fires"), Table<GinDoc>());

        // The fixture's scan read 50,000 rows and kept 39,000 of them: P26 judges a sequential scan as P04 does, and says nothing of it.
        findings.Should().BeEmpty();
    }

    [Fact]
    public void P27_counts_a_GIN_index_the_facts_list()
    {
        PlanFacts facts = new(
            DateTimeOffset.UnixEpoch,
            [
                new PlanRelationFacts(Schema, "mt_doc_gindoc", PlanRelationState.Read)
                {
                    Indexes = [new PlanIndexFact("by_data", ["data"], false, false, true, false, false, "gin", null, null, null)],
                },
            ],
            [])
        {
            Requested = new Dictionary<PlanRelationRef, int> { [new PlanRelationRef(Schema, "mt_doc_gindoc")] = 0 },
        };

        MartenPlanInsights.Evaluate(Fixture("p27-fires"), facts, [Table<GinDoc>()]).Findings.Select(static x => x.Insight.Code)
            .Should().Equal("P27");  // the database has the index, which the store does not declare; P26 says nothing, since the scan kept most of what it read
    }

    [Fact]
    public void P27_is_quiet_for_an_indexed_scan_and_for_a_filter_without_containment()
    {
        MartenPlanTable table = Table<GinDoc>(static o => o.Schema.For<GinDoc>().GinIndexJsonData());

        Findings(Plan(Seq("mt_doc_gindoc", "((d.data ->> 'Color'::text) = $1)")), table).Select(static x => x.Insight.Code).Should().Equal("P26");
        Findings(Plan(Analyzed("{\"Node Type\": \"Bitmap Heap Scan\", \"Schema\": \"" + Schema + "\", \"Relation Name\": \"mt_doc_gindoc\", \"Recheck Cond\": \"(d.data @> $1)\", \"Actual Rows\": 5, \"Actual Loops\": 1}")), table)
            .Should().BeEmpty();
    }

    // -----------------------------------------------------------------------------------------------
    // #186: an index counts only when it starts with exactly the expression the filter tests
    // -----------------------------------------------------------------------------------------------

    private static void LowerColor(StoreOptions o) => o.Schema.For<PlanDoc>().Index(x => x.Color, i => i.Casing = ComputedIndex.Casings.Lower);

    private static PlanInsightFinding? P26Of(string filter, MartenPlanTable table, string relation = "mt_doc_plandoc") =>
        Findings(Plan(Seq(relation, filter)), table).SingleOrDefault(static x => x.Insight.Code == "P26");

    [Fact]
    public void P26_fires_for_a_plain_comparison_beside_a_lower_index_and_says_why()
    {
        PlanInsightFinding finding = P26Of(ColorFilter, Table<PlanDoc>(LowerColor)).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();

        finding.Remedy.Should().Contain("Duplicate(x => x.Color)");
        finding.Remedy.Should().Contain("The store declares mt_doc_plandoc_idx_color (")
            .And.Contain("which does not serve this filter: an index serves a filter on exactly the expression it starts with.");
    }

    [Fact]
    public void P26_is_quiet_for_the_lower_comparison_beside_that_index_and_offers_the_casing_line_beside_none()
    {
        const string lower = "(lower((d.data ->> 'Color'::text)) = $1)";

        P26Of(lower, Table<PlanDoc>(LowerColor)).Should().BeNull();

        PlanInsightFinding finding = P26Of(lower, Table<PlanDoc>()).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();
        finding.Message.Should().Contain("Color");
        finding.Remedy.Should().Contain("A computed index on lower(Color) serves this comparison:")
            .And.Contain("Index(x => x.Color, i => i.Casing = ComputedIndex.Casings.Lower);");
    }

    [Fact]
    public void P26_offers_the_upper_casing_and_not_for_a_pattern()
    {
        P26Of("(upper((d.data ->> 'Color'::text)) = $1)", Table<PlanDoc>())!.Remedy.Should().Contain("ComputedIndex.Casings.Upper);");

        // PL-4: a pattern on lower(...) is served by text_pattern_ops on that expression, so its line carries the casing and the mask.
        P26Of("(lower((d.data ->> 'Color'::text)) ~~ $1)", Table<PlanDoc>())!.Remedy.Should().Contain(
            "Index(x => x.Color, i => { i.Casing = ComputedIndex.Casings.Lower; i.Mask = \"? text_pattern_ops\"; });");
    }

    [Fact]
    public void P26_does_not_count_a_composite_index_that_leads_with_another_member()
    {
        MartenPlanTable table = Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().Index([x => x.Number, x => x.Color]));

        PlanInsightFinding finding = P26Of(ColorFilter, table).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();
        finding.Remedy.Should().Contain("The store declares mt_doc_plandoc_idx_numbercolor (").And.Contain("Duplicate(x => x.Color)");

        P26Of("(((d.data ->> 'Number'::text))::integer = $1)", table).Should().BeNull("the composite index starts with Number, cast as Marten declares it");
    }

    private static void SoftPartial(StoreOptions o) =>
        o.Schema.For<SoftPlanDoc>().SoftDeleted().Index(x => x.Color, i => i.Predicate = "mt_deleted = false");

    [Fact]
    public void P26_counts_a_partial_index_only_when_the_scans_conditions_include_its_predicate()
    {
        MartenPlanTable table = Table<SoftPlanDoc>(SoftPartial);

        P26Of("((NOT d.mt_deleted) AND ((d.data ->> 'Color'::text) = $1))", table, "mt_doc_softplandoc").Should().BeNull();

        PlanInsightFinding finding = P26Of(ColorFilter, table, "mt_doc_softplandoc").Should().NotBeNull().And.Subject.As<PlanInsightFinding>();
        finding.Remedy.Should().Contain("The store declares mt_doc_softplandoc_idx_color on this expression, partial (WHERE mt_deleted = false), "
            + "and this scan's conditions do not include that predicate, so it cannot be used here.");
    }

    [Fact]
    public void P26_looks_past_the_leading_tenant_id_of_a_conjoined_types_index()
    {
        MartenPlanTable table = Table<TenantPlanDoc>(static o => o.Schema.For<TenantPlanDoc>().MultiTenanted().Index(x => x.Color).StartIndexesByTenantId());

        P26Of("(((d.tenant_id)::text = $1) AND ((d.data ->> 'Color'::text) = $2))", table, "mt_doc_tenantplandoc").Should().BeNull();
        P26Of("((d.data ->> 'Color'::text) = $1)", Table<TenantPlanDoc>(static o => o.Schema.For<TenantPlanDoc>().MultiTenanted()), "mt_doc_tenantplandoc").Should().NotBeNull();
    }

    /// <summary>REVIEW-PL-4 F1: a scan that leaves <c>tenant_id</c> out cannot use the tenant-led index, so it is not served.</summary>
    [Fact]
    public void P26_does_not_look_past_a_leading_tenant_id_the_scan_does_not_test()
    {
        MartenPlanTable table = Table<TenantPlanDoc>(static o => o.Schema.For<TenantPlanDoc>().MultiTenanted().Index(x => x.Color).StartIndexesByTenantId());

        P26Of("((d.data ->> 'Color'::text) = $1)", table, "mt_doc_tenantplandoc").Should().NotBeNull();
        P26Of("(((d.tenant_id)::text = $1) AND ((d.data ->> 'Color'::text) = $2))", table, "mt_doc_tenantplandoc").Should().BeNull();
        P26Of("((d.data ->> 'Color'::text) = 'tenant_id')", table, "mt_doc_tenantplandoc").Should().NotBeNull("a literal that reads tenant_id is not a test of the column");
    }

    private const string ChildrenFilter = "((d.data -> 'Children'::text) @> $1)";

    [Fact]
    public void P26_reads_containment_on_a_member_and_asks_for_a_member_GIN_index()
    {
        PlanInsightFinding finding = P26Of(ChildrenFilter, Table<PlanDoc>()).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();

        finding.Message.Should().Contain("a containment test (@>) on Children");
        finding.Remedy.Should().Contain("For the containment test on Children, a GIN index on that member serves @>: "
            + "options.Schema.For<PlanDoc>().GinIndexJsonDataMember(x => x.Children);");

        P26Of(ChildrenFilter, Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().GinIndexJsonDataMember(x => x.Children))).Should().BeNull();

        PlanInsightFinding whole = P26Of(ChildrenFilter, Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().GinIndexJsonData())).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();
        whole.Remedy.Should().Contain("GinIndexJsonDataMember(x => x.Children);");
    }

    [Fact]
    public void A_members_GIN_index_does_not_serve_containment_on_the_whole_document()
    {
        MartenPlanTable table = Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().GinIndexJsonDataMember(x => x.Children));
        QueryPlan plan = Plan(Seq("mt_doc_plandoc", "(d.data @> $1)"));

        Findings(plan, table).Select(static x => x.Insight.Code).Should().Equal("P26");
        Findings(plan, table).Single().Remedy.Should().Contain("options.Schema.For<PlanDoc>().GinIndexJsonData();");
        table.GinOnData.Should().BeNull();
    }

    [Fact]
    public void P26_says_why_no_line_serves_a_key_existence_test_on_a_member()
    {
        const string isOneOf = "(((d.data ->> 'Tags'::text))::jsonb ?| $1)";

        PlanInsightFinding finding = P26Of(isOneOf, Table<PlanDoc>()).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();

        finding.Message.Should().Contain("a key-existence test (?) on Tags");
        finding.Remedy.Should().Contain("A key-existence test (?, ?|, ?&) on Tags is served only by a GIN index with the default jsonb_ops operator class "
            + "on exactly the expression the filter tests, and GinIndexJsonDataMember() declares a jsonb_path_ops index, which serves @> only: the studio has no line to offer.");
        finding.Remedy.Should().NotContain("Index(x => x.Tags)").And.NotContain("GinIndexJsonDataMember(x => x.Tags)");

        P26Of(isOneOf, Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().GinIndexJsonDataMember(x => x.Tags))).Should().NotBeNull();
    }

    [Fact]
    public void P26_names_the_json_path_when_a_containment_member_is_not_one_member()
    {
        PlanInsightFinding finding = P26Of("((d.data -> 'Nope'::text) @> $1)", Table<PlanDoc>()).Should().NotBeNull().And.Subject.As<PlanInsightFinding>();

        finding.Remedy.Should().Contain("The containment test is on the JSON path Nope, which is not exactly one member of PlanDoc");
    }

    [Fact]
    public void P27_reports_a_members_GIN_index_that_a_containment_test_on_that_member_did_not_use()
    {
        MartenPlanTable table = Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().GinIndexJsonDataMember(x => x.Children));

        PlanInsightFinding finding = Findings(Plan(Seq("mt_doc_plandoc", ChildrenFilter, kept: 480, removed: 99_520)), table).Single(static x => x.Insight.Code == "P27");

        finding.Message.Should().Contain("tests containment (@>) on Children in the PlanDoc documents' JSON, and the type declares a GIN index on it (mt_doc_plandoc_idx_children_gin), "
            + "yet Postgres read the whole table");
        finding.Remedy.Should().Contain("GinIndexJsonDataMember()");

        Findings(Plan(Seq("mt_doc_plandoc", "(d.data @> $1)")), table).Select(static x => x.Insight.Code).Should().NotContain("P27");
    }

    [Fact]
    public void The_scan_of_JSON_reads_the_operand_a_filter_tests_and_the_one_function_around_it()
    {
        static (string Operand, string? Wrapper) Of(string condition) => JsonUses.Read(condition).Select(static x => (x.Operand, x.Wrapper)).First();

        Of("(lower((d.data ->> 'Email'::text)) = $1)").Should().Be(("lowerdata->>'Email'", "lower"));
        Of("(((d.data ->> 'Number'::text))::integer = 5)").Should().Be(("data->>'Number'::integer", null));
        Of("(coalesce((d.data ->> 'A'::text), 'x'::text) = $1)").Should().Be(("data->>'A'", null));
        Of("((d.data ->> 'Color'::text) = $1)").Should().Be(("data->>'Color'", null));
        Of("(((d.data -> 'Address'::text) ->> 'City'::text) = $1)").Should().Be(("data->'Address'->>'City'", null));
        Of("(public.lower((d.data ->> 'E'::text)) = $1)").Should().Be(("lowerdata->>'E'", "lower"));
        Of("((d.data #>> '{A,B}'::text[]) = $1)").Should().Be(("data#>>'{A,B}'", null));
        Of("(d.data @> $1)").Should().Be(("data", null));

        JsonUses.Read("((d.data -> 'Children'::text) @> $1)").Should().ContainSingle()
            .Which.Should().Match<JsonUse>(static x => x.Kind == JsonUseKind.Containment && x.Path.Count == 1 && x.Path[0] == "Children" && x.Operand == "data->'Children'");
        JsonUses.Read("(((d.data ->> 'Tags'::text))::jsonb ?| $1)").Should().ContainSingle()
            .Which.Should().Match<JsonUse>(static x => x.Kind == JsonUseKind.KeyExists && x.Path[0] == "Tags" && x.Operand == "data->>'Tags'::jsonb");
    }

    // -----------------------------------------------------------------------------------------------
    // P28
    // -----------------------------------------------------------------------------------------------

    private static void Tenanted(StoreOptions o) => o.Schema.For<TenantPlanDoc>().MultiTenanted().Index(x => x.Color);

    private static void Soft(StoreOptions o) => o.Schema.For<SoftPlanDoc>().SoftDeleted().Index(x => x.Color);

    [Fact]
    public void P28_fires_when_the_tenant_predicate_is_filtered_after_the_index_and_names_the_Marten_line()
    {
        PlanInsightFinding finding = Findings(Fixture("p28-fires"), Table<TenantPlanDoc>(Tenanted)).Should().ContainSingle().Subject;

        finding.Insight.Code.Should().Be("P28");
        finding.Message.Should().Contain("tenant_id").And.Contain("49,900").And.Contain("100 rows");
        finding.Remedy.Should().Contain("options.Schema.For<TenantPlanDoc>().StartIndexesByTenantId();");
        finding.Remedy.Should().Contain("drops an index its configuration does not declare").And.NotContain("CREATE INDEX");
    }

    [Fact]
    public void P28_offers_a_tenant_index_when_the_index_used_is_not_a_computed_one()
    {
        QueryPlan plan = Plan(P28("mt_doc_tenantplandoc", "mt_doc_tenantplandoc_pkey", "(d.tenant_id = 'acme'::text)"));

        Findings(plan, Table<TenantPlanDoc>(Tenanted)).Single().Remedy.Should().Contain("options.Schema.For<TenantPlanDoc>().IndexTenantId();");
    }

    [Fact]
    public void P28_fires_for_the_soft_delete_predicate_and_writes_a_partial_index_line_for_the_member_the_index_is_on()
    {
        QueryPlan plan = Plan(P28("mt_doc_softplandoc", "mt_doc_softplandoc_idx_color", "(NOT d.mt_deleted)"));

        PlanInsightFinding finding = Findings(plan, Table<SoftPlanDoc>(Soft)).Should().ContainSingle().Subject;

        finding.Message.Should().Contain("mt_deleted");
        finding.Remedy.Should().Contain("options.Schema.For<SoftPlanDoc>().Index(x => x.Color, i => i.Predicate = \"mt_deleted = false\");");
    }

    [Fact]
    public void P28_names_no_member_when_it_cannot_tell_which_the_index_is_on()
    {
        QueryPlan plan = Plan(P28("mt_doc_softplandoc", "mt_doc_softplandoc_pkey", "(NOT d.mt_deleted)"));

        Findings(plan, Table<SoftPlanDoc>(Soft)).Single().Remedy.Should().Contain("Index(x => x.<the member it is on>");
    }

    [Fact]
    public void P28_has_P10s_boundary_and_needs_ANALYZE()
    {
        MartenPlanTable table = Table<TenantPlanDoc>(Tenanted);

        Findings(Plan(P28("mt_doc_tenantplandoc", "i", "(d.tenant_id = 'a'::text)", kept: 1_000, removed: 10_000)), table).Should().ContainSingle();
        Findings(Plan(P28("mt_doc_tenantplandoc", "i", "(d.tenant_id = 'a'::text)", kept: 1_000, removed: 9_999)), table).Should().BeEmpty();
        Findings(Plan(P28("mt_doc_tenantplandoc", "i", "(d.tenant_id = 'a'::text)", kept: 1_001, removed: 10_000)), table).Should().BeEmpty();
        MartenPlanInsights.FilteredAfterIndexes(Plan(Plain("{\"Node Type\": \"Index Scan\", \"Schema\": \"" + Schema + "\", \"Relation Name\": \"mt_doc_tenantplandoc\", \"Filter\": \"(d.tenant_id = 'a'::text)\"}")), null, [table])
            .Should().BeEmpty();
    }

    [Fact]
    public void P28_is_quiet_when_the_predicate_is_in_the_index_condition_or_the_type_has_no_such_column()
    {
        // tenant_id in Index Cond, and a Filter that tests something else.
        QueryPlan served = Plan(Analyzed(
            "{\"Node Type\": \"Index Scan\", \"Schema\": \"" + Schema + "\", \"Relation Name\": \"mt_doc_tenantplandoc\", \"Index Name\": \"i\", "
            + "\"Index Cond\": \"(d.tenant_id = 'a'::text)\", \"Filter\": \"((d.data ->> 'Number'::text) = '1'::text)\", \"Actual Rows\": 1, \"Actual Loops\": 1, \"Rows Removed by Filter\": 50000}"));

        MartenPlanInsights.FilteredAfterIndexes(served, null, [Table<TenantPlanDoc>(Tenanted)]).Should().BeEmpty();

        // The type is not conjoined, so a tenant_id in the text is a literal or somebody else's column.
        MartenPlanInsights.FilteredAfterIndexes(Plan(P28("mt_doc_softplandoc", "i", "(d.tenant_id = 'a'::text)")), null, [Table<SoftPlanDoc>(Soft)]).Should().BeEmpty();

        // A quoted 'tenant_id' is text, not the column.
        MartenPlanInsights.FilteredAfterIndexes(Plan(P28("mt_doc_tenantplandoc", "i", "((d.data ->> 'x'::text) = 'tenant_id'::text)")), null, [Table<TenantPlanDoc>(Tenanted)])
            .Should().BeEmpty();
    }

    private static string P28(string table, string index, string filter, int kept = 100, int removed = 49_900) => Analyzed(
        "{\"Node Type\": \"Index Scan\", \"Schema\": \"" + Schema + "\", \"Relation Name\": \"" + table + "\", \"Index Name\": \"" + index + "\", "
        + "\"Index Cond\": \"((d.data ->> 'Color'::text) = 'red'::text)\", \"Filter\": \"" + filter.Replace("\"", "\\\"", StringComparison.Ordinal)
        + "\", \"Actual Rows\": " + kept + ", \"Actual Loops\": 1, \"Rows Removed by Filter\": " + removed + "}");

    // -----------------------------------------------------------------------------------------------
    // The pieces
    // -----------------------------------------------------------------------------------------------

    [Fact]
    public void The_insights_are_P26_to_P28_with_headings_the_docs_carry()
    {
        MartenPlanInsights.All.Select(static x => x.Code).Should().Equal("P26", "P27", "P28");
        MartenPlanInsights.All.Select(static x => x.DocsHeading).Should().Equal(
            "## P26 JSON filter on a document table with no usable index",
            "## P27 GIN index on data not used for a containment filter",
            "## P28 Tenant or soft-delete predicate filtered after the index");

        string docs = File.ReadAllText(RepositoryRoot.Combine("docs", "health", PlanInsights.DocsFileName));

        foreach (PlanInsightInfo insight in MartenPlanInsights.All)
        {
            docs.Split('\n').Select(static x => x.TrimEnd()).Should().Contain(insight.DocsHeading);
        }

        PlanInsights.All.Select(static x => x.Code).Should().NotIntersectWith(MartenPlanInsights.All.Select(static x => x.Code), "a code is never shared");
    }

    [Fact]
    public void The_scan_of_JSON_reads_members_containment_and_key_existence_and_what_they_are_compared_with()
    {
        JsonUses.Read("((d.data ->> 'Color'::text) = $1)").Should().ContainSingle()
            .Which.Should().Match<JsonUse>(static x => x.Kind == JsonUseKind.Member && x.Path.Count == 1 && x.Path[0] == "Color" && x.Operator == JsonOperator.Comparison);
        JsonUses.Read("(((d.data -> 'A'::text) ->> 'B'::text) ~~ 'x%'::text)").Should().ContainSingle()
            .Which.Should().Match<JsonUse>(static x => string.Join('.', x.Path) == "A.B" && x.Operator == JsonOperator.Pattern);
        JsonUses.Read("((d.data #>> '{A,B}'::text[]) = $1)").Should().ContainSingle().Which.Path.Should().Equal("A", "B");
        JsonUses.Read("(d.data @> $1)").Single().Kind.Should().Be(JsonUseKind.Containment);
        JsonUses.Read("(d.data ? $1)").Single().Kind.Should().Be(JsonUseKind.KeyExists);
        JsonUses.Read("(d.id = $1)").Should().BeEmpty();
        JsonUses.Read("((d.data ->> 'it''s'::text) = $1)").Single().Path.Should().Equal("it's");
    }

    [Fact]
    public void A_condition_of_adversarial_length_is_read_within_bounds()
    {
        string hostile = string.Concat(Enumerable.Repeat("d.data ->> 'a' ", 20_000));

        JsonUses.Read(hostile).Count.Should().BeLessThanOrEqualTo(32);
        JsonUses.Read(new string('(', 100_000)).Should().BeEmpty();
    }

    private static string Chains(string unit, int characters) => string.Concat(Enumerable.Repeat(unit, characters / unit.Length + 1))[..characters];

    [Fact]
    public void A_pasted_filter_of_four_megabytes_is_not_judged_and_costs_next_to_nothing()
    {
        // The largest plan the studio reads is 4 MiB of JSON, and a node's filter is not bounded inside it: this is the filter a visitor can paste.
        string filter = Chains("d.data ->> 'a' = 'x' and ", 4_000_000);
        QueryPlan plan = Plan(Seq("mt_doc_plandoc", filter, analyzed: false));
        plan.Nodes.Single().Filter!.Length.Should().Be(filter.Length);

        Stopwatch clock = Stopwatch.StartNew();
        int read = JsonUses.Read(filter).Count;
        List<PlanInsightFinding> findings = Findings(plan, Table<PlanDoc>());
        clock.Stop();

        read.Should().BeLessThanOrEqualTo(32);
        findings.Should().BeEmpty("a condition past the bound is not judged; the plan still draws");
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
    }

    [Theory]
    [InlineData("d.data ->> 'a' = 'x' and ")]
    [InlineData("d.data ->> 'a' [ ")]
    [InlineData("d.data ->> 'a' ::numeric( ")]
    [InlineData("d.data ->> $1 = 'x' and ")]
    [InlineData("d.data #>> '{a,b}' ~~ 'x%' and ")]
    [InlineData("d.data @> '{}' and ")]
    [InlineData("d.data ? 'a' and ")]
    public void A_filter_just_under_the_bound_is_read_in_linear_time_whatever_follows_each_use(string unit)
    {
        string filter = Chains(unit, JsonUses.MaxConditionCharacters);

        Stopwatch clock = Stopwatch.StartNew();
        int read = JsonUses.Read(filter).Count;
        clock.Stop();

        read.Should().BeLessThanOrEqualTo(32);

        // About a second at most when alone, and the whole suite runs beside it; what the copy per use cost was half a minute and more.
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(6));
    }

    [Fact]
    public void The_first_uses_of_all_kinds_in_order_of_appearance_are_the_ones_kept()
    {
        string members = string.Concat(Enumerable.Range(0, 40).Select(static i => $"d.data ->> 'm{i}' = 'x' and "));
        string containments = string.Concat(Enumerable.Repeat("d.data @> '{}' and ", 40));

        IReadOnlyList<JsonUse> membersFirst = JsonUses.Read(members + containments);
        membersFirst.Should().HaveCount(32).And.OnlyContain(static x => x.Kind == JsonUseKind.Member);
        membersFirst.Select(static x => x.Path.Single()).Should().Equal(Enumerable.Range(0, 32).Select(static i => "m" + i));

        IReadOnlyList<JsonUse> containmentsFirst = JsonUses.Read(containments + members);
        containmentsFirst.Should().HaveCount(32).And.OnlyContain(static x => x.Kind == JsonUseKind.Containment);

        // Placeholders name nothing and are not counted: the thirty-two uses are the ones after them.
        string placeholders = string.Concat(Enumerable.Repeat("d.data ->> $1 = 'x' and ", 100));
        JsonUses.Read(placeholders + members).Select(static x => x.Path.Single()).Should().Equal(Enumerable.Range(0, 32).Select(static i => "m" + i));
    }

    [Fact]
    public void The_operator_after_a_member_is_read_through_a_window_and_means_what_it_meant()
    {
        JsonUses.Read("((d.data ->> 'Color'::text) = $1)").Single().IndexUse.Should().Be(JsonIndexUse.Equality);
        JsonUses.Read("((d.data ->> 'Color'::text) ~~ 'ab%'::text)").Single().IndexUse.Should().Be(JsonIndexUse.Prefix);
        JsonUses.Read("((d.data ->> 'Color'::text) ~~ '%ab'::text)").Single().IndexUse.Should().Be(JsonIndexUse.Pattern);
        JsonUses.Read("((d.data ->> 'Color'::text) <> 'x'::text)").Single().IndexUse.Should().Be(JsonIndexUse.NotEqual);
        JsonUses.Read("(d.data ->> 'Color'::text)").Single().IndexUse.Should().Be(JsonIndexUse.Other);

        // The member is the last thing in the text, and the window has nothing after it.
        JsonUses.Read("d.data ->> 'Color'").Single().Operator.Should().Be(JsonOperator.Other);
    }

    [Fact]
    public void The_tables_come_from_the_mapping_and_not_from_a_connection()
    {
        MartenPlanTable table = Table<GinDoc>(static o => o.Schema.For<GinDoc>().GinIndexJsonData().Index(x => x.Color));

        table.Schema.Should().Be(Schema);
        table.Table.Should().Be("mt_doc_gindoc");
        table.GinOnData.Should().NotBeNull();
        table.Indexes.Should().Contain(static x => x.Computed);
        table.Indexes.Should().Contain(static x => !x.Computed);
    }
}
