using Marten;
using Marten.Schema;

using DataStudio.Marten.Services.Query;
using DataStudio.Marten.Tests.Sql;

using DataStudio.Postgres.Services.Query;

namespace DataStudio.Marten.Tests.Statements;

/// <summary>
/// #186: the text rules that decide whether an index the store declares starts with exactly the expression a filter tests - on the
/// DDL text Marten really writes (built through <see cref="MartenPlanTable.From" />), with no Postgres.
/// </summary>
public class JsonIndexExpressionTests
{
    private static MartenPlanTable Table<T>(Action<StoreOptions> configure) => MartenPlanTable.From(SqlTestStore.DocumentType<T>(configure), null);

    [Theory]
    [InlineData("lower((d.data ->> 'Email'::text))", "lower(data ->> 'Email')", "lowerdata->>'Email'")]
    [InlineData("((d.data ->> 'Number'::text))::integer", "(CAST(data ->> 'Number' as integer))", "data->>'Number'::integer")]
    [InlineData("((d.data -> 'Address'::text) ->> 'City'::text)", "(data -> 'Address' ->> 'City')", "data->'Address'->>'City'")]
    [InlineData("(d.data -> 'Children'::text)", "(data -> 'Children')", "data->'Children'")]
    [InlineData("public.mt_immutable_timestamp((d.data ->> 'Date'::text))", "(public.mt_immutable_timestamp(data ->> 'Date'))", "mt_immutable_timestampdata->>'Date'")]
    [InlineData("d.data", "data", "data")]
    [InlineData("(d.data #>> '{Address,City}'::text[])", "data #>> '{Address,City}'", "data#>>'{Address,City}'")]
    [InlineData("(((d.data ->> 'Tags'::text))::jsonb)", "((CAST(data ->> 'Tags' as jsonb)))", "data->>'Tags'::jsonb")]
    public void Normalize_makes_the_plans_text_and_Martens_DDL_equal(string plan, string ddl, string expected)
    {
        JsonIndexExpression.Normalize(plan).Should().Be(expected);
        JsonIndexExpression.Normalize(ddl).Should().Be(expected);
    }

    [Theory]
    [InlineData("x::int4", "x::integer")]
    [InlineData("x::character varying(40)", "x::varchar")]
    [InlineData("x::timestamp(3) with time zone", "x::timestamptz")]
    [InlineData("cast(x as numeric(10, 2))", "x::numeric")]
    [InlineData("x::pg_catalog.int8", "x::bigint")]
    [InlineData("cast(cast(x as text) as int)", "x::text::integer")]
    public void Normalize_reads_types_through_their_aliases_and_modifiers(string left, string right)
    {
        JsonIndexExpression.Normalize(left).Should().Be(JsonIndexExpression.Normalize(right));
        JsonIndexExpression.Normalize(left).Should().NotBeEmpty();
    }

    [Fact]
    public void Normalize_keeps_what_differs()
    {
        JsonIndexExpression.Normalize("(d.data ->> 'Email'::text)").Should().NotBe(JsonIndexExpression.Normalize("lower(data ->> 'Email')"));
        JsonIndexExpression.Normalize("data ->> 'Color'").Should().NotBe(JsonIndexExpression.Normalize("data ->> 'color'"), "a JSON key keeps its case");
        JsonIndexExpression.Normalize("data ->> 'A'").Should().NotBe(JsonIndexExpression.Normalize("data -> 'A'"));
        JsonIndexExpression.Normalize("((d.data ->> 'N'::text))::integer").Should().NotBe(JsonIndexExpression.Normalize("((d.data ->> 'N'::text))::bigint"));
    }

