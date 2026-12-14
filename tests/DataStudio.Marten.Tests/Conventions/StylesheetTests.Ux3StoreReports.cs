using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-STORE-REPORTS: the section of the Configuration, Schema, Dead letters and Event flow pages (D55), appended last (D26).
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3StoreReportsHeader = "UX3-STORE-REPORTS: Configuration, Schema, Dead letters and Event flow are lists and reports (D55)";

    private static string Ux3StoreReportsSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3StoreReportsHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3StoreReports()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3StoreReportsHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_STORE_REPORTS_section_is_appended_once_after_UX3_DETAIL_STORE()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3StoreReportsHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== UX3-DETAIL-STORE:", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3StoreReportsHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_store_reports_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3StoreReportsSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
        section.Should().NotContain(":has(");
    }

    [Fact]
    public void No_class_the_store_reports_section_declares_is_declared_anywhere_earlier_in_the_file()
    {
        string section = Ux3StoreReportsSection();
        string earlier = BeforeUx3StoreReports();

        var classes = Regex.Matches(section, @"\.(?<name>ms-[A-Za-z0-9_-]+)", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Select(static m => m.Groups["name"].Value)
            .Distinct()
            .ToList();
        classes.Should().NotBeEmpty();

        foreach (string name in classes)
        {
            Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Should().BeFalse($"'.{name}' is declared before this section; the section would change it everywhere it is used");
        }
    }

    [Fact]
    public void The_apply_row_wraps_so_the_caution_and_the_refusal_fit_a_phone()
    {
        string section = Ux3StoreReportsSection();

        Declaration(".ms-schema-apply-row", "display", section).Should().Be("flex");
        Declaration(".ms-schema-apply-row", "flex-wrap", section).Should().Be("wrap");
    }

    [Fact]
    public void The_parking_notice_is_cut_to_one_line_while_closed_and_whole_once_open()
    {
        string section = Ux3StoreReportsSection();

        Declaration(".ms-dl-parked-text", "white-space", section).Should().Be("nowrap");
        Declaration(".ms-dl-parked-text", "text-overflow", section).Should().Be("ellipsis");
        Declaration(".ms-dl-parked-details[open] > summary .ms-dl-parked-text", "white-space", section).Should().Be("normal");
    }

    /// <summary>No negative margin: the quiet page's budget is met by what a bar gives back, never by pulling a block over the one above it.</summary>
    [Fact]
    public void The_section_pulls_no_block_over_its_neighbour()
    {
        Ux3StoreReportsSection().Should().NotContain("calc(-1");
    }

    [Fact]
    public void A_heading_row_aligns_the_hint_to_the_headings_baseline()
    {
        Declaration(".ms-heading-row", "align-items", Ux3StoreReportsSection()).Should().Be("baseline");
    }

    /// <summary>
    /// The earlier rule that gives a group heading no space above it as the first child of its box matches a heading that is the first child of its row, so the row of a group heading
    /// takes the heading's space and the heading none.
    /// </summary>
    [Fact]
    public void A_group_heading_row_has_the_space_above_that_a_group_heading_has()
    {
        string section = Ux3StoreReportsSection();

        Declaration(".ms-heading-row-group", "margin", section).Should().Be("var(--ms-space-md) 0 var(--ms-space-xs)");
        Declaration(".ms-heading-row-group > *", "margin", section).Should().Be("0");
    }

    /// <summary>The disclosure marker of the parking notice is drawn with an empty alternative text, so a screen reader does not read the glyph.</summary>
    [Fact]
    public void The_parking_notice_markers_have_an_empty_alternative_text()
    {
        string section = Ux3StoreReportsSection();

        Declaration(".ms-dl-parked-details > summary::before", "content", section).Should().Be("\"\\25B8\" / \"\"");
        Declaration(".ms-dl-parked-details[open] > summary::before", "content", section).Should().Be("\"\\25BE\" / \"\"");
    }

    [Fact]
    public void A_heading_row_puts_the_heading_and_its_hint_side_by_side()
    {
        string section = Ux3StoreReportsSection();

        Declaration(".ms-heading-row", "display", section).Should().Be("flex");
    }

    [Fact]
    public void The_dead_letters_bars_give_back_the_margins_that_pushed_the_table_down()
    {
        string section = Ux3StoreReportsSection();

        Declaration(".ms-dl-views-snug", "margin-top", section).Should().Be("0");
        Declaration(".ms-dl-views-snug", "margin-bottom", section).Should().Be("0");
        Declaration(".ms-dl-filters-snug", "margin-bottom", section).Should().Be("0");
        Declaration(".ms-dl-filters-snug", "padding-block", section).Should().Be("var(--ms-space-xs)");
    }
}
