namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-PARTS: the section of the four shared parts (D55). Markup tests see none of it: a fact line without its dot, a tile without its
/// tone or a row whose summary is cut off would pass every one of them.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3PartsHeader = "UX3-PARTS: the four shared parts of phases 2 and 3 (D55)";

    private static string Ux3PartsSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3PartsHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    [Fact]
    public void The_UX3_PARTS_section_is_appended_once_after_UX3_KIT()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3PartsHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3KitHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3PartsHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_parts_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3PartsSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        System.Text.RegularExpressions.Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }

    [Fact]
    public void Facts_are_separated_by_a_dot_nobody_reads_and_wrap_between_but_never_inside()
    {
        string section = Ux3PartsSection();

        Declaration(".ms-fact + .ms-fact::before", "content", section).Should().Be("\"·\" / \"\"", "the alternative text is empty, so it is not read aloud");
        Declaration(".ms-fact-line", "flex-flow", section).Should().Be("row wrap");
        Declaration(".ms-fact", "white-space", section).Should().Be("nowrap");
    }

    [Fact]
    public void Only_the_tone_colours_a_stat_link_and_its_focus_is_visible()
    {
        string section = Ux3PartsSection();

        Declaration(".ms-stat-link-warning", "border-left-color", section).Should().Be("var(--ms-color-warning)");
        Declaration(".ms-stat-link-warning .ms-stat-link-value", "color", section).Should().Be("var(--ms-color-warning)");
        Declaration(".ms-stat-link-danger", "border-left-color", section).Should().Be("var(--ms-color-danger)");
        Declaration(".ms-stat-link-danger .ms-stat-link-value", "color", section).Should().Be("var(--ms-color-danger)");
        Declaration(".ms-stat-link:focus-visible", "outline", section).Should().StartWith("2px solid");
        Declaration(".ms-stat-link", "text-decoration", section).Should().Be("none");
    }

    [Fact]
    public void A_finding_rows_summary_wraps_and_is_never_cut_and_its_severity_has_a_colour_each()
    {
        string section = Ux3PartsSection();

        Declaration(".ms-finding-row > summary", "flex-flow", section).Should().Be("row wrap");
        section.Should().NotContain("text-overflow", "a summary line wraps, it is never cut with an ellipsis");
        Declaration(".ms-finding-critical", "border-left-color", section).Should().Be("var(--ms-color-danger)");
        Declaration(".ms-finding-warning", "border-left-color", section).Should().Be("var(--ms-color-warning)");
        Declaration(".ms-finding-info", "border-left-color", section).Should().Be("var(--ms-color-info)");
        Declaration(".ms-finding-ok", "border-left-color", section).Should().Be("var(--ms-color-success)");
        Declaration(".ms-finding-row > summary:focus-visible", "outline", section).Should().StartWith("2px solid");
    }
}
