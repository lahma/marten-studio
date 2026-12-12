using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-DETAIL-DB: the Row and Table pages' section (D55), appended last (D26). Each of its selectors is rooted at a class this section introduces
/// (<c>.ms-db-object-detail</c> and <c>.ms-row-detail-page</c>, the pages' own roots), so it re-declares nothing an earlier rule owns for the
/// shell's page header it styles inside them.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3DetailDbHeader = "UX3-DETAIL-DB: the Row and Table pages as details (D55)";

    private static string Ux3DetailDbSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3DetailDbHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3DetailDb()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3DetailDbHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_DETAIL_DB_section_is_appended_once_after_UX3_JSON_PREVIEW()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3DetailDbHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3JsonPreviewHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3DetailDbHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_detail_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3DetailDbSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
        section.Should().NotContain(":has(");
    }

    /// <summary>The class a selector is rooted at is the section's own: it is declared nowhere earlier, so no earlier rule changes by it.</summary>
    [Fact]
    public void Every_selector_is_rooted_at_a_class_that_is_declared_nowhere_earlier_in_the_file()
    {
        string section = Ux3DetailDbSection();
        string earlier = BeforeUx3DetailDb();

        List<string> roots = [.. AllSelectors(section)
            .Where(static x => x.Length > 0)
            .Select(static x => Regex.Match(x, @"^\.(?<name>ms-[A-Za-z0-9_-]+)", RegexOptions.None, TimeSpan.FromSeconds(5)).Groups["name"].Value)
            .Distinct()];
        roots.Should().NotBeEmpty().And.OnlyContain(static x => x.Length > 0);

        foreach (string name in roots)
        {
            Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Should().BeFalse($"'.{name}' is declared before this section; the section would change it everywhere it is used");
        }
    }

    [Fact]
    public void The_dead_header_rules_of_the_two_pages_are_gone()
    {
        string css = Css.Value;

        foreach (string dead in new[] { "ms-db-object-header", "ms-db-object-heading", "ms-db-object-actions", "ms-db-object-name", "ms-row-detail-header", "ms-row-detail-title", "ms-row-detail-actions", "ms-row-breadcrumb-key" })
        {
            css.Should().NotContain("." + dead, $"'.{dead}' styled the old hand-written header, which the shell's page header replaced");
        }
    }
}
