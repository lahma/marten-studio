// The lambdas below are expression trees the advisor reads, never run: the string calls are the ones LINQ mode parses, with no culture to pick.
#pragma warning disable CA1304, CA1311, CA1847, CA1862, CA1866

using System.Linq.Expressions;

using Marten;
using Marten.Schema;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Query;
using DataStudio.Marten.Tests.Sql;

using DataStudio.Postgres.Services.Query;

namespace DataStudio.Marten.Tests.Query;

/// <summary>A document LINQ mode's index advice is judged against.</summary>
public sealed class LinqAdviceDoc
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Number { get; set; }

    public List<string> Tags { get; set; } = [];

    public List<LinqAdviceChild> Children { get; set; } = [];
}

/// <summary>An element of <see cref="LinqAdviceDoc.Children" />.</summary>
public sealed class LinqAdviceChild
{
    public string Label { get; set; } = string.Empty;
}

/// <summary>
/// PL-4: LINQ mode's index advice judges the expression Marten's statement compares - <c>lower(…)</c> for <c>ToLower()</c>, the cast for a number,
/// the column for a duplicated member - with no database: the index definitions are the ones Postgres prints.
/// </summary>
public class LinqIndexAdvisorTests
{
    private const string Lower = "CREATE INDEX i ON studio_sql.mt_doc_linqadvicedoc USING btree (lower((data ->> 'Name'::text)))";

    private const string Plain = "CREATE INDEX i ON studio_sql.mt_doc_linqadvicedoc USING btree (((data ->> 'Name'::text)))";

    private const string PatternOps = "CREATE INDEX i ON studio_sql.mt_doc_linqadvicedoc USING btree (((data ->> 'Name'::text)) text_pattern_ops)";

    private static LinqIndexAdvice Advise(Func<IQueryable<LinqAdviceDoc>, IQueryable<LinqAdviceDoc>> query, string[] definitions, Action<StoreOptions>? configure = null, bool tenantSelected = false)
    {
        IDocumentType mapping = SqlTestStore.DocumentType<LinqAdviceDoc>(configure);
        DocumentTableInfo table = DocumentTableInfo.FromDocumentType(mapping);
        IQueryable<LinqAdviceDoc> source = Array.Empty<LinqAdviceDoc>().AsQueryable();
        Expression composed = query(source).Expression;

        return LinqIndexAdvisor.Build(
            composed,
            source.Expression,
            mapping.IdMember,
            table,
            [.. definitions.Select(static (x, i) => new PostgresIndex("index_" + i, x))],
            static x => x,
            null,
            mapping,
            tenantSelected);
    }

    private const string TenantLed = "CREATE INDEX i ON studio_sql.mt_doc_linqadvicedoc USING btree (tenant_id, ((data ->> 'Name'::text)))";

    /// <summary>REVIEW-PL-4 F1: a tenant-led index serves Marten's statement only where it tests <c>tenant_id</c>, which it does with a tenant selected and not under <c>AnyTenant()</c>.</summary>
    [Fact]
    public void A_tenant_led_index_serves_a_comparison_only_with_a_tenant_selected()
    {
        static void Tenanted(StoreOptions o) => o.Schema.For<LinqAdviceDoc>().MultiTenanted();

        LinqIndexAdvice selected = Advise(static q => q.Where(static x => x.Name == "a"), [TenantLed], Tenanted, tenantSelected: true);

        selected.Worst.Should().Be(IndexVerdictLevel.Green);
        selected.Verdicts.Should().ContainSingle().Which.Verdict.Reason.Should().Be("The index index_0 serves this comparison.");

        LinqIndexAdvice anyTenant = Advise(static q => q.Where(static x => x.Name == "a"), [TenantLed], Tenanted, tenantSelected: false);

        anyTenant.Worst.Should().NotBe(IndexVerdictLevel.Green, "with no tenant selected Marten's statement leaves tenant_id out, and Postgres before 18 does not use the index");
    }

