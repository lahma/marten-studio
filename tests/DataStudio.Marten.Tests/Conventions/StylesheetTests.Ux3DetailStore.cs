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
    /// colour, so it is at least 4.5:1 on the popover's surface and on the fill, in both themes. The pairs are the tokens' own values, asserted to still be what
    /// the stylesheet declares.
    /// </summary>
    [Theory]
    [InlineData("--ms-color-text-secondary: #475569;", "#475569", "#ffffff")]
    [InlineData("--ms-color-text-secondary: #94a3b8;", "#94a3b8", "#1e293b")]
    [InlineData("--ms-color-text: #0f172a;", "#0f172a", "#f1f5f9")]
    [InlineData("--ms-color-text: #f1f5f9;", "#f1f5f9", "#334155")]
    public void A_refused_menu_item_keeps_the_text_contrast_in_both_themes(string declaration, string foreground, string background)
    {
        string section = Ux3DetailStoreSection();

        Declaration(".ms-menu-item-disabled", "color", section).Should().Be("var(--ms-color-text-secondary)");
        Declaration(".ms-menu-item-disabled:hover", "color", section).Should().Be("var(--ms-color-text)");

        // The reason line (the item's second line) takes the same colours as the label: the muted colour every item's second line has is too faint to be the reason.
        Declaration(".ms-menu-item-disabled .ms-menu-item-detail", "color", section).Should().Be("var(--ms-color-text-secondary)");
        Declaration(".ms-menu-item-disabled:hover .ms-menu-item-detail", "color", section).Should().Be("var(--ms-color-text)");
        Declaration(".ms-menu-item-disabled:focus-visible .ms-menu-item-detail", "color", section).Should().Be("var(--ms-color-text)");
        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css")).Should().Contain(declaration, "the pair is the token's own");

        double Luminance(string hex)
        {
            double Channel(int offset)
            {
                double value = int.Parse(hex.AsSpan(offset, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture) / 255d;
                return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }

            return (0.2126 * Channel(1)) + (0.7152 * Channel(3)) + (0.0722 * Channel(5));
        }

        double a = Luminance(foreground);
        double b = Luminance(background);
        ((Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05)).Should().BeGreaterThanOrEqualTo(4.5, "WCAG AA for normal text");
    }

    [Fact]
    public void The_hiding_rule_for_the_h1_is_gone_because_the_h1_is_drawn()
    {
        string section = Ux3DetailStoreSection();

        section.Should().NotContain(".ms-detail-page").And.NotContain("clip: rect");
    }
}
