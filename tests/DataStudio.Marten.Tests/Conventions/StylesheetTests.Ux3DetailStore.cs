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

        // Referenced, not declared: the item's second line, which the refused item's rules colour from outside (descendant selectors).
        string[] referenced = ["ms-menu-item-detail"];

        foreach (string name in classes.Except(referenced))
        {
            Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Should().BeFalse($"'.{name}' is declared before this section; the section would change it everywhere it is used");
        }
    }

    /// <summary>
    /// A refused menu item is drawn muted and lights as every item does: its label is the secondary text colour, and on hover and focus it takes the full text
    /// colour. The contrast of those tokens in both themes is measured on the theme blocks (<c>The_text_of_a_menu_item_and_of_a_stat_tile_has_the_contrast_the_tokens_give_it</c>).
    /// </summary>
    [Fact]
    public void A_refused_menu_item_is_drawn_in_the_secondary_text_colour_and_lights_to_the_text_colour()
    {
        string section = Ux3DetailStoreSection();

        Declaration(".ms-menu-item-disabled", "color", section).Should().Be("var(--ms-color-text-secondary)");
        Declaration(".ms-menu-item-disabled:hover", "color", section).Should().Be("var(--ms-color-text)");

        // The reason line (the item's second line) takes the same colours as the label: the muted colour every item's second line has is too faint to be the reason.
        Declaration(".ms-menu-item-disabled .ms-menu-item-detail", "color", section).Should().Be("var(--ms-color-text-secondary)");
        Declaration(".ms-menu-item-disabled:hover .ms-menu-item-detail", "color", section).Should().Be("var(--ms-color-text)");
        Declaration(".ms-menu-item-disabled:focus-visible .ms-menu-item-detail", "color", section).Should().Be("var(--ms-color-text)");
    }

    [Fact]
    public void The_hiding_rule_for_the_h1_is_gone_because_the_h1_is_drawn()
    {
        string section = Ux3DetailStoreSection();

        section.Should().NotContain(".ms-detail-page").And.NotContain("clip: rect");
    }
}
