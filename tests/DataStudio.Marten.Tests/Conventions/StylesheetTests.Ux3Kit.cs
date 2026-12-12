namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-KIT: the shared page parts' section (D55). Markup tests see none of it, and a rule that went missing or left its media query
/// is quiet: a workbench that never fills the window, an About that is never hidden.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3KitHeader = "UX3-KIT: the shared page parts (D55)";

    /// <summary>The section's rules, comments removed, read out of the file by its header (D26).</summary>
    private static string Ux3KitSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3KitHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    [Fact]
    public void The_UX3_KIT_section_is_appended_after_V2_C()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3KitHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("V2-C: the shell's front page", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3KitHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3KitSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        System.Text.RegularExpressions.Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }

    [Fact]
    public void A_closed_About_is_not_displayed_whatever_else_says()
    {
        Declaration(".ms-about[hidden]", "display", Ux3KitSection()).Should().Be("none");
    }

    [Fact]
    public void The_bars_tools_zone_shrinks_and_wraps_so_its_last_control_is_never_cut_off()
    {
        string section = Ux3KitSection();

        Declaration(".ms-workbench-tools", "flex", section).Should().Be("0 1 auto");
        Declaration(".ms-workbench-tools", "flex-wrap", section).Should().Be("wrap");
        Declaration(".ms-workbench-tools", "min-width", section).Should().Be("0");
        Declaration(".ms-workbench-tools", "justify-content", section).Should().Be("flex-end");
        Declaration(".ms-workbench-tools", "margin-left", section).Should().Be("auto");
    }

    [Fact]
    public void The_workbench_fills_the_window_only_from_1024_px()
    {
        string section = Ux3KitSection();
        string media = MediaBlock("min-width: 1024px", ".ms-workbench-result");

        media.Should().Contain("max-height: max(16rem, calc(100dvh - var(--ms-workbench-top, 20rem) - var(--ms-workbench-below, var(--ms-space-lg))))", "the cap is read on the scroll region, whose own top and whose room below the script measures");
        section.Should().NotContain("--ms-workbench-fill");
        media.Should().Contain("position: sticky");
        media.Should().Contain(".ms-workbench-result > .ms-table-scroll > .ms-table").And.Contain(".ms-workbench-scroll > .ms-table");
        media.Should().NotContain(".ms-workbench-scroll .ms-table", "a nested table of the plan view is not the region's own table");
        media.Should().NotContain(".ms-workbench-result .ms-table thead", "only the regions that really scroll are scoped");
        media.Should().Contain("border-radius: var(--ms-radius-lg)", "the scrolling box clips its own rounded corners");
        media.Should().Contain("position: relative", "the region contains what is positioned inside it, so a hidden live text cannot make the document scroll");

        string outside = section.Replace(media, string.Empty, StringComparison.Ordinal);
        outside.Should().NotContain("max-height", "below 1024 px the page flows as it always has");
        outside.Should().NotContain("position: sticky");
    }
}
