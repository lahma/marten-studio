using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-OVERVIEWS: the overviews' section (D55), appended last (D26). It declares only classes of its own (<c>ms-ovw-</c>): the shared parts keep their rules, and the
/// tile rules the overviews used to draw (<c>.ms-stat-link</c>, <c>.ms-overview-tiles</c>) are gone because nothing draws them.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3OverviewsHeader = "UX3-OVERVIEWS: the overviews as monitors (D55)";

    private static string Ux3OverviewsSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3OverviewsHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3Overviews()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3OverviewsHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_OVERVIEWS_section_is_appended_once_after_UX3_PARTS()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3OverviewsHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== UX3-PARTS", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3OverviewsHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_overviews_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3OverviewsSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }

    [Fact]
    public void No_class_the_overviews_section_declares_is_declared_anywhere_earlier_in_the_file()
    {
        string section = Ux3OverviewsSection();
        string earlier = BeforeUx3Overviews();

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
    public void The_overviews_section_holds_no_has()
    {
        Ux3OverviewsSection().Should().NotContain(":has(");
    }

    /// <summary>The tiles the overviews drew are gone with their rules: nothing draws <c>.ms-stat-link</c> or <c>.ms-overview-tiles</c> any more.</summary>
    [Fact]
    public void The_old_tile_rules_are_deleted_because_nothing_draws_them()
    {
        string css = Css.Value;

        css.Should().NotContain(".ms-stat-link");
        css.Should().NotContain(".ms-overview-tiles");
    }
}
