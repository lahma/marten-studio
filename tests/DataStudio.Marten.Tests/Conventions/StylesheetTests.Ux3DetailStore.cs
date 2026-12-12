using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-DETAIL-STORE: the detail pages' section (D55), appended last (D26). A section re-declares by source order, so a class it declares that an earlier rule
/// already owns is changed by it everywhere.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3DetailStoreHeader = "UX3-DETAIL-STORE: the Stream, Time travel and Document pages are detail pages (D55)";

    private static string Ux3DetailStoreSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf("/* ===== " + Ux3DetailStoreHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start + 10, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3DetailStore()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3DetailStoreHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_DETAIL_STORE_section_is_appended_once_after_UX3_JSON_PREVIEW()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3DetailStoreHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3JsonPreviewHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3DetailStoreHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_class_in_the_detail_section_is_prefixed_and_new_and_no_colour_is_a_literal()
    {
        string section = Ux3DetailStoreSection();
        string earlier = BeforeUx3DetailStore();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every rule starts at an ms- class (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
        section.Should().NotContain(":has(");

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

    /// <summary>A detail page draws its identity in the title zone, so its h1 is for a screen reader and is drawn by nobody.</summary>
    [Fact]
    public void The_detail_pages_h1_is_visually_hidden_and_the_page_contains_it()
    {
        string section = Ux3DetailStoreSection();

        Declaration(".ms-detail-page", "position", section).Should().Be("relative", "the hidden text must not lengthen the document");
        Declaration(".ms-detail-page h1", "position", section).Should().Be("absolute");
        Declaration(".ms-detail-page h1", "clip", section).Should().Be("rect(0, 0, 0, 0)");
        Declaration(".ms-detail-page h1", "overflow", section).Should().Be("hidden");
    }
}
