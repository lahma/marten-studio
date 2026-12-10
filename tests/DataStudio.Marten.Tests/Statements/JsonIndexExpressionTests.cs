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
        JsonIndexExpression.Normalize(JsonIndexExpression.LeadingKey(index, skipTenantId: false)!).Should().Be("tenant_id");
        JsonIndexExpression.Normalize(JsonIndexExpression.LeadingKey(index, skipTenantId: true)!).Should().Be("data->>'Color'");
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

    // ------------------------------------------------------------------------------------------------------------------
    // PL-4: what an index starts with and how, the predicate, and the string overloads
    // ------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data ->> 'Name'::text)))", "((data ->> 'Name'::text))", null, null)]
    [InlineData("CREATE INDEX i ON public.t USING btree (lower((data ->> 'Email'::text)))", "lower((data ->> 'Email'::text))", null, null)]
    [InlineData("CREATE INDEX i ON public.t USING btree ((((data ->> 'Number'::text))::integer))", "(((data ->> 'Number'::text))::integer)", null, null)]
    [InlineData("CREATE INDEX i ON public.t USING btree (mt_immutable_timestamp((data ->> 'Date'::text)))", "mt_immutable_timestamp((data ->> 'Date'::text))", null, null)]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data #>> '{Email}'::text[])))", "((data #>> '{Email}'::text[]))", null, null)]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data ->> 'Name'::text)) text_pattern_ops)", "((data ->> 'Name'::text))", "text_pattern_ops", null)]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data ->> 'Name'::text)) COLLATE \"C\")", "((data ->> 'Name'::text))", null, "C")]
    [InlineData("CREATE INDEX i ON public.t USING gin (((data ->> 'Name'::text)) gin_trgm_ops)", "((data ->> 'Name'::text))", "gin_trgm_ops", null)]
    [InlineData("CREATE INDEX i ON public.t USING gin (data jsonb_path_ops)", "data", "jsonb_path_ops", null)]
    [InlineData("CREATE INDEX i ON public.t USING gin (((data -> 'Children'::text)) jsonb_path_ops)", "((data -> 'Children'::text))", "jsonb_path_ops", null)]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data ->> 'Number'::text)) DESC NULLS LAST)", "((data ->> 'Number'::text))", null, null)]
    [InlineData("CREATE INDEX i ON public.t USING gin (((data ->> 'Name'::text)) public.gin_trgm_ops)", "((data ->> 'Name'::text))", "gin_trgm_ops", null)]
    [InlineData("CREATE INDEX i ON public.t USING gist (((data ->> 'Name'::text)) gist_trgm_ops(siglen=32))", "((data ->> 'Name'::text))", "gist_trgm_ops", null)]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data ->> 'Name'::text)) COLLATE pg_catalog.\"C\" text_pattern_ops DESC)", "((data ->> 'Name'::text))", "text_pattern_ops", "C")]
    public void KeyParts_read_the_expression_the_operator_class_and_the_collation_of_a_deparsed_key(string definition, string expression, string? operatorClass, string? collation)
    {
        IndexKeyPart key = JsonIndexExpression.KeyParts(definition).Should().ContainSingle().Which;

        (key.Expression, key.OperatorClass, key.Collation).Should().Be((expression, operatorClass, collation));
        JsonIndexExpression.Keys(definition).Should().Equal(expression);
    }

    /// <summary>REVIEW-PL-7 F1: a key's sort order is read, and a key with no <c>NULLS</c> clause places its NULLs as Postgres does for its direction.</summary>
    [Theory]
    [InlineData("CREATE INDEX i ON public.t USING btree (mt_last_modified)", false, false)]
    [InlineData("CREATE INDEX i ON public.t USING btree (mt_last_modified ASC)", false, false)]
    [InlineData("CREATE INDEX i ON public.t USING btree (mt_last_modified DESC)", true, true)]
    [InlineData("CREATE INDEX i ON public.t USING btree (mt_last_modified DESC NULLS LAST)", true, false)]
    [InlineData("CREATE INDEX i ON public.t USING btree (mt_last_modified NULLS FIRST)", false, true)]
    [InlineData("CREATE INDEX i ON public.t USING btree (mt_last_modified ASC NULLS LAST)", false, false)]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data ->> 'Name'::text)) COLLATE pg_catalog.\"C\" text_pattern_ops DESC)", true, true)]
    public void KeyParts_read_the_sort_order_of_a_key(string definition, bool descending, bool nullsFirst)
    {
        IndexKeyPart key = JsonIndexExpression.KeyParts(definition).Should().ContainSingle().Which;

        key.Descending.Should().Be(descending);
        key.NullsFirst.Should().Be(nullsFirst);
    }

    [Fact]
    public void KeyParts_read_the_order_of_each_key_of_a_composite_index()
    {
        IReadOnlyList<IndexKeyPart> keys = JsonIndexExpression.KeyParts("CREATE INDEX i ON public.t USING btree (tenant_id, number DESC)");

        keys[0].Descending.Should().BeFalse();
        keys[1].Descending.Should().BeTrue();
        keys[1].NullsFirst.Should().BeTrue();
    }

    [Fact]
    public void KeyParts_read_each_key_of_a_composite_index()
    {
        IReadOnlyList<IndexKeyPart> keys = JsonIndexExpression.KeyParts(
            "CREATE INDEX i ON public.t USING btree (tenant_id, ((data ->> 'Name'::text)) text_pattern_ops) WHERE (mt_deleted = false)");

        keys.Should().Equal(new IndexKeyPart("tenant_id", null, null), new IndexKeyPart("((data ->> 'Name'::text))", "text_pattern_ops", null));
        JsonIndexExpression.KeyParts("not an index").Should().BeEmpty();
    }

    [Theory]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data ->> 'Name'::text))) WHERE (mt_deleted = false)", "(mt_deleted = false)")]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data ->> 'Name'::text))) WHERE mt_deleted", "mt_deleted")]
    [InlineData("CREATE INDEX i ON public.t USING btree ((data ->> 'Name')) WHERE (mt_deleted);", "(mt_deleted)")]
    [InlineData("CREATE INDEX i ON public.t USING btree ((data ->> 'Name')) INCLUDE (id) where (mt_deleted = false) ;", "(mt_deleted = false)")]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data ->> 'where x'::text)))", null)]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data ->> 'Name'::text)))", null)]
    [InlineData("CREATE INDEX i ON public.t USING btree (((data ->> 'Name'::text))) WHERE", null)]
    public void Predicate_is_the_text_after_a_where_outside_the_column_list(string definition, string? expected)
    {
        JsonIndexExpression.Predicate(definition).Should().Be(expected);
    }

    [Theory]
    [InlineData("(((d.tenant_id)::text = $1) AND ((d.data ->> 'Name'::text) = $2))", true)]
    [InlineData("(\"tenant_id\" = ANY ($1))", true)]
    [InlineData("((d.data ->> 'Name'::text) = $1)", false)]
    [InlineData("((d.data ->> 'Name'::text) = 'tenant_id')", false)]
    [InlineData("((d.data ->> 'tenant_id'::text) = $1)", false)]
    [InlineData("((d.tenant_id)::text <> $1)", false)]
    [InlineData("((d.tenant_id)::text IS NOT NULL)", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TestsTenantId_reads_a_comparison_of_the_column_among_the_conjuncts(string? conditions, bool expected) =>
        JsonIndexExpression.TestsTenantId(conditions).Should().Be(expected);

    [Fact]
    public void TestsTenantId_reads_a_filter_of_any_length_without_scanning_it()
    {
        string huge = "((d.tenant_id)::text = $1) AND " + string.Join(" AND ", Enumerable.Repeat("((d.data ->> 'a'::text) = $2)", 1_000_000 / 30));

        huge.Length.Should().BeGreaterThan(900_000);
        JsonIndexExpression.TestsTenantId(huge).Should().BeFalse("past the cap there are no conjuncts, so the scan is not judged to test it");
        JsonIndexExpression.TestsTenantId("((d.tenant_id)::text = $1) AND ((d.data ->> 'a'::text) = $2)").Should().BeTrue();
    }

    [Fact]
    public void LeadingKey_and_Implies_have_string_overloads()
    {
        const string tenant = "CREATE INDEX i ON public.t USING btree (tenant_id, ((data ->> 'Name'::text)))";

        JsonIndexExpression.LeadingKey(tenant, skipTenantId: true).Should().Be("((data ->> 'Name'::text))");
        JsonIndexExpression.LeadingKey(tenant, skipTenantId: false).Should().Be("tenant_id");
        JsonIndexExpression.LeadingKey("nothing", skipTenantId: true).Should().BeNull();

        JsonIndexExpression.Implies("((NOT d.mt_deleted) AND (x = 1))", "mt_deleted = false").Should().BeTrue();
        JsonIndexExpression.Implies("(x = 1)", "mt_deleted = false").Should().BeFalse();
        JsonIndexExpression.Implies((string?)null, "mt_deleted = false").Should().BeFalse();
        JsonIndexExpression.Implies("((NOT d.mt_deleted) AND (x = 1))", " ").Should().BeFalse();
    }

    [Fact]
    public void Implies_reads_into_a_parenthesised_conjunction_joined_to_another_condition()
    {
        PlanNode node = Scan("((NOT d.mt_deleted) AND ((d.data ->> 'Color'::text) = $1))", "(d.tenant_id = 'a'::text)");

        JsonIndexExpression.ConditionsOf(node).Should().Contain("tenant_id");
        JsonIndexExpression.Implies(node, "mt_deleted = false").Should().BeTrue();
        JsonIndexExpression.Implies(node, "tenant_id = 'a'").Should().BeTrue();
    }

    [Fact]
    public void The_expressions_a_statement_Marten_and_Postgres_write_are_the_same_text()
    {
        // Marten's locator, Postgres' deparse of the index, and the Documents search's own comparison.
        JsonIndexExpression.Normalize("(d.data #>> '{Email}')").Should().Be(JsonIndexExpression.Normalize("((data #>> '{Email}'::text[]))"));
        JsonIndexExpression.Normalize("((d.data #>> '{Number}'))::numeric").Should().NotBe(JsonIndexExpression.Normalize("(((data ->> 'Number'::text))::integer)"));
        JsonIndexExpression.Normalize("(data ->> 'Name')").Should().Be(JsonIndexExpression.Normalize("((data ->> 'Name'::text))"));
        JsonIndexExpression.Normalize("(data ->> 'Name')").Should().NotBe(JsonIndexExpression.Normalize("((d.data #>> '{Name}'))"));
        JsonIndexExpression.Normalize("lower(d.data ->> 'Name')").Should().Be(JsonIndexExpression.Normalize("lower((data ->> 'Name'::text))"));
    }

    [Fact]
    public void OperandAround_reads_a_member_in_a_condition_longer_than_the_bound_and_gives_the_text_as_written()
    {
        string filter = "((d.data ->> 'Status'::text) = ANY ('{" + string.Join(",", Enumerable.Repeat("opened", 1500)) + "}'::text[]))";
        filter.Length.Should().BeGreaterThan(PlanConditionText.MaxCharacters);

        int start = filter.IndexOf("d.data", StringComparison.Ordinal);
        int end = filter.IndexOf("::text) =", StringComparison.Ordinal) + "::text".Length;

        (string operand, string? wrapper, string text) = JsonIndexExpression.OperandAround(filter, start, end);

        operand.Should().Be("data->>'Status'");
        wrapper.Should().BeNull();
        text.Should().Be("(d.data ->> 'Status'::text)");
    }
}
