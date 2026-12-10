using DataStudio.Marten.Services.Query;

namespace DataStudio.Marten.Tests.Statements;

/// <summary>
/// PL-4: the one rule every index advisor asks - does an index serve this use of this expression - on the definitions Postgres prints,
/// measured on PostgreSQL 15 and 18 in a UTF-8 locale.
/// </summary>
public class JsonIndexServingTests
{
    private static readonly string Name = JsonIndexExpression.Normalize("(data ->> 'Name')");

    private static JsonIndexCandidate Index(string key, string method = "btree", string? predicate = null, string tail = "") =>
        new("i", "CREATE INDEX i ON public.t USING " + method + " (" + key + tail + ")" + (predicate is null ? string.Empty : " WHERE " + predicate), predicate);

    private static JsonServing Judge(JsonIndexCandidate index, JsonIndexUse use, bool testsTenantId = false, string? conditions = null, string? operand = null) =>
        JsonIndexServing.Judge([index], operand ?? Name, use, testsTenantId, conditions);

    private const string NameKey = "((data ->> 'Name'::text))";

    [Theory]
    [InlineData("Equality", true)]
    [InlineData("Other", true)]
    [InlineData("Range", true)]
    [InlineData("Prefix", false)]
    [InlineData("UnknownPattern", false)]
    [InlineData("Pattern", false)]
    [InlineData("NotEqual", false)]
    [InlineData("Negated", false)]
    [InlineData("Containment", false)]
    [InlineData("KeyExists", false)]
    public void A_default_btree_serves_equality_and_a_range_only(string use, bool serves)
    {
        (Judge(Index(NameKey), Enum.Parse<JsonIndexUse>(use)).Serving is not null).Should().Be(serves);
    }

    [Fact]
    public void A_default_btree_is_collation_dependent_for_a_prefix()
    {
        JsonServing prefix = Judge(Index(NameKey), JsonIndexUse.Prefix);

        prefix.Serving.Should().BeNull();
        prefix.CollationDependent.Should().NotBeNull();
        Judge(Index(NameKey), JsonIndexUse.UnknownPattern).CollationDependent.Should().NotBeNull();
        Judge(Index(NameKey), JsonIndexUse.Pattern).CollationDependent.Should().BeNull("a pattern is no prefix");
        Judge(Index(NameKey), JsonIndexUse.Equality).CollationDependent.Should().BeNull();
    }

    [Fact]
    public void A_text_pattern_ops_key_serves_a_prefix_and_equality_and_not_a_range()
    {
        JsonIndexCandidate index = Index(NameKey, tail: " text_pattern_ops");

        Judge(index, JsonIndexUse.Prefix).Serving.Should().NotBeNull();
        Judge(index, JsonIndexUse.UnknownPattern).Serving.Should().NotBeNull();
        Judge(index, JsonIndexUse.Equality).Serving.Should().NotBeNull();
        Judge(index, JsonIndexUse.Range).Serving.Should().BeNull();
        Judge(index, JsonIndexUse.Pattern).Serving.Should().BeNull("not a pattern that does not start with fixed text, and not ILIKE");
        Judge(index, JsonIndexUse.Prefix).CollationDependent.Should().BeNull();
    }

    [Fact]
    public void A_C_collated_key_serves_a_prefix_and_not_equality()
    {
        JsonIndexCandidate index = Index(NameKey, tail: " COLLATE \"C\"");

        Judge(index, JsonIndexUse.Prefix).Serving.Should().NotBeNull();
        Judge(index, JsonIndexUse.Equality).Serving.Should().BeNull("an equality under the default collation");
        Judge(index, JsonIndexUse.Range).Serving.Should().BeNull();
        Judge(Index(NameKey, tail: " COLLATE \"POSIX\""), JsonIndexUse.Prefix).Serving.Should().NotBeNull();
        Judge(Index(NameKey, tail: " COLLATE \"en_US\""), JsonIndexUse.Prefix).Serving.Should().BeNull();
    }

    [Theory]
    [InlineData("gin", "gin_trgm_ops")]
    [InlineData("gist", "gist_trgm_ops(siglen=32)")]
    public void A_trigram_key_serves_a_prefix_and_a_pattern_and_not_equality(string method, string opclass)
    {
        JsonIndexCandidate index = Index(NameKey, method, tail: " " + opclass);

        Judge(index, JsonIndexUse.Prefix).Serving.Should().NotBeNull();
        Judge(index, JsonIndexUse.Pattern).Serving.Should().NotBeNull();
        Judge(index, JsonIndexUse.UnknownPattern).Serving.Should().NotBeNull();
        Judge(index, JsonIndexUse.Equality).Serving.Should().BeNull();
        Judge(index, JsonIndexUse.Containment).Serving.Should().BeNull();
    }

