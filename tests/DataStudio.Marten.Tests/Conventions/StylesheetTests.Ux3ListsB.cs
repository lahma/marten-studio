using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>UX3-LISTS-B: the Activity page's filter row (D55), appended last (D26).</summary>
public partial class StylesheetTests
{
    private const string Ux3ListsBHeader = "UX3-LISTS-B: the Activity page's filter row (D55)";

    private static string Ux3ListsBSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3ListsBHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3ListsB()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3ListsBHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_LISTS_B_section_is_appended_once_after_UX3_PARTS()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3ListsBHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3PartsHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3ListsBHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_lists_b_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3ListsBSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
        section.Should().NotContain(":has(");
    }

    [Fact]
    public void No_class_the_lists_b_section_declares_is_declared_anywhere_earlier_in_the_file()
    {
        string section = Ux3ListsBSection();
        string earlier = BeforeUx3ListsB();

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
    public void The_activity_filter_row_wraps_with_a_gap_and_adds_no_margin_of_its_own()
    {
        string section = Ux3ListsBSection();

        Declaration(".ms-activity-toolbar", "display", section).Should().Be("flex");
        Declaration(".ms-activity-toolbar", "flex-flow", section).Should().Be("row wrap");
        Rule(".ms-activity-toolbar", section).Should().NotContain("margin", "the page's own gap spaces the row");
    }
}