    [Fact]
    public void Normalize_copies_a_literal_whole()
    {
        JsonIndexExpression.Normalize("data ->> 'a''b'").Should().Be("data->>'a''b'");
        JsonIndexExpression.Normalize("data ->> 'a b ( ) :: cast'").Should().Be("data->>'a b ( ) :: cast'");
        JsonIndexExpression.Normalize("data ->> E'it\\'s'").Should().Be("data->>E'it\\'s'");
        JsonIndexExpression.Normalize("(d.data ->> 'it''s'::text)").Should().Be("data->>'it''s'");
    }

    [Fact]
    public void Input_past_the_bound_is_not_read()
    {
        string hostile = "data ->> '" + new string('a', PlanConditionText.MaxCharacters) + "'";

        JsonIndexExpression.Normalize(hostile).Should().BeEmpty();
        JsonIndexExpression.Keys("CREATE INDEX x ON t USING btree ((" + hostile + "))").Should().BeEmpty();
        JsonIndexExpression.Conjuncts(hostile).Should().BeEmpty();
        JsonIndexExpression.Method("CREATE INDEX x ON t USING gin (" + hostile + ")").Should().BeEmpty();
        JsonIndexExpression.Normalize(string.Concat(Enumerable.Repeat("a ", PlanConditionText.MaxTokens + 1))).Should().BeEmpty();
    }

    [Fact]
    public void Keys_and_Method_read_the_DDL_Marten_writes()
    {
        MartenPlanTable gin = Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().GinIndexJsonData());
        JsonIndexExpression.Method(gin.Indexes.Single().Definition).Should().Be("gin");
        JsonIndexExpression.Keys(gin.Indexes.Single().Definition).Should().Equal("data");