    [Fact]
    public void A_trigram_index_on_another_expression_of_the_member_serves_nothing()
    {
        JsonIndexCandidate onPath = Index("((data #>> '{Name}'::text[]))", "gin", tail: " gin_trgm_ops");

        Judge(onPath, JsonIndexUse.Pattern).Serving.Should().BeNull();
        Judge(onPath, JsonIndexUse.Pattern, operand: JsonIndexExpression.Normalize("(d.data #>> '{Name}')")).Serving.Should().NotBeNull();
    }

    [Fact]
    public void A_hash_index_serves_equality_only()
    {
        JsonIndexCandidate index = Index(NameKey, "hash");

        Judge(index, JsonIndexUse.Equality).Serving.Should().NotBeNull();
        Judge(index, JsonIndexUse.Range).Serving.Should().BeNull();
        Judge(index, JsonIndexUse.Prefix).Serving.Should().BeNull();
    }

    [Fact]
    public void jsonb_path_ops_serves_containment_and_not_key_existence()
    {
        string children = JsonIndexExpression.Normalize("(data -> 'Children')");
        JsonIndexCandidate pathOps = Index("data", "gin", tail: " jsonb_path_ops");
        JsonIndexCandidate plain = Index("data", "gin");
        JsonIndexCandidate member = Index("((data -> 'Children'::text))", "gin", tail: " jsonb_path_ops");

        Judge(pathOps, JsonIndexUse.Containment, operand: "data").Serving.Should().NotBeNull();
        Judge(pathOps, JsonIndexUse.KeyExists, operand: "data").Serving.Should().BeNull();
        Judge(plain, JsonIndexUse.Containment, operand: "data").Serving.Should().NotBeNull();
        Judge(plain, JsonIndexUse.KeyExists, operand: "data").Serving.Should().NotBeNull("the default jsonb_ops class serves ?");
        Judge(pathOps, JsonIndexUse.Equality, operand: "data").Serving.Should().BeNull();
        Judge(member, JsonIndexUse.Containment, operand: children).Serving.Should().NotBeNull();
        Judge(member, JsonIndexUse.Containment, operand: "data").Serving.Should().BeNull("a member's GIN index is not one on data");
        Judge(Index("data", "gin", tail: " jsonb_path_ops"), JsonIndexUse.Containment, operand: children).Serving.Should().BeNull();
    }

    [Fact]
    public void No_index_serves_a_not_equal_or_a_negated_test()
    {
        foreach (JsonIndexUse use in new[] { JsonIndexUse.NotEqual, JsonIndexUse.Negated })
        {
            Judge(Index(NameKey), use).Serving.Should().BeNull();
            Judge(Index(NameKey, tail: " text_pattern_ops"), use).Serving.Should().BeNull();
            Judge(Index(NameKey, "gin", tail: " gin_trgm_ops"), use).Serving.Should().BeNull();
        }
    }

    [Fact]
    public void A_leading_tenant_id_is_skipped_only_for_a_statement_that_tests_it()
    {
        JsonIndexCandidate index = Index("tenant_id, " + NameKey);

        Judge(index, JsonIndexUse.Equality, testsTenantId: true).Serving.Should().NotBeNull();
        Judge(index, JsonIndexUse.Equality, testsTenantId: false).Serving.Should().BeNull();
        Judge(Index("tenant_id, " + NameKey, tail: " text_pattern_ops"), JsonIndexUse.Prefix, testsTenantId: true).Serving.Should().NotBeNull("the operator class is the second key's");
        Judge(Index("tenant_id, " + NameKey, tail: " text_pattern_ops"), JsonIndexUse.Prefix, testsTenantId: false).Serving.Should().BeNull();
    }

    [Fact]
    public void A_partial_index_is_partial_only_without_the_conditions_and_serving_with_them()
    {
        JsonIndexCandidate index = Index(NameKey, predicate: "(mt_deleted = false)");

        JsonServing without = Judge(index, JsonIndexUse.Equality, conditions: "((d.data ->> 'Name'::text) = $1)");

        without.Serving.Should().BeNull();
        without.PartialOnly.Should().Be(index);

        JsonServing with = Judge(index, JsonIndexUse.Equality, conditions: "((NOT d.mt_deleted) AND ((d.data ->> 'Name'::text) = $1))");

        with.Serving.Should().Be(index);
        with.PartialOnly.Should().BeNull();
        Judge(index, JsonIndexUse.Equality).PartialOnly.Should().Be(index, "no conditions known");
    }

    [Fact]
    public void The_first_serving_index_wins_and_an_empty_operand_is_never_served()
    {
        JsonIndexCandidate first = new("a", "CREATE INDEX a ON t USING btree (" + NameKey + ")", null);
        JsonIndexCandidate second = new("b", "CREATE INDEX b ON t USING btree (" + NameKey + ")", null);

        JsonIndexServing.Judge([first, second], Name, JsonIndexUse.Equality, false, null).Serving.Should().Be(first);
        JsonIndexServing.Judge([first], string.Empty, JsonIndexUse.Equality, false, null).Serving.Should().BeNull();
        JsonIndexServing.Judge([new JsonIndexCandidate("c", "nothing", null)], Name, JsonIndexUse.Equality, false, null).Serving.Should().BeNull();
    }
}