    [Fact]
    public void A_ToLower_comparison_is_green_beside_a_lower_index_and_asks_for_the_casing_beside_the_plain_one()
    {
        LinqIndexAdvice served = Advise(static q => q.Where(static x => x.Name.ToLower() == "a"), [Lower]);

        served.Worst.Should().Be(IndexVerdictLevel.Green);
        served.Verdicts.Should().ContainSingle().Which.Verdict.Reason.Should().Be("The index index_0 serves this comparison.");

        LinqIndexAdvice plain = Advise(static q => q.Where(static x => x.Name.ToLower() == "a"), [Plain]);

        plain.Worst.Should().Be(IndexVerdictLevel.Red);
        plain.Verdicts.Single().Verdict.Reason.Should().Be("lower(Name) is not the expression any index starts with.");
        plain.Verdicts.Single().Verdict.Suggestion.Should().Be(
            "options.Schema.For<LinqAdviceDoc>().Index(x => x.Name, i => i.Casing = ComputedIndex.Casings.Lower);");
        plain.WhatIf.Should().BeEmpty("a configured index is not the one MartenIndexDdl.Computed imagines");
    }

    [Fact]
    public void A_ToUpper_comparison_asks_for_the_upper_casing_and_Trim_names_a_function_no_line_serves()
    {
        Advise(static q => q.Where(static x => x.Name.ToUpperInvariant() == "A"), [Plain]).Verdicts.Single().Verdict.Suggestion
            .Should().Contain("ComputedIndex.Casings.Upper");

        LinqIndexVerdict trimmed = Advise(static q => q.Where(static x => x.Name.Trim() == "A"), [Plain]).Verdicts.Single();

        trimmed.Verdict.Reason.Should().Be("Name is compared through trim(), which no index the studio can recommend serves.");
        trimmed.Verdict.Suggestion.Should().BeNull();
    }

    [Fact]
    public void A_plain_comparison_is_red_beside_only_a_lower_index_and_green_beside_the_plain_one()
    {
        LinqIndexAdvice beside = Advise(static q => q.Where(static x => x.Name == "a"), [Lower]);

        beside.Worst.Should().Be(IndexVerdictLevel.Red);
        beside.Verdicts.Single().Verdict.Reason.Should().Contain("which the index index_0 does not serve");
        beside.Verdicts.Single().Verdict.Suggestion.Should().Be("options.Schema.For<LinqAdviceDoc>().Duplicate(x => x.Name);");
        beside.WhatIf.Should().ContainSingle("a Duplicate line is imagined as the computed index Marten would create");

        Advise(static q => q.Where(static x => x.Name == "a"), [Plain]).Worst.Should().Be(IndexVerdictLevel.Green);
    }

    [Fact]
    public void A_number_is_judged_by_Martens_cast()
    {
        const string cast = "CREATE INDEX i ON studio_sql.mt_doc_linqadvicedoc USING btree ((((data ->> 'Number'::text))::integer))";

        Advise(static q => q.Where(static x => x.Number > 5), [cast]).Worst.Should().Be(IndexVerdictLevel.Green);
        Advise(static q => q.Where(static x => x.Number > 5), [Plain]).Worst.Should().Be(IndexVerdictLevel.Red);
    }

    [Fact]
    public void A_duplicated_member_is_judged_by_its_column_and_through_a_function_by_what_the_function_makes_of_it()
    {
        static void Duplicated(StoreOptions o) => o.Schema.For<LinqAdviceDoc>().Duplicate(x => x.Name);
        const string column = "CREATE INDEX i ON studio_sql.mt_doc_linqadvicedoc USING btree (name)";

        Advise(static q => q.Where(static x => x.Name == "a"), [column], Duplicated).Worst.Should().Be(IndexVerdictLevel.Green);
        Advise(static q => q.Where(static x => x.Name == "a"), [], Duplicated).Worst.Should().Be(IndexVerdictLevel.Red);
        Advise(static q => q.Where(static x => x.Name.ToLower() == "a"), [column], Duplicated).Verdicts.Single().Verdict.Suggestion
            .Should().Contain("ComputedIndex.Casings.Lower");
    }

