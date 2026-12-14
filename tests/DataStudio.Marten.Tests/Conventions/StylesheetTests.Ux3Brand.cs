using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-BRAND: the studio's own look (D56). The token edits were made in place; the section appended last (D26) holds only what is new: the mark and its
/// lockups. The font faces and tokens at the top of the file are the one part that is not appended.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3BrandBanner = "UX3-BRAND: the studio's own look (D56";

    private static string Ux3BrandSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3BrandBanner, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        int next = css.IndexOf("\n/* =====", end, StringComparison.Ordinal);

        // A section appended after this one (UX3-LOOK) is not this one's.
        return CommentExpression().Replace(next < 0 ? css[(end + 2)..] : css[(end + 2)..next], string.Empty);
    }

    private static string BeforeUx3Brand()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3BrandBanner, StringComparison.Ordinal);

        return CommentExpression().Replace(css[..css.LastIndexOf("/* ====", start, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_BRAND_section_is_appended_once_and_after_UX3_CHROME()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.Split(Ux3BrandBanner, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
        int banner = css.IndexOf(Ux3BrandBanner, StringComparison.Ordinal);
        banner.Should().BeGreaterThan(css.IndexOf("/* ===== " + Ux3ChromeHeader + " ===== */", StringComparison.Ordinal), "D26: a section is appended, so it comes after the sections it follows (a later one, UX3-LOOK, follows it in turn)");
        css.Should().NotContain(".ms-sidebar-brand-logo", "the old logo's rule went with its markup");
    }

    [Fact]
    public void Every_class_in_the_brand_section_is_prefixed_and_new_and_no_colour_is_a_literal()
    {
        string section = Ux3BrandSection();
        string earlier = BeforeUx3Brand();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every rule starts at an ms- class (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");

        // Referenced, not declared: the page header the lockup's rule sizes from outside (a descendant selector).
        string[] referenced = ["ms-page-head"];
        string[] classes = [.. Regex.Matches(section, @"\.(?<name>ms-[A-Za-z0-9_-]+)", RegexOptions.None, TimeSpan.FromSeconds(5)).Select(static m => m.Groups["name"].Value).Distinct().Except(referenced)];
        classes.Should().NotBeEmpty();
        foreach (string name in classes)
        {
            Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Should().BeFalse($"'.{name}' is declared before this section; the section would change it everywhere it is used (edit it in place instead)");
        }
    }
}
