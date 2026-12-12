using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-PROJECTIONS: the Projections page's status line and its folded daemon panel (D55), appended last (D26). A section re-declares by source order,
/// so a class it declares that an earlier rule owns is changed everywhere it is used; every class here is new.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3ProjectionsHeader = "UX3-PROJECTIONS: the Projections page's status line and its folded daemon panel (D55)";

    private static string Ux3ProjectionsSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3ProjectionsHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3Projections()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3ProjectionsHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_PROJECTIONS_section_is_appended_once_after_UX3_PARTS()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3ProjectionsHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3PartsHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3ProjectionsHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_projections_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3ProjectionsSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }

    [Fact]
    public void No_class_the_projections_section_declares_is_declared_anywhere_earlier_in_the_file()
    {
        string section = Ux3ProjectionsSection();
        string earlier = BeforeUx3Projections();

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
    public void The_projections_section_holds_no_has()
    {
        Ux3ProjectionsSection().Should().NotContain(":has(");
    }

    [Fact]
    public void The_daemon_status_is_one_wrapping_line_and_the_folded_panel_is_a_section_of_the_card_not_a_frame_in_it()
    {
        string section = Ux3ProjectionsSection();

        Declaration(".ms-daemon-status", "display", section).Should().Be("flex");
        Declaration(".ms-daemon-status", "flex-flow", section).Should().Be("row wrap");
        Declaration(".ms-daemon-folded > details", "border", section).Should().Be("0", "the card is the frame");
        Declaration(".ms-daemon-folded > details", "border-top", section).Should().Contain("var(--ms-color-border)");
    }

    [Fact]
    public void The_daemon_card_rules_the_status_line_made_dead_are_gone()
    {
        string css = Css.Value;

        css.Should().NotContain(".ms-daemon-card-header", "the card's header row is the status line now");
        css.Should().NotContain(".ms-daemon-facts", "the card's key-value block is a fact line now");
    }
}
