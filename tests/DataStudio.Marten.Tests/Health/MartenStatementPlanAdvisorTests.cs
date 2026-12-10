using Marten;

using DataStudio.Marten.Services.Health.Checks;
using DataStudio.Marten.Tests.Sql;
using DataStudio.Marten.Tests.Statements;

using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Sources;

namespace DataStudio.Marten.Tests.Health;

/// <summary>
/// PL-4: T02's statement advisor reads what a statement's filter compares and asks the one index judge about exactly that expression, so an index
/// on another expression of the same member does not count, and a duplicated member read from the JSON is named as such.
/// </summary>
public class MartenStatementPlanAdvisorTests
{
    private static StudioTable Table(Action<StoreOptions>? configure = null) =>
        MartenTables.Table(SqlTestStore.Schema, "mt_doc_plandoc", StudioTableKind.DocumentTable, false, SqlTestStore.DocumentType<PlanDoc>(configure));

    private static IndexFacts Index(StudioTable table, string key, string method = "btree", string tail = "") =>
        new(
            table,
            new HealthIndexRow { Schema = table.Schema, Table = table.Table, Name = "ix_x", Definition = "CREATE INDEX ix_x ON " + table.Schema + "." + table.Table + " USING " + method + " (" + key + tail + ")" },
            IndexOrigin.Declared);

    private static HealthScanAdvice Advise(StudioTable table, string filter, params IndexFacts[] indexes) =>
        MartenStatementPlanAdvisor.Instance.AdviseSequentialScan(table, filter, indexes).Should().NotBeNull().And.Subject.As<HealthScanAdvice>();

    [Fact]
    public void A_lower_index_does_not_make_a_plain_comparison_served()
    {
        StudioTable table = Table();

        HealthScanAdvice advice = Advise(table, "((d.data ->> 'Color'::text) = $1)", Index(table, "lower((data ->> 'Color'::text))"));

        HealthIndexVerdict verdict = advice.Verdicts.Should().ContainSingle().Subject;
        verdict.Subject.Should().Be("Color");
        verdict.Reason.Should().Contain("does not serve: an index serves a filter on exactly the expression it starts with");
        verdict.Suggestion.Should().Contain("Duplicate(x => x.Color)");
    }

    [Fact]
    public void An_index_on_exactly_the_expression_serves_it_and_one_on_the_path_form_serves_the_path_form()
    {
        StudioTable table = Table();

        Advise(table, "((d.data ->> 'Color'::text) = $1)", Index(table, "((data ->> 'Color'::text))")).Verdicts.Should().BeEmpty();
        Advise(table, "((d.data #>> '{Color}'::text[]) = $1)", Index(table, "((data ->> 'Color'::text))")).Verdicts.Should().ContainSingle();
        Advise(table, "((d.data #>> '{Color}'::text[]) = $1)", Index(table, "((data #>> '{Color}'::text[]))")).Verdicts.Should().BeEmpty();
    }

    /// <summary>REVIEW-PL-4 F1: T02 counts a tenant-led index only for a scan whose filter tests <c>tenant_id</c>.</summary>
    [Fact]
    public void A_tenant_led_index_serves_a_conjoined_types_scan_only_when_its_filter_tests_tenant_id()
    {
        StudioTable table = Table(static o => o.Schema.For<PlanDoc>().MultiTenanted());
        IndexFacts led = Index(table, "tenant_id, ((data ->> 'Color'::text))");

        Advise(table, "(((d.tenant_id)::text = $1) AND ((d.data ->> 'Color'::text) = $2))", led).Verdicts.Should().BeEmpty();
        Advise(table, "((d.data ->> 'Color'::text) = $1)", led).Verdicts.Should().ContainSingle();
    }