    [Fact]
    public void StartsWith_is_a_prefix_and_with_an_ignore_case_comparison_a_pattern()
    {
        LinqIndexVerdict prefix = Advise(static q => q.Where(static x => x.Name.StartsWith("a")), [Plain]).Verdicts.Single();

        prefix.Verdict.Level.Should().Be(IndexVerdictLevel.Amber, "a default b-tree serves a prefix only on a C-collation database");
        prefix.Verdict.Reason.Should().StartWith("A LIKE on Name that starts with fixed text is served by a b-tree only with the text_pattern_ops operator class");
        prefix.Verdict.Suggestion.Should().Be("options.Schema.For<LinqAdviceDoc>().Index(x => x.Name, i => i.Mask = \"? text_pattern_ops\");");

        Advise(static q => q.Where(static x => x.Name.StartsWith("a")), [PatternOps]).Worst.Should().Be(IndexVerdictLevel.Green);

        LinqIndexVerdict pattern = Advise(static q => q.Where(static x => x.Name.StartsWith("a", StringComparison.OrdinalIgnoreCase)), [PatternOps]).Verdicts.Single();

        pattern.Verdict.Level.Should().Be(IndexVerdictLevel.Red);
        pattern.Verdict.Reason.Should().Contain("is served only by a trigram index");
        pattern.Verdict.Suggestion.Should().BeNull();

        Advise(static q => q.Where(static x => x.Name.EndsWith("a")), [PatternOps]).Verdicts.Single().Verdict.Reason.Should().Contain("trigram");
        Advise(static q => q.Where(static x => x.Name.Contains("a")), [PatternOps]).Verdicts.Single().Verdict.Reason.Should().Contain("trigram");
    }

    [Fact]
    public void A_not_equal_test_is_red_and_offers_nothing()
    {
        LinqIndexVerdict verdict = Advise(static q => q.Where(static x => x.Name != "a"), [Plain]).Verdicts.Single();

        verdict.Verdict.Level.Should().Be(IndexVerdictLevel.Red);
        verdict.Verdict.Suggestion.Should().BeNull();
    }

    [Fact]
    public void Contains_on_a_collection_is_containment_on_data()
    {
        LinqIndexAdvice without = Advise(static q => q.Where(static x => Enumerable.Contains(x.Tags, "a")), []);

        without.Verdicts.Single().Subject.Should().Be("Tags");
        without.Verdicts.Single().Verdict.Reason.Should().Be("Containment without a GIN index on data reads every document.");
        without.Verdicts.Single().Verdict.Suggestion.Should().Be("options.Schema.For<LinqAdviceDoc>().GinIndexJsonData();");
        without.WhatIf.Should().BeEmpty("a GIN index is not one the what-if imagines");

        const string gin = "CREATE INDEX i ON studio_sql.mt_doc_linqadvicedoc USING gin (data jsonb_path_ops)";

        Advise(static q => q.Where(static x => Enumerable.Contains(x.Tags, "a")), [gin]).Worst.Should().Be(IndexVerdictLevel.Green);
    }

    [Fact]
    public void A_condition_on_a_collections_elements_is_left_to_the_plan()
    {
        LinqIndexVerdict verdict = Advise(static q => q.Where(static x => x.Children.Any(c => c.Label == "z")), []).Verdicts.Single();

        verdict.Verdict.Level.Should().Be(IndexVerdictLevel.Amber);
        verdict.Verdict.Reason.Should().Be(
            "Marten tests the elements of Children by containment or by a JSON path, on data or on the member itself depending on the condition, "
            + "which the studio does not judge here: the plan below shows whether an index served it.");
        verdict.Verdict.Suggestion.Should().BeNull();
    }

    [Fact]
    public void A_function_the_studio_cannot_read_and_no_mapping_are_said_so()
    {
        LinqIndexVerdict length = Advise(static q => q.Where(static x => x.Name.Length > 3), [Plain]).Verdicts.Single();

        length.Verdict.Level.Should().Be(IndexVerdictLevel.Amber);
        length.Verdict.Reason.Should().Be(
            "The studio cannot tell which expression Marten's statement compares for Name, so it cannot say whether an index serves it: the plan below shows what Postgres chose.");

        IDocumentType mapping = SqlTestStore.DocumentType<LinqAdviceDoc>();
        IQueryable<LinqAdviceDoc> source = Array.Empty<LinqAdviceDoc>().AsQueryable();

        LinqIndexAdvisor.Build(
                source.Where(static x => x.Name == "a").Expression, source.Expression, mapping.IdMember, DocumentTableInfo.FromDocumentType(mapping), [], static x => x, null)
            .Verdicts.Single().Verdict.Reason.Should().Contain("cannot tell which expression Marten's statement compares");
    }

    [Fact]
    public void The_id_is_the_primary_key()
    {
        Advise(static q => q.Where(static x => x.Id == Guid.Empty), []).Verdicts.Single().Verdict.Level.Should().Be(IndexVerdictLevel.Green);
    }
}
