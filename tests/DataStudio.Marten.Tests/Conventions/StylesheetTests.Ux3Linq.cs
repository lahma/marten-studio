namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-LINQ: LINQ mode's section (D55), appended last (D26). Markup tests see none of it: a fold that is never styled, a region that leaves no
/// room for its pager, a viewer's hidden text that lengthens the page are all quiet.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3LinqHeader = "UX3-LINQ: LINQ mode as a workbench (D55)";

    private static string Ux3LinqSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3LinqHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    [Fact]
    public void The_UX3_LINQ_section_is_appended_once_after_UX3_QUERY()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3LinqHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3QueryHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3LinqHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_linq_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3LinqSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        System.Text.RegularExpressions.Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }

    /// <summary>
    /// The JSON viewer's visually hidden live text is absolutely positioned and last in its box: without a positioned ancestor it escaped a
    /// capped scroller (the database browser's row value) and lengthened the document.
    /// </summary>
    [Fact]
    public void The_json_viewer_is_its_own_containing_block()
    {
        Declaration(".ms-json", "position", Ux3LinqSection()).Should().Be("relative");
    }

    [Fact]
    public void A_long_page_title_may_shrink_and_wrap_but_still_does_not_grow()
    {
        Declaration(".ms-page-head-title > .ms-page-title", "flex", Ux3KitSection()).Should().Be("0 1 auto");
    }

    /// <summary>
    /// The pager stands under the rows' region, and the kit's cap already leaves it room: the script measures what follows a region
    /// (<c>--ms-workbench-below</c>). So this section caps nothing itself, and the browser's LINQ scenario holds that the page does not scroll.
    /// </summary>
    [Fact]
    public void The_section_caps_no_region_of_its_own()
    {
        string section = Ux3LinqSection();

        section.Should().NotContain("max-height", "the kit's rule caps a workbench's scroll region, at every width it applies");
        section.Should().NotContain(".ms-query-linq-paged", "the pager's room is measured, not subtracted by a rule");
    }

    [Fact]
    public void The_members_fold_is_a_quiet_line()
    {
        Declaration(".ms-query-linq-reference > summary", "cursor", Ux3LinqSection()).Should().Be("pointer");
    }

    /// <summary>
    /// The ordering's label and input are one group that wraps as a unit: it takes the rest of the filter row, never less than 16rem or the
    /// whole column where that is narrower (WCAG 1.4.10), and the input fills the group and may shrink inside it.
    /// </summary>
    [Fact]
    public void The_order_by_label_and_input_are_one_group_that_takes_the_rest_of_the_row_and_never_outgrows_the_column()
    {
        string section = Ux3LinqSection();

        Declaration(".ms-query-linq-order-group", "flex", section).Should().Be("1 1 16rem");
        Declaration(".ms-query-linq-order-group", "min-width", section).Should().Be("min(16rem, 100%)");
        Declaration(".ms-query-linq-order-group", "display", section).Should().Be("flex");
        Declaration(".ms-query-linq-order-group", "flex-flow", section).Should().Be("row nowrap", "the label stays on the line of its input");
        Declaration(".ms-query-linq-order-group > .ms-query-linq-orderby", "flex", section).Should().Be("1 1 auto");
        Declaration(".ms-query-linq-order-group > .ms-query-linq-orderby", "min-width", section).Should().Be("0");
        Declaration(".ms-query-linq-order-group > .ms-query-linq-orderby", "max-width", section).Should().Be("none");
        section.Should().NotContain("min-width: 16rem;", "no item of the row is a fixed 16rem wide: that is wider than the column below about 360 px");
    }

    /// <summary>D26: a rule that is dead for every user is deleted - the old stacked box of the Order by and of the advice section.</summary>
    [Fact]
    public void The_rules_of_the_old_order_by_block_and_the_advice_box_are_gone()
    {
        string css = Css.Value;

        foreach (string selector in new[] { ".ms-query-linq-order {", ".ms-query-linq-order-error {", ".ms-query-linq-order-status", ".ms-query-linq-advice {" })
        {
            css.Should().NotContain(selector, selector + " has no user since LINQ mode became a workbench");
        }
    }

    /// <summary>
    /// UX3-QUERY-CLEANUP: every label of the filter row (both modes) is paired with its control in one group that wraps as a unit, which
    /// shrinks to the column, and the type select has a floor of 220px but is never wider than the column.
    /// </summary>
    [Fact]
    public void Every_label_of_the_filter_row_is_paired_with_its_control_and_the_type_select_never_outgrows_the_column()
    {
        string section = Ux3LinqSection();

        Declaration(".ms-query-filter-group", "display", section).Should().Be("flex");
        Declaration(".ms-query-filter-group", "flex-flow", section).Should().Be("row nowrap", "the label stays on the line of its control");
        Declaration(".ms-query-filter-group", "min-width", section).Should().Be("0");
        Declaration(".ms-query-filter-group", "max-width", section).Should().Be("100%");
        Declaration(".ms-query-filter-group > .ms-form-label", "flex", section).Should().Be("none");
        Declaration(".ms-query-filter-group > .ms-select", "min-width", section).Should().Be("0", "the select shrinks to what is left of the group");
        Declaration(".ms-query-filter-group > .ms-select", "flex", section).Should().Be("0 1 auto", "a select is as wide as its longest option and shrinks to the column");
        Declaration(".ms-query-filter-group > .ms-select", "max-width", section).Should().Be("100%");

        // The type select keeps a floor of 220px only where there is room, and has no rule of its own that caps it.
        string wide = MediaBlock("min-width: 640px", ".ms-query-filter-group > .ms-query-type");
        wide.Should().Contain("min-width: 220px");
        System.Text.RegularExpressions.Regex.IsMatch(Css.Value, @"(^|\n)\.ms-query-type\s*\{", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5))
            .Should().BeFalse("the old floor and the cap of the type select are gone: a select of a group is as wide as its longest option");
    }

    /// <summary>The examples panel's titles shrink with the column: a fixed 14rem basis was wider than the column at 320 px.</summary>
    [Fact]
    public void An_example_title_may_shrink_with_the_column()
    {
        Declaration(".ms-query-example-title", "flex").Should().Be("0 1 14rem");
        Declaration(".ms-query-example-title", "min-width").Should().Be("0");
    }

    [Theory]
    [InlineData("src/DataStudio.Marten/Components/Pages/Query/Query.razor", new[] { "ms-query-type", "ms-query-page-size", "ms-query-deleted" })]
    [InlineData("src/DataStudio.Marten/Components/Pages/Query/LinqQueryPanel.razor", new[] { "ms-query-linq-type", "ms-query-linq-page-size", "ms-query-linq-archived", "ms-query-linq-deleted" })]
    public void Each_select_of_the_filter_row_stands_in_a_group_with_its_label(string file, string[] selectIds)
    {
        string markup = File.ReadAllText(RepositoryRoot.Combine(file.Split('/')));

        foreach (string id in selectIds)
        {
            System.Text.RegularExpressions.Regex.IsMatch(
                    markup,
                    "<div class=\"ms-query-filter-group\">\\s*<label class=\"ms-form-label\" for=\"" + id + "\">[^<]*</label>\\s*<select id=\"" + id + "\"",
                    System.Text.RegularExpressions.RegexOptions.None,
                    TimeSpan.FromSeconds(5))
                .Should().BeTrue($"the label and the select #{id} are one group");
        }
    }
}