        MartenPlanTable member = Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().GinIndexJsonDataMember(x => x.Children));
        JsonIndexExpression.Method(member.Indexes.Single().Definition).Should().Be("gin");
        JsonIndexExpression.Keys(member.Indexes.Single().Definition).Should().ContainSingle()
            .Which.Should().Be("(data -> 'Children')");

        MartenPlanTable plain = Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().Index(x => x.Color));
        JsonIndexExpression.Method(plain.Indexes.Single().Definition).Should().Be("btree");
        JsonIndexExpression.Normalize(JsonIndexExpression.Keys(plain.Indexes.Single().Definition).Single()).Should().Be("data->>'Color'");

        MartenPlanTable lower = Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().Index(x => x.Color, i => i.Casing = ComputedIndex.Casings.Lower));
        JsonIndexExpression.Normalize(JsonIndexExpression.Keys(lower.Indexes.Single().Definition).Single()).Should().Be("lowerdata->>'Color'");

        MartenPlanTable composite = Table<PlanDoc>(static o => o.Schema.For<PlanDoc>().Index([x => x.Number, x => x.Color]));
        IReadOnlyList<string> keys = JsonIndexExpression.Keys(composite.Indexes.Single().Definition);
        keys.Select(JsonIndexExpression.Normalize).Should().Equal("data->>'Number'::integer", "data->>'Color'");
    }

    [Fact]
    public void Keys_cut_an_operator_class_a_sort_order_and_a_collation()
    {
        JsonIndexExpression.Keys("CREATE INDEX i ON public.t USING gin (data jsonb_path_ops)").Should().Equal("data");
        JsonIndexExpression.Keys("CREATE INDEX i ON public.t USING gin ((data -> 'Children') jsonb_path_ops)").Should().Equal("(data -> 'Children')");
        JsonIndexExpression.Keys("CREATE INDEX i ON public.t USING btree (a DESC NULLS LAST, lower(b) COLLATE \"C\", (c))").Should().Equal("a", "lower(b)", "(c)");
        JsonIndexExpression.Keys("CREATE INDEX i ON public.t USING btree ((data ->> 'a,)b'), x) WHERE (y = 1)").Should().Equal("(data ->> 'a,)b')", "x");
        JsonIndexExpression.Keys("not an index").Should().BeEmpty();
    }

    [Fact]
    public void LeadingKey_skips_tenant_id_only_on_a_conjoined_type()
    {
        MartenPlanTable table = Table<TenantPlanDoc>(static o => o.Schema.For<TenantPlanDoc>().MultiTenanted().Index(x => x.Color).StartIndexesByTenantId());
        MartenDeclaredIndex index = table.Indexes.Single(static x => x.Computed);

        JsonIndexExpression.Keys(index.Definition).Should().HaveCount(2);
        JsonIndexExpression.Normalize(JsonIndexExpression.LeadingKey(index, conjoined: false)!).Should().Be("tenant_id");
        JsonIndexExpression.Normalize(JsonIndexExpression.LeadingKey(index, conjoined: true)!).Should().Be("data->>'Color'");
        table.Info.TenancyStyle.Should().Be(JasperFx.MultiTenancy.TenancyStyle.Conjoined);

        JsonIndexExpression.LeadingKey(new MartenDeclaredIndex("x", "x", false), true).Should().BeNull();
    }

    [Fact]
    public void MentionsPath_is_the_old_covers_test()
    {
        const string ddl = "CREATE INDEX i ON public.t USING btree ((data -> 'Address' ->> 'City'))";

        JsonIndexExpression.MentionsPath(ddl, ["Address", "City"]).Should().BeTrue();
        JsonIndexExpression.MentionsPath(ddl, ["address", "City"]).Should().BeFalse();
        JsonIndexExpression.MentionsPath(ddl, ["City", "Address"]).Should().BeFalse();
    }

    [Fact]
    public void Conjuncts_read_a_soft_delete_predicate_however_it_is_written()
    {
        JsonIndexExpression.Conjuncts("(NOT d.mt_deleted)").Should().Equal("notmt_deleted");
        JsonIndexExpression.Conjuncts("mt_deleted = false").Should().Equal("notmt_deleted");
        JsonIndexExpression.Conjuncts("(mt_deleted = true)").Should().Equal("mt_deleted");
        JsonIndexExpression.Conjuncts("((NOT d.mt_deleted) AND ((d.data ->> 'Color'::text) = $1))").Should().Equal("notmt_deleted", "data->>'Color'=$1");
        JsonIndexExpression.Conjuncts("(d.data ->> 'a and b'::text) = 'x and y'").Should().ContainSingle();
        JsonIndexExpression.Conjuncts(null).Should().BeEmpty();
    }

    private static PlanNode Scan(string filter, string? indexCondition = null)
    {
        string json = "[{\"Plan\": {\"Node Type\": \"Seq Scan\", \"Schema\": \"s\", \"Relation Name\": \"mt_doc_x\", \"Alias\": \"d\", \"Filter\": \""
            + filter.Replace("\"", "\\\"", StringComparison.Ordinal) + "\""
            + (indexCondition is null ? string.Empty : ", \"Index Cond\": \"" + indexCondition + "\"") + "}}]";

        return QueryPlanReader.Read(json).Plan!.Root;
    }

    [Fact]
    public void Implies_asks_that_every_part_of_the_predicate_is_among_the_scans_conditions()
    {
        PlanNode soft = Scan("((NOT d.mt_deleted) AND ((d.data ->> 'Color'::text) = $1))");

        JsonIndexExpression.Implies(soft, "mt_deleted = false").Should().BeTrue();
        JsonIndexExpression.Implies(soft, "(NOT mt_deleted)").Should().BeTrue();
        JsonIndexExpression.Implies(soft, "mt_deleted").Should().BeFalse();
        JsonIndexExpression.Implies(Scan("((d.data ->> 'Color'::text) = $1)"), "mt_deleted = false").Should().BeFalse();
        JsonIndexExpression.Implies(Scan("((d.data ->> 'Color'::text) = $1)", "(NOT d.mt_deleted)"), "mt_deleted = false").Should().BeTrue("the index condition counts too");
        JsonIndexExpression.Implies(soft, string.Empty).Should().BeFalse();
    }
}
