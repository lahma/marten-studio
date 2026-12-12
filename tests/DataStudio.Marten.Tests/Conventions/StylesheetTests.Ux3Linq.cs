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

    /// <summary>The ordering stands on the filter row and takes the rest of it, never less than 16rem.</summary>
    [Fact]
    public void The_order_by_input_takes_the_rest_of_the_filter_row_and_never_less_than_sixteen_rem()
    {
        string section = Ux3LinqSection();

        Declaration(".ms-query-linq-orderby", "flex", section).Should().Be("1 1 16rem");
        Declaration(".ms-query-linq-orderby", "min-width", section).Should().Be("16rem");
        Declaration(".ms-query-linq-orderby", "max-width", section).Should().Be("none");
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
}
