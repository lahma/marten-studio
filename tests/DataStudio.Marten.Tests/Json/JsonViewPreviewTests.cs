using System.Globalization;
using Bunit;
using DataStudio.Components.Json;

namespace DataStudio.Marten.Tests.Json;

/// <summary>
/// UX3-JSON-PREVIEW: a collapsed container row draws the start of its members in place of <c>{…}</c>, aria-hidden, with its count.
/// </summary>
public class JsonViewPreviewTests
{
    private const string Sample = """
        {
          "id": "9f8b1a7e",
          "status": "shipped",
          "address": { "street": "1 Analytical Way", "city": "Helsinki" },
          "items": [ { "sku": "A-1" } ],
          "empty": {},
          "none": []
        }
        """;

    private static string TreeText(IRenderedComponent<JsonView> view) => view.Find("[role=tree]").TextContent;

    [Fact]
    public void A_collapsed_container_row_has_a_hidden_preview_and_its_count()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample).Add(c => c.AutoExpandDepth, 1));

        var address = view.FindAll("[role=treeitem]").First(r => r.GetAttribute("data-node-id") != "0" && r.TextContent.Contains("address"));
        var preview = address.QuerySelector(".ms-json-summary > .ms-json-peek")!;

        preview.GetAttribute("aria-hidden").Should().Be("true");
        preview.PeekText().Should().Be("""{ street: "1 Analytical Way", city: "Helsinki" }""");
        address.QuerySelector(".ms-json-summary > .ms-json-count")!.TextContent.Trim().Should().Be("2 properties");
        address.GetAttribute("aria-expanded").Should().Be("false");
        address.TextContent.Should().NotContain("{…}");
    }

    [Fact]
    public void An_expanded_container_has_the_brace_and_no_preview()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample));

        var root = view.FindAll("[role=treeitem]")[0];
        root.QuerySelector(".ms-json-peek").Should().BeNull();
        root.QuerySelector(".ms-json-brace")!.TextContent.Should().Be("{");
    }

    [Fact]
    public void Collapsing_a_container_again_shows_its_preview_again()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample).Add(c => c.AutoExpandDepth, 1));
        view.FindAll(".ms-json-peek").Count.Should().BeGreaterThan(0);

        Toggle(view, "address");
        view.FindAll("[role=treeitem]").First(r => r.TextContent.Contains("address")).QuerySelector(".ms-json-peek").Should().BeNull();
        TreeText(view).Should().Contain("Helsinki");

        Toggle(view, "address");
        var again = view.FindAll("[role=treeitem]").First(r => r.TextContent.Contains("address")).QuerySelector(".ms-json-peek")!;
        again.PeekText().Should().Contain("city: \"Helsinki\"");
    }

    [Fact]
    public void An_empty_container_keeps_its_braces_and_draws_no_preview()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample).Add(c => c.AutoExpandDepth, 1));

        var empty = view.FindAll("[role=treeitem]").First(r => r.TextContent.Contains("empty"));
        empty.QuerySelector(".ms-json-peek").Should().BeNull();
        empty.QuerySelector(".ms-json-brace")!.TextContent.Should().Be("{…}");
        empty.QuerySelector(".ms-json-count")!.TextContent.Trim().Should().Be("0 properties");
    }

    [Fact]
    public void A_number_array_keeps_its_number_preview_and_gets_no_member_preview()
    {
        var numbers = string.Join(",", Enumerable.Range(0, 130).Select(i => (i + 0.5).ToString(CultureInfo.InvariantCulture)));
        using var context = new JsonTestContext();

        var view = context.Render<JsonView>(p => p.Add(c => c.Json, $$"""{"embedding":[{{numbers}}]}""").Add(c => c.AutoExpandDepth, 1));

        view.FindAll(".ms-json-numbers-preview").Should().ContainSingle().Which.TextContent.Should().Be("[0.5, 1.5, 2.5, …]");
        view.FindAll(".ms-json-peek").Should().BeEmpty();
    }

    [Fact]
    public void The_badge_of_a_search_still_shows_on_a_collapsed_container_beside_its_preview()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample).Add(c => c.SearchDebounceMilliseconds, 0));

        view.Find(".ms-json-search-input").Input("A-1");
        view.WaitForAssertion(() => view.FindAll("mark.ms-json-hit").Should().NotBeEmpty());

        Toggle(view, "items");

        var items = view.FindAll("[role=treeitem]").First(r => r.TextContent.Contains("items"));
        items.QuerySelector(".ms-json-badge")!.TextContent.Should().Be("1");
        items.QuerySelector(".ms-json-peek")!.PeekText().Should().Be("[ {…} ]");
        items.QuerySelector("mark").Should().BeNull("the preview is not highlighted");
    }

    [Fact]
    public void The_preview_holds_no_text_the_expanded_tree_would_not_hold()
    {
        var longValue = new string('v', 200);
        var json = "{\"long\":\"" + longValue + "\",\"inner\":{\"deep\":\"hidden\"}}";
        using var context = new JsonTestContext();

        var view = context.Render<JsonView>(p => p.Add(c => c.Json, json).Add(c => c.AutoExpandDepth, 0).Add(c => c.LongString, 40));

        // A string is cut in the preview (36) and in the tree (the long-string limit); neither holds the whole of it, and a nested level is not opened.
        var preview = view.Find(".ms-json-peek").PeekText();
        preview.Should().NotContain(longValue).And.NotContain("hidden").And.Contain(new string('v', 36) + "…");

        Toggle(view, "$");
        TreeText(view).Should().NotContain(longValue, "the long string is cut in the tree as well");

        // The inner container is collapsed in the expanded tree, and its own preview is the one level of it the tree would show on expanding.
        view.FindAll(".ms-json-peek").Should().ContainSingle().Which.PeekText().Should().Be("""{ deep: "hidden" }""");
    }

    [Fact]
    public void A_viewer_with_depth_zero_draws_one_collapsed_row_with_the_documents_preview()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample).Add(c => c.AutoExpandDepth, 0));

        view.FindAll("[role=treeitem]").Should().ContainSingle();
        view.Find(".ms-json-peek").PeekText().Should().StartWith("""{ id: "9f8b1a7e", status: "shipped", address: {…}""");
        view.Find(".ms-json-count").TextContent.Trim().Should().Be("6 properties");
    }

    /// <summary>
    /// The Documents list draws a whole viewer with <c>Class="ms-json-preview"</c> (<c>DocumentPreviewRow</c>), a class of its own that caps the viewer's height. The
    /// peek of a collapsed container is a different class, so the two never meet on one element.
    /// </summary>
    [Fact]
    public void A_viewer_given_the_class_ms_json_preview_keeps_it_on_its_root_alone_and_draws_its_peeks_with_the_peek_class()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonView>(p => p
            .Add(c => c.Json, Sample)
            .Add(c => c.AutoExpandDepth, 1)
            .Add(c => c.Class, "ms-json-preview"));

        view.Find(".ms-json").ClassList.Should().Contain("ms-json-preview");
        view.FindAll(".ms-json-preview").Should().ContainSingle("only the viewer's root carries the document list's class");
        view.FindAll(".ms-json-peek").Should().NotBeEmpty();
        view.FindAll(".ms-json-peek").Should().OnlyContain(static e => !e.ClassList.Contains("ms-json-preview"));
    }

    /// <summary>The row marks what it draws, so the stylesheet needs no :has() over a tree of rows.</summary>
    [Fact]
    public void A_row_that_draws_a_peek_marks_its_value_summary_count_and_badge_and_no_other_row_does()
    {
        using var context = new JsonTestContext();

        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample).Add(c => c.AutoExpandDepth, 1).Add(c => c.SearchDebounceMilliseconds, 0));
        view.Find(".ms-json-search-input").Input("A-1");
        view.WaitForAssertion(() => view.FindAll("mark.ms-json-hit").Should().NotBeEmpty());
        Toggle(view, "items");

        var rows = view.FindAll("[role=treeitem]");
        var peeking = rows.Where(static r => r.QuerySelector(".ms-json-peek") is not null).ToList();
        peeking.Should().NotBeEmpty();
        foreach (var row in peeking)
        {
            row.QuerySelector(".ms-json-value")!.ClassList.Should().Contain("ms-json-value-peek");
            row.QuerySelector(".ms-json-summary")!.ClassList.Should().Contain("ms-json-summary-peek");
            row.QuerySelector(".ms-json-summary > .ms-json-count")!.ClassList.Should().Contain("ms-json-count-peek");
        }

        rows.First(r => r.TextContent.Contains("items")).QuerySelector(".ms-json-badge")!.ClassList.Should().Contain("ms-json-badge-peek");

        foreach (var row in rows.Except(peeking))
        {
            row.QuerySelector(".ms-json-value-peek, .ms-json-summary-peek, .ms-json-count-peek, .ms-json-badge-peek").Should().BeNull();
        }
    }

    [Fact]
    public void A_click_on_the_summary_of_a_collapsed_container_opens_it_and_focuses_the_row()
    {
        using var context = new JsonTestContext();
        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample).Add(c => c.AutoExpandDepth, 0));
        view.FindAll("[role=treeitem]").Should().ContainSingle();

        view.Find(".ms-json-peek").Click();

        view.FindAll("[role=treeitem]").Count.Should().BeGreaterThan(1, "the root opened");
        var root = view.FindAll("[role=treeitem]")[0];
        root.GetAttribute("aria-expanded").Should().Be("true");
        root.ClassList.Should().Contain("ms-json-row-focused");
        root.GetAttribute("tabindex").Should().Be("0");

        // And the count is part of the summary too.
        view.FindAll("[role=treeitem]").First(r => r.TextContent.Contains("address")).QuerySelector(".ms-json-summary .ms-json-count")!.Click();
        view.FindAll("[role=treeitem]").First(r => r.TextContent.Contains("address")).GetAttribute("aria-expanded").Should().Be("true");
    }

    [Fact]
    public void A_click_that_ends_a_text_selection_does_not_open_the_row()
    {
        using var context = new JsonTestContext();
        context.JSInterop.Setup<bool>("martenStudio.json.hasSelection").SetResult(true);
        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample).Add(c => c.AutoExpandDepth, 0));

        view.Find(".ms-json-peek").Click();

        view.FindAll("[role=treeitem]").Should().ContainSingle("a drag that selects text is a copy, not a click");
        view.FindAll("[role=treeitem]")[0].GetAttribute("aria-expanded").Should().Be("false");
    }

    [Fact]
    public void A_click_on_an_expanded_containers_brace_or_on_a_scalar_does_not_toggle()
    {
        using var context = new JsonTestContext();
        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample).Add(c => c.AutoExpandDepth, 1));
        var before = view.FindAll("[role=treeitem]").Count;

        view.FindAll("[role=treeitem]")[0].QuerySelector(".ms-json-brace")!.Click();
        view.FindAll("[role=treeitem]").First(r => r.TextContent.Contains("status")).QuerySelector(".ms-json-value")!.Click();

        view.FindAll("[role=treeitem]").Count.Should().Be(before);
        view.FindAll("[role=treeitem]")[0].GetAttribute("aria-expanded").Should().Be("true");
    }

    [Fact]
    public void A_collapsed_container_with_children_shows_a_pointer_class_and_an_empty_one_does_not()
    {
        using var context = new JsonTestContext();
        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample).Add(c => c.AutoExpandDepth, 1));

        view.FindAll("[role=treeitem]").First(r => r.TextContent.Contains("address")).QuerySelector(".ms-json-summary")!.ClassList.Should().Contain("ms-json-summary-click");
        view.FindAll("[role=treeitem]").First(r => r.TextContent.Contains("empty")).QuerySelector(".ms-json-summary")!.ClassList.Should().NotContain("ms-json-summary-click");
    }

    [Fact]
    public void The_root_label_has_a_gap_class_so_it_reads_dollar_space_brace()
    {
        using var context = new JsonTestContext();
        var view = context.Render<JsonView>(p => p.Add(c => c.Json, Sample));

        view.Find(".ms-json-root").ClassList.Should().Contain("ms-json-root-gap");
    }

    [Fact]
    public void PeekOmit_leaves_a_member_out_of_the_roots_preview_and_the_count_stays_whole()
    {
        using var context = new JsonTestContext();
        var view = context.Render<JsonView>(p => p
            .Add(c => c.Json, Sample)
            .Add(c => c.AutoExpandDepth, 0)
            .Add(c => c.PeekOmit, (name, text) => text == "9f8b1a7e"));

        var peek = view.Find(".ms-json-peek").PeekText();
        peek.Should().StartWith("""{ status: "shipped", address: {…}""").And.NotContain("9f8b1a7e").And.NotContain("id:");
        view.Find(".ms-json-count").TextContent.Trim().Should().Be("6 properties", "the count still counts every member");

        // The open tree still shows it, and a nested container's preview is not filtered.
        view.Find(".ms-json-peek").Click();
        TreeText(view).Should().Contain("9f8b1a7e");
    }

    [Fact]
    public void PeekOmit_decides_on_the_value_and_not_on_the_name()
    {
        using var context = new JsonTestContext();
        var view = context.Render<JsonView>(p => p
            .Add(c => c.Json, """{"Key":"abc","Other":"x","N":42}""")
            .Add(c => c.AutoExpandDepth, 0)
            .Add(c => c.PeekOmit, (name, text) => text == "42" || text == "abc"));

        view.Find(".ms-json-peek").PeekText().Should().Be("""{ Other: "x" }""");
    }

    private static void Toggle(IRenderedComponent<JsonView> view, string label)
    {
        var row = label == "$"
            ? view.FindAll("[role=treeitem]")[0]
            : view.FindAll("[role=treeitem]").First(r => r.QuerySelector(".ms-json-key-text")?.TextContent == label);
        row.QuerySelector(".ms-json-toggle")!.Click();
    }
}