    [Fact]
    public void A_duplicated_member_read_from_the_JSON_gives_no_verdict_and_names_that_subject()
    {
        StudioTable table = Table(static o => o.Schema.For<PlanDoc>().Duplicate(x => x.Color));

        HealthScanAdvice advice = Advise(table, "((d.data ->> 'Color'::text) = $1)", Index(table, "color"));

        advice.Subjects.Should().Equal("Color (from the JSON, not its duplicated column color)");
        advice.Verdicts.Should().BeEmpty("the verdict's sentence has no line to offer: the statement should compare the column");
    }

    [Fact]
    public void A_duplicated_column_read_by_its_name_is_still_judged_by_the_column()
    {
        StudioTable table = Table(static o => o.Schema.For<PlanDoc>().Duplicate(x => x.Color));

        Advise(table, "((d.color)::text = $1)").Subjects.Should().Equal("Color (duplicated column color)");
        Advise(table, "((d.color)::text = $1)", Index(table, "color")).Verdicts.Should().BeEmpty();
        Advise(table, "((d.color)::text = $1)").Verdicts.Should().ContainSingle().Which.Suggestion.Should().Contain("Index(x => x.Color)");
    }

    [Fact]
    public void Containment_on_a_member_gives_the_member_GIN_line_and_whole_document_containment_the_data_one()
    {
        StudioTable table = Table();

        HealthIndexVerdict member = Advise(table, "((d.data -> 'Children'::text) @> $1)").Verdicts.Should().ContainSingle().Subject;

        member.Subject.Should().Be("Children containment (@>)");
        member.Suggestion.Should().Contain("GinIndexJsonDataMember(x => x.Children)");

        HealthIndexVerdict whole = Advise(table, "(d.data @> $1)").Verdicts.Should().ContainSingle().Subject;

        whole.Subject.Should().Be("JSON containment (@>)");
        whole.Suggestion.Should().Contain("GinIndexJsonData()");

        Advise(table, "(d.data @> $1)", Index(table, "data", "gin", " jsonb_path_ops")).Verdicts.Should().BeEmpty();
        Advise(table, "((d.data -> 'Children'::text) @> $1)", Index(table, "data", "gin", " jsonb_path_ops")).Verdicts.Should().ContainSingle("data's GIN index is not the member's");
        Advise(table, "((d.data -> 'Children'::text) @> $1)", Index(table, "((data -> 'Children'::text))", "gin", " jsonb_path_ops")).Verdicts.Should().BeEmpty();
    }

    [Fact]
    public void Key_existence_is_named_and_a_LIKE_prefix_asks_for_text_pattern_ops()
    {
        StudioTable table = Table();

        Advise(table, "(d.data ? 'Color'::text)", Index(table, "data", "gin", " jsonb_path_ops")).Subjects.Should().Equal("JSON key existence (?)");
        Advise(table, "((d.data ->> 'Color'::text) ~~ 'red%'::text)", Index(table, "((data ->> 'Color'::text))")).Verdicts.Should().ContainSingle()
            .Which.Suggestion.Should().Contain("i.Mask = \"? text_pattern_ops\"");
        Advise(table, "((d.data ->> 'Color'::text) ~~ 'red%'::text)", Index(table, "((data ->> 'Color'::text))", tail: " text_pattern_ops")).Verdicts.Should().BeEmpty();
    }

    [Fact]
    public void A_not_equal_test_is_named_and_gets_no_line()
    {
        StudioTable table = Table();

        HealthScanAdvice advice = Advise(table, "((d.data ->> 'Color'::text) <> $1)");

        advice.Subjects.Should().Equal("Color");
        advice.Verdicts.Should().BeEmpty();
    }

    [Fact]
    public void A_placeholder_where_a_key_should_be_is_unnamed_and_a_non_document_table_is_not_advised_on()
    {
        StudioTable table = Table();

        MartenStatementPlanAdvisor.Instance.AdviseSequentialScan(table, "((d.data ->> $2) = $1)", []).Should().BeEquivalentTo(
            new HealthScanAdvice([], true, []));
        MartenStatementPlanAdvisor.Instance.AdviseSequentialScan(new StudioTable("s", "t", StudioTableKind.Relational, StudioTableOwnership.Owned), "x", []).Should().BeNull();
    }
}
