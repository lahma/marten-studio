using DataStudio.Services.Json;

namespace DataStudio.Marten.Tests.Json;

/// <summary>
/// UX3-JSON-PREVIEW: the one-line preview a collapsed container shows - its first members, one level deep, within a budget,
/// built from the model and reading no more children than it prints.
/// </summary>
public class JsonPreviewTests
{
    private static string? Preview(string json, int nodeId = 0) => JsonPreview.Build(JsonModelBuilder.Build(json), nodeId);

    [Fact]
    public void An_object_shows_its_members_with_unquoted_keys_and_quoted_strings()
    {
        Preview("""{"id":"3f2a","status":"shipped","total":129.5,"paid":true,"note":null}""")
            .Should().Be("""{ id: "3f2a", status: "shipped", total: 129.5, paid: true, note: null }""");
    }

    [Fact]
    public void An_array_shows_its_elements_in_order()
    {
        Preview("""["a","b",3,{"x":1},[1]]""").Should().Be("""[ "a", "b", 3, {…}, […] ]""");
    }

    [Fact]
    public void A_nested_container_is_one_level_only_and_never_opened()
    {
        Preview("""{"customer":{"name":"Ada","address":{"city":"Helsinki"}},"lines":[{"sku":"A-1"}]}""")
            .Should().Be("{ customer: {…}, lines: […] }")
            .And.NotContain("Ada").And.NotContain("Helsinki").And.NotContain("A-1");
    }

    [Fact]
    public void An_empty_nested_container_is_its_empty_form()
    {
        Preview("""{"a":{},"b":[]}""").Should().Be("{ a: {}, b: [] }");
    }

    [Fact]
    public void An_empty_container_is_empty_braces()
    {
        Preview("{}").Should().Be("{}");
        Preview("[]").Should().Be("[]");
    }

    [Fact]
    public void A_scalar_has_no_preview()
    {
        var model = JsonModelBuilder.Build("""{"a":1}""");

        JsonPreview.Build(model, 1).Should().BeNull();
        JsonPreview.Build(model, 99).Should().BeNull();
        JsonPreview.Build(JsonModel.Empty, 0).Should().BeNull();
    }

    [Fact]
    public void A_string_is_cut_at_32_characters_with_an_ellipsis()
    {
        var thirtyTwo = new string('x', 32);

        Preview($$"""{"s":"{{thirtyTwo}}"}""").Should().Be($$"""{ s: "{{thirtyTwo}}" }""", "exactly at the limit is whole");
        Preview($$"""{"s":"{{thirtyTwo}}y"}""").Should().Be($$"""{ s: "{{thirtyTwo}}…" }""");
    }

    [Fact]
    public void A_cut_never_splits_a_surrogate_pair()
    {
        // 31 letters then a 2-char emoji: the cut at 32 falls inside the pair.
        var text = new string('x', 31) + "\U0001F600" + "tail";

        var preview = Preview($$"""{"s":"{{text}}"}""")!;

        preview.Should().Contain(new string('x', 31) + "…");
        preview.Should().NotContain("\U0001F600");
    }

    [Fact]
    public void The_budget_ends_the_preview_with_an_ellipsis_and_the_closing_brace()
    {
        var members = string.Join(",", Enumerable.Range(0, 40).Select(i => $"\"member{i}\":\"value number {i}\""));

        var preview = Preview("{" + members + "}")!;

        preview.Should().StartWith("{ member0: ").And.EndWith(", … }");
        preview.Should().NotContain("member39");

        // The last member read is the one that crossed the budget, so the text is only a little over it.
        preview.Length.Should().BeLessThan(JsonPreview.Budget + 64);
    }

    [Fact]
    public void An_array_that_overruns_the_budget_ends_in_a_square_bracket()
    {
        var items = string.Join(",", Enumerable.Range(0, 200).Select(i => "\"element " + i + "\""));

        Preview("[" + items + "]").Should().StartWith("""[ "element 0", """).And.EndWith(", … ]");
    }

    [Fact]
    public void A_preview_that_fits_has_no_ellipsis_at_the_end()
    {
        Preview("""{"a":1,"b":2}""").Should().Be("{ a: 1, b: 2 }");
    }

    [Fact]
    public void A_huge_array_reads_only_the_children_it_prints()
    {
        var model = JsonModelBuilder.Build("[" + string.Join(",", Enumerable.Range(0, 10_000).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))) + "]");
        model.HasNodes.Should().BeTrue("a ten-thousand-element array is a tree, not raw text");

        var preview = JsonPreview.Build(model, 0, out var read)!;

        read.Should().BeLessThan(80, "the budget is 160 characters, not ten thousand items");
        read.Should().BeGreaterThan(10);
        preview.Should().EndWith(", … ]");
    }

    [Fact]
    public void One_enormous_key_cannot_spend_the_budget_in_a_single_member()
    {
        var key = new string('k', 5_000);

        var preview = Preview($$"""{"{{key}}":1,"b":2}""")!;

        preview.Length.Should().BeLessThan(JsonPreview.Budget + 64);
    }

    [Fact]
    public void A_collapsed_number_array_keeps_its_own_preview_in_the_viewer()
    {
        // The builder does not know about number arrays: it is the viewer that declines to ask for one (JsonViewPreviewTests).
        Preview("[0.5,0.25,0.125]").Should().Be("[ 0.5, 0.25, 0.125 ]");
    }
}
