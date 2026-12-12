using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-HEALTH: the Health page's section (D55), appended in cascade order (D26). A section re-declares by source order, so a class it
/// declares that an earlier rule already owns is changed by it everywhere it is used.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3HealthHeader = "UX3-HEALTH: the Health page is a report of folded rows (D55)";

    private static string Ux3HealthSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3HealthHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3Health()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3HealthHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_HEALTH_section_is_appended_once_after_UX3_PARTS()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3HealthHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3PartsHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3HealthHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_health_rows_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3HealthSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }

    /// <summary>A class this section declares is new, not one an earlier section owns: the rows themselves are styled by the shared parts' section.</summary>
    [Fact]
    public void No_class_the_health_rows_section_declares_is_declared_anywhere_earlier_in_the_file()
    {
        string section = Ux3HealthSection();
        string earlier = BeforeUx3Health();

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
    public void The_health_rows_section_holds_no_has()
    {
        Ux3HealthSection().Should().NotContain(":has(");
    }

    /// <summary>The heading round a row's title is for the heading list, not for the eye: no box, no size, no weight, no margin.</summary>
    [Fact]
    public void The_findings_heading_takes_no_box_size_weight_or_margin_of_its_own()
    {
        string section = Ux3HealthSection();

        Declaration(".ms-finding-heading", "display", section).Should().Be("contents");
        Declaration(".ms-finding-heading", "margin", section).Should().Be("0");
        Declaration(".ms-finding-heading", "font-size", section).Should().Be("inherit");
        Declaration(".ms-finding-heading", "font-weight", section).Should().Be("inherit");
    }

    [Fact]
    public void The_rows_of_an_area_sit_close_in_a_column_that_may_shrink()
    {
        string section = Ux3HealthSection();

        Declaration(".ms-health-rows", "display", section).Should().Be("flex");
        Declaration(".ms-health-rows", "flex-direction", section).Should().Be("column");
        Declaration(".ms-health-rows", "gap", section).Should().Be("var(--ms-space-xs)");
        Declaration(".ms-health-rows", "min-width", section).Should().Be("0", "a long unbroken word in a row never widens the page (D25)");
        Declaration(".ms-health-row-detail", "min-width", section).Should().Be("0");
    }
}
