using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-JSON-PREVIEW: the collapsed-node preview's section (D55), appended last (D26). A section re-declares by source order, so a class
/// it declares that an earlier rule already owns is changed by it everywhere: the first draft's <c>.ms-json-preview</c> was the Documents
/// list's own cap on a viewer, and the later rule took its scrollbar away.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3JsonPreviewHeader = "UX3-JSON-PREVIEW: a collapsed JSON node says what is in it (D55)";

    private static string Ux3JsonPreviewSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3JsonPreviewHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3JsonPreview()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3JsonPreviewHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_JSON_PREVIEW_section_is_appended_once_after_UX3_LINQ()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3JsonPreviewHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3LinqHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3JsonPreviewHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_json_preview_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3JsonPreviewSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }

    /// <summary>The check that would have caught the first draft: a class this section declares is new, not one an earlier section owns.</summary>
    [Fact]
    public void No_class_the_section_declares_is_declared_anywhere_earlier_in_the_file()
    {
        string section = Ux3JsonPreviewSection();
        string earlier = BeforeUx3JsonPreview();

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

    /// <summary>The tree is hundreds of rows that re-render on every expand: the row marks what it draws, and no rule here asks the browser to look.</summary>
    [Fact]
    public void The_section_holds_no_has()
    {
        Ux3JsonPreviewSection().Should().NotContain(":has(");
    }

    [Fact]
    public void The_peek_is_one_line_cut_by_the_rows_edge_and_the_count_and_badge_never_shrink()
    {
        string section = Ux3JsonPreviewSection();

        Declaration(".ms-json-peek", "white-space", section).Should().Be("nowrap");
        Declaration(".ms-json-peek", "overflow", section).Should().Be("hidden");
        Declaration(".ms-json-peek", "text-overflow", section).Should().Be("ellipsis");
        Declaration(".ms-json-peek", "min-width", section).Should().Be("0");
        Declaration(".ms-json-count-peek", "flex", section).Should().Be("none");
        Declaration(".ms-json-badge-peek", "flex", section).Should().Be("none");
        Declaration(".ms-json-count-peek", "white-space", section).Should().Be("nowrap");
    }

    [Fact]
    public void The_documents_lists_own_preview_cap_is_untouched()
    {
        string css = Css.Value;

        Regex.Matches(css, @"(?m)^\.ms-json-preview\s*\{", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().HaveCount(1, "declared once");
        Declaration(".ms-json-preview", "max-height").Should().Be("240px");
        Declaration(".ms-json-preview", "overflow").Should().Be("auto");
        Ux3JsonPreviewSection().Should().NotContain(".ms-json-preview");
    }
}
