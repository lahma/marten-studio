namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-QUERY: the Query page's section (D55), appended last (D26). Markup tests see none of it: a rule that went missing is quiet - a Saved
/// panel that is never closed, a result that never fills the window.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3QueryHeader = "UX3-QUERY: the Query page as a workbench (D55)";

    private static string Ux3QuerySection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3QueryHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    [Fact]
    public void The_UX3_QUERY_section_is_appended_once_after_UX3_KIT()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3QueryHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3KitHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3QueryHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_query_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3QuerySection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        System.Text.RegularExpressions.Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }

    [Fact]
    public void The_closed_saved_panel_is_not_displayed_whatever_else_says()
    {
        Declaration(".ms-query-side[hidden]", "display", Ux3QuerySection()).Should().Be("none");
    }

    [Fact]
    public void The_workbenchs_result_zone_is_the_query_container_of_the_refusal_rule_and_the_result_panel_is_not_a_box_of_its_own_height()
    {
        string section = Ux3QuerySection();

        Declaration(".ms-query-workbench > .ms-workbench-result", "container", section).Should().Be("ms-query-status / inline-size");
        Declaration(".ms-query-result-panel", "max-height", section).Should().Be("none");
        Declaration(".ms-query-result-panel", "overflow", section).Should().Be("visible");
    }

    /// <summary>
    /// UX3-QUERY-CLEANUP, D26: the editor's old toolbar shape and the stats strip are gone from the markup, and so are their rules. A class
    /// is matched as a whole token, so <c>.ms-query-status-text</c> is not <c>.ms-query-stat</c>.
    /// </summary>
    [Theory]
    [InlineData("ms-query-editor-toolbar")]
    [InlineData("ms-query-editor-hint")]
    [InlineData("ms-query-kbd")]
    [InlineData("ms-query-editor-status")]
    [InlineData("ms-query-editor-ok")]
    [InlineData("ms-query-stats")]
    [InlineData("ms-query-stats-summary")]
    [InlineData("ms-query-stat")]
    [InlineData("ms-query-stat-label")]
    [InlineData("ms-query-stat-value")]
    public void A_rule_of_the_old_editor_toolbar_or_the_stats_strip_does_not_come_back(string className)
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        System.Text.RegularExpressions.Regex.IsMatch(css, @"\." + System.Text.RegularExpressions.Regex.Escape(className) + @"(?![\w-])")
            .Should().BeFalse("." + className + " has no markup that draws it");
    }
}
