using DataStudio.Services.Json;

namespace DataStudio.Marten.Tests.Json;

/// <summary>P402-J: SQLite's JSON path syntax and the two expressions that read it, built over a segment list and nothing else.</summary>
public class SqliteJsonPathsTests
{
    private static JsonPathSegment[] Keys(params string[] keys) => [.. keys.Select(JsonPathSegment.ForKey)];

    [Fact]
    public void The_root_is_a_dollar_and_a_bare_name_is_written_bare()
    {
        SqliteJsonPaths.ToPath([]).Should().Be("$");
        SqliteJsonPaths.ToPath(Keys("address", "city")).Should().Be("$.address.city");
        SqliteJsonPaths.ToPath(Keys("_id", "a1")).Should().Be("$._id.a1");
    }

    [Fact]
    public void An_index_is_a_bracket_and_a_name_after_it_is_a_dot_again()
    {
        SqliteJsonPaths.ToPath([JsonPathSegment.ForKey("items"), JsonPathSegment.ForIndex(0), JsonPathSegment.ForKey("sku")]).Should().Be("$.items[0].sku");
        SqliteJsonPaths.ToPath([JsonPathSegment.ForIndex(3), JsonPathSegment.ForIndex(12)]).Should().Be("$[3][12]");
    }

    [Theory]
    [InlineData("first name", "$.\"first name\"")]
    [InlineData("a.b", "$.\"a.b\"")]
    [InlineData("a[0]", "$.\"a[0]\"")]
    [InlineData("first-name", "$.\"first-name\"")]
    [InlineData("1st", "$.\"1st\"")]
    [InlineData("straße", "$.\"straße\"")]
    [InlineData("日本語", "$.\"日本語\"")]
    [InlineData("it's", "$.\"it's\"")]
    public void A_name_that_is_not_simple_is_quoted_whole(string key, string expected) =>
        SqliteJsonPaths.ToPath(Keys(key)).Should().Be(expected);

    [Theory]
    [InlineData("")]
    [InlineData("say \"hi\"")]
    [InlineData("a\\b")]
    [InlineData("tab\there")]
    [InlineData("line\nbreak")]
    [InlineData("nul\0here")]
    [InlineData("rlo\u202Etxt")]
    [InlineData("zero\u200Bwidth")]
    public void A_name_SQLite_cannot_be_made_to_read_as_itself_has_no_path(string key)
    {
        SqliteJsonPaths.ToPath(Keys(key)).Should().BeNull();
        SqliteJsonPaths.ToPath(Keys("ok", key, "ok")).Should().BeNull("one bad step on the way takes the whole path with it");
        SqliteJsonPaths.ToExtractExpression(Keys(key)).Should().BeNull();
        SqliteJsonPaths.ToArrowExpression(Keys(key)).Should().BeNull();
    }

    [Fact]
    public void The_expressions_read_the_path_as_a_string_literal_with_a_quote_doubled()
    {
        SqliteJsonPaths.ToExtractExpression([]).Should().Be("json_extract(data, '$')");
        SqliteJsonPaths.ToArrowExpression([]).Should().Be("data ->> '$'");
        SqliteJsonPaths.ToExtractExpression(Keys("address", "city")).Should().Be("json_extract(data, '$.address.city')");
        SqliteJsonPaths.ToArrowExpression(Keys("address", "city")).Should().Be("data ->> '$.address.city'");
        SqliteJsonPaths.ToExtractExpression(Keys("it's", "a b")).Should().Be("json_extract(data, '$.\"it''s\".\"a b\"')");
        SqliteJsonPaths.ToArrowExpression(Keys("a.b"), "payload").Should().Be("payload ->> '$.\"a.b\"'");
    }

    [Fact]
    public void A_path_with_indexes_and_odd_names_reads_back_in_order()
    {
        JsonPathSegment[] path = [JsonPathSegment.ForKey("odd key"), JsonPathSegment.ForIndex(0), JsonPathSegment.ForKey("café"), JsonPathSegment.ForKey("plain")];

        SqliteJsonPaths.ToPath(path).Should().Be("$.\"odd key\"[0].\"café\".plain");
    }
}
