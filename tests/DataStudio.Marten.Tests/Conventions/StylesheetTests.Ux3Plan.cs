namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-PLAN-VIEW: the plan view's facts row (D55), inside the UX3-PLAN section. Markup tests see none of it: a strip that is still a card of
/// columns would put the first node a screen lower and every markup test would still pass.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3PlanHeader = "UX3-PLAN: the Plan page as a workbench (D55)";

    private static string Ux3PlanSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf("/* ===== " + Ux3PlanHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start + 10, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    [Fact]
    public void The_plan_views_statistics_are_one_wrapping_row_with_no_card()
    {
        string section = Ux3PlanSection();

        Declaration(".ms-plan-strip-wrap .ms-plan-strip", "display", section).Should().Be("flex");
        Declaration(".ms-plan-strip-wrap .ms-plan-strip", "flex-flow", section).Should().Be("row wrap");
        Declaration(".ms-plan-strip-wrap .ms-plan-strip", "border", section).Should().Be("0");
        Declaration(".ms-plan-strip-wrap .ms-plan-strip", "padding", section).Should().Be("0");
        Declaration(".ms-plan-strip-wrap .ms-plan-strip-item", "display", section).Should().Be("flex", "a fact is its label, then its value, on one line");
    }

    [Fact]
    public void The_plan_section_is_inside_UX3_PLAN_and_uses_no_literal_colour()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf(".ms-plan-strip-wrap .ms-plan-strip {", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3PlanHeader, StringComparison.Ordinal), "it is appended inside the UX3-PLAN section");
        System.Text.RegularExpressions.Regex.IsMatch(Ux3PlanSection(), "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }
}
