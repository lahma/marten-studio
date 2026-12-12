using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-PG-MONITORS-B: the Storage, Maintenance and SQLite Storage pages' section (D55), appended last (D26). A section re-declares by source order, so a
/// class it declares that an earlier rule already owns is changed by it everywhere.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3PgMonitorsBHeader = "UX3-PG-MONITORS-B: the Storage, Maintenance and SQLite Storage pages are monitors (D55)";

    private static string Ux3PgMonitorsBSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf("/* ===== " + Ux3PgMonitorsBHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start + 10, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3PgMonitorsB()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3PgMonitorsBHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_PG_MONITORS_B_section_is_appended_once_after_UX3_DETAIL_STORE()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3PgMonitorsBHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3DetailStoreHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3PgMonitorsBHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_class_in_the_monitors_section_is_prefixed_and_new_and_no_colour_is_a_literal()
    {
        string section = Ux3PgMonitorsBSection();
        string earlier = BeforeUx3PgMonitorsB();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every rule starts at an ms- class (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
        section.Should().NotContain(":has(");
        section.Should().NotContain("--ms-color-text-muted", "the muted grey is under 4.5:1 on the surface");

        List<string> classes = [.. Regex.Matches(section, @"\.(?<name>ms-[A-Za-z0-9_-]+)", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Select(static m => m.Groups["name"].Value)
            .Distinct()];
        classes.Should().NotBeEmpty();

        foreach (string name in classes)
        {
            Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Should().BeFalse($"'.{name}' is declared before this section; the section would change it everywhere it is used");
        }
    }

    [Fact]
    public void The_tile_rules_the_pages_no_longer_draw_are_gone()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.Should().NotContain(".ms-storage-tile").And.NotContain(".ms-mark-delta");
    }
}
