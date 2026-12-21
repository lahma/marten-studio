using System.Globalization;
using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-FINAL: what the final verification pass found (D55, D56), appended in cascade order among the page sections, after UX3-POLISH-2 and before UX3-BRAND and UX3-LOOK (D26). The section names the earlier classes it
/// restyles on purpose; the font rules of item 1 are edits in place of the base rules and are held here too.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3FinalHeader = "UX3-FINAL: what the final verification pass found (D55, D56)";

    /// <summary>The earlier classes the section restyles, each for the reason beside it.</summary>
    private static readonly string[] Ux3FinalRestyled =
    [
        "ms-event-chip", // a chip that is a link in a table cell keeps its own colour, which the table's link rule outweighed
        "ms-event-filter", "ms-event-filter-label", "ms-input", // the Dead letters page's filters: the label beside its box, one line, from 1200 px
    ];

    private static string Ux3FinalSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3FinalHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3Final()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3FinalHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_FINAL_section_is_appended_once_after_UX3_POLISH_2_and_before_UX3_BRAND()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int final = css.IndexOf("/* ===== " + Ux3FinalHeader + " ===== */", StringComparison.Ordinal);

        css.Split("/* ===== " + Ux3FinalHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
        final.Should().BeGreaterThan(css.IndexOf("/* ===== " + Ux3Polish2Header + " ===== */", StringComparison.Ordinal), "D26: a section is appended, so a later one wins by source order");
        final.Should().BeLessThan(css.IndexOf(Ux3BrandBanner, StringComparison.Ordinal), "it is a page section, and the page sections stand before UX3-BRAND and UX3-LOOK, which end the stylesheet");
        css.IndexOf("/* ===== " + Ux3LookHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(final, "UX3-LOOK stays last");
    }

    [Fact]
    public void Every_selector_in_the_final_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3FinalSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
        section.Should().NotContain(":has(");
    }

    /// <summary>A class the section declares is new, unless it is one of the earlier classes it restyles on purpose, named above.</summary>
    [Fact]
    public void No_class_the_final_section_declares_is_declared_earlier_except_the_ones_it_restyles_on_purpose()
    {
        string section = Ux3FinalSection();
        string earlier = BeforeUx3Final();

        var classes = Regex.Matches(section, @"\.(?<name>ms-[A-Za-z0-9_-]+)", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Select(static m => m.Groups["name"].Value)
            .Distinct()
            .ToList();
        classes.Should().NotBeEmpty();

        foreach (string name in classes)
        {
            bool declaredEarlier = Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5));
            if (Ux3FinalRestyled.Contains(name, StringComparer.Ordinal))
            {
                declaredEarlier.Should().BeTrue($"'.{name}' is named as restyled, so an earlier rule owns it: the list must not hold a class that is not one");
            }
            else
            {
                declaredEarlier.Should().BeFalse($"'.{name}' is declared before this section and is not one it restyles on purpose");
            }
        }
    }

    /// <summary>1: no element draws in a browser default. The two base rules have no specificity, so a class that sets a font still wins, and they set the family alone.</summary>
    [Fact]
    public void Form_controls_inherit_the_studios_font_and_code_elements_take_the_code_font_by_rules_with_no_specificity()
    {
        string css = CommentExpression().Replace(File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css")), string.Empty);

        Declaration(":where(.ms-studio) :where(button, input, select, textarea)", "font-family", css).Should().Be("inherit");
        Declaration(":where(.ms-studio) :where(code, kbd, samp, pre)", "font-family", css).Should().Be("var(--ms-font-mono)");

        string controls = Regex.Match(css, @":where\(\.ms-studio\) :where\(button, input, select, textarea\)\s*\{(?<body>[^}]*)\}", RegexOptions.None, TimeSpan.FromSeconds(5)).Groups["body"].Value;
        string code = Regex.Match(css, @":where\(\.ms-studio\) :where\(code, kbd, samp, pre\)\s*\{(?<body>[^}]*)\}", RegexOptions.None, TimeSpan.FromSeconds(5)).Groups["body"].Value;
        foreach (string body in new[] { controls, code })
        {
            Regex.Matches(body, @"[a-z-]+\s*:", RegexOptions.None, TimeSpan.FromSeconds(5)).Select(static m => m.Value.Trim()).Should().Equal(["font-family:"], "only the family is set, never the font shorthand");
        }

        css.IndexOf(":where(.ms-studio) :where(button", StringComparison.Ordinal).Should().BeLessThan(css.IndexOf(".ms-layout {", StringComparison.Ordinal), "they are edits in place of the base rules, where .ms-studio sets its font");
    }

    /// <summary>
    /// 2: the alias badge of an example sits in a button, whose own text colour is the browser's (it was black on the dark surface). It is the plain flat chip, which says its own
    /// text colour and fill (task mczr), and those reach 4.5:1 in both themes.
    /// </summary>
    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void The_alias_badge_of_an_example_reaches_4_5_to_1_in_the_theme(string theme)
    {
        Matches(".ms-badge.ms-query-example-alias").Should().BeEmpty("the alias badge is a chip: ms-chip ms-chip-flat ms-chip-square ms-chip-mono, and has no rule of its own");
        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio.Database", "Components", "Pages", "Query", "ExamplesPanel.razor"))
            .Should().Contain("class=\"ms-chip ms-chip-flat ms-chip-square ms-chip-mono ms-badge ms-query-example-alias\"");
        Declaration(".ms-chip", "color").Should().Be("var(--ms-color-text-secondary)");
        Declaration(".ms-chip", "background").Should().Be("var(--ms-color-surface-alt)");

        Dictionary<string, string> tokens = ThemeTokens()[theme + "-explicit"];
        ContrastRatio(tokens["text-secondary"], tokens["surface-alt"]).Should().BeGreaterThanOrEqualTo(4.5, "the badge's text on its fill in the {0} theme", theme);
    }

    /// <summary>
    /// 3, the hover: an event chip that is a link in a table cell is not underlined on hover. UX3-LOOK 6 underlines a link on hover in a table, the document table, a key-value list,
    /// the configuration grid and a finding (<c>X a:not(.ms-btn):hover</c>), so the repeated class of this section has to outweigh each of those, by specificity. It did only by
    /// accident of an extra <c>:not()</c> until #207 retired the button alias, and then by design.
    /// </summary>
    [Fact]
    public void The_event_chip_hover_outweighs_the_underline_of_a_link_in_a_table()
    {
        const string chipHover = ".ms-event-chip.ms-event-chip.ms-event-chip:hover";
        string[] underlines = [.. Selectors().Where(static x => x.EndsWith("a:not(.ms-btn):hover", StringComparison.Ordinal) || x.EndsWith("a:not(.ms-btn):not(.ms-button):hover", StringComparison.Ordinal))];

        underlines.Should().HaveCount(5, "the table, the document table, the key-value list, the configuration grid and a finding each underline a link on hover");
        foreach (string underline in underlines)
        {
            Declaration(underline, "text-decoration").Should().Be("underline");
            Specificity(chipHover).Should().BeGreaterThan(Specificity(underline), chipHover + " outweighs " + underline + ", so the chip is not underlined on hover");
        }
    }

    /// <summary>
    /// 3: a chip's text is its own colour wherever the chip stands, with no underline on hover, and for every hue the ring gives an event type it reaches 4.5:1 on its own fill in every block that
    /// declares the chip's tokens: the light default, the <c>prefers-color-scheme: dark</c> block and the two explicit themes.
    /// </summary>
    [Theory]
    [InlineData(0, "the light default")]
    [InlineData(1, "the prefers-color-scheme dark block")]
    [InlineData(2, "the explicit light theme")]
    [InlineData(3, "the explicit dark theme")]
    public void Every_event_chip_reaches_4_5_to_1_on_its_own_fill_in_the_block(int block, string name)
    {
        string section = Ux3FinalSection();
        Declaration(".ms-event-chip.ms-event-chip.ms-event-chip", "color", section).Should().Contain("var(--ms-event-chip-text-lightness)").And.Contain("var(--ms-event-hue, 210)", "the colour is the chip's own, which the table's link rule outweighed");
        Declaration(".ms-event-chip.ms-event-chip.ms-event-chip:hover", "text-decoration", section).Should().Be("none", "a chip in a table is not underlined on hover");

        List<Match> blocks =
        [
            .. Regex.Matches(
                Css.Value,
                @"--ms-event-chip-saturation:\s*(?<s>\d+)%;\s*--ms-event-chip-bg-lightness:\s*(?<b>\d+)%;\s*--ms-event-chip-text-lightness:\s*(?<t>\d+)%;",
                RegexOptions.None,
                TimeSpan.FromSeconds(5)).Cast<Match>(),
        ];
        blocks.Should().HaveCount(4, "the light default, the dark system block and the two explicit themes declare the chip's tokens");

        double saturation = double.Parse(blocks[block].Groups["s"].Value, CultureInfo.InvariantCulture) / 100;
        double fillLightness = double.Parse(blocks[block].Groups["b"].Value, CultureInfo.InvariantCulture) / 100;
        double textLightness = double.Parse(blocks[block].Groups["t"].Value, CultureInfo.InvariantCulture) / 100;

        // Every hue, not only the ring's twelve: a hue added to the ring must not be able to fail.
        List<string> failing = [];
        for (int hue = 0; hue < 360; hue++)
        {
            double ratio = ContrastRatioOf(HslLuminance(hue, saturation, textLightness), HslLuminance(hue, saturation, fillLightness));
            if (ratio < 4.5)
            {
                failing.Add($"hue {hue}: {ratio:0.00}:1");
            }
        }

        failing.Should().BeEmpty("a chip's text on its own fill, in {0}", name);
    }

    /// <summary>4/6/7: the rules the markup's new classes need.</summary>
    [Fact]
    public void A_name_never_breaks_and_its_column_is_as_narrow_as_its_name_and_the_pages_new_boxes_are_laid_out()
    {
        string section = Ux3FinalSection();

        Declaration(".ms-k-attr-name", "white-space", section).Should().Be("nowrap");
        Declaration(".ms-k-attr-name", "width", section).Should().Be("1%");
        Declaration(".ms-k-attr-name", "overflow-wrap", section).Should().Be("normal");
        Declaration(".ms-k-attr-name code", "word-break", section).Should().Be("normal");
        Declaration(".ms-k-attr-value", "overflow-wrap", section).Should().Be("anywhere", "the value column wraps");
        Declaration(".ms-k-attr-heading", "margin-top", section).Should().Be("var(--ms-space-md)");

        Declaration(".ms-rel-main", "display", section).Should().Be("flex");
        Declaration(".ms-rel-main", "flex-direction", section).Should().Be("column");

        // The Dead letters page's filter bar rules moved to the shell's compact filter bar (the WM-10 review section), as they were: see the test below.
        section.Should().NotContain(".ms-dl-page", "the rules the Dead letters page's class held are the compact filter bar's now");
    }

    [Fact]
    public void The_compact_filter_bar_is_one_shell_class_that_holds_what_the_dead_letters_page_held_and_the_tight_modifier_is_the_wolverine_lists()
    {
        string section = CompactFilterBarSection();

        // Exactly what .ms-dl-page held (UX3-FINAL 7): half the page's gap, and from 1200 px a label beside its box.
        Declaration(".ms-compact-filters", "gap", section).Should().Be("var(--ms-space-sm)");
        string inline = MediaBlock("min-width: 1200px", ".ms-compact-filters .ms-event-filter");
        Declaration(".ms-compact-filters .ms-event-filter", "flex-direction", inline).Should().Be("row");
        Declaration(".ms-compact-filters .ms-event-filter", "align-items", inline).Should().Be("center");
        Declaration(".ms-compact-filters .ms-event-filter", "gap", inline).Should().Be("var(--ms-space-sm)");
        Declaration(".ms-compact-filters .ms-event-filter-label", "white-space", inline).Should().Be("nowrap", "a label is one line");
        Declaration(".ms-compact-filters .ms-event-filter-label", "flex", inline).Should().Be("none");
        Declaration(".ms-compact-filters .ms-event-filter .ms-input", "width", inline).Should().Be("auto", "a box does not take the whole filter and squeeze the label");

        // The tight modifier: no margin under the bar, a smaller padding, and a text box 10rem (160 px) wide from 1200 px.
        Declaration(".ms-compact-filters-tight .ms-event-filters", "margin-bottom", section).Should().Be("0");
        Declaration(".ms-compact-filters-tight .ms-event-filters", "padding", section).Should().Be("var(--ms-space-sm) var(--ms-space-md)");
        string text = MediaBlock("min-width: 1200px", ".ms-compact-filters-tight .ms-event-filter input.ms-input");
        Declaration(".ms-compact-filters-tight .ms-event-filter input.ms-input[type=\"text\"]", "width", text).Should().Be("10rem");

        // The fold takes the whole row open, and stands in the row closed.
        Declaration(".ms-filter-fold", "flex", section).Should().Be("none");
        Declaration(".ms-filter-fold[open]", "flex", section).Should().Be("1 0 100%");

        // One copy: no page-specific class of either module is left.
        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css")).Should().NotContain(".ms-dl-page").And.NotContain(".ms-wl-page").And.NotContain(".ms-wl-more");
    }

    private static string CompactFilterBarSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf("/* ===== WM-10 (review): a compact filter bar", StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start + 10, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static double HslLuminance(double hue, double saturation, double lightness)
    {
        double chroma = (1 - Math.Abs((2 * lightness) - 1)) * saturation;
        double sector = hue / 60;
        double x = chroma * (1 - Math.Abs((sector % 2) - 1));
        (double r, double g, double b) = (int) sector switch
        {
            0 => (chroma, x, 0d),
            1 => (x, chroma, 0d),
            2 => (0d, chroma, x),
            3 => (0d, x, chroma),
            4 => (x, 0d, chroma),
            _ => (chroma, 0d, x),
        };

        double m = lightness - (chroma / 2);
        static double Linear(double v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);

        return (0.2126 * Linear(r + m)) + (0.7152 * Linear(g + m)) + (0.0722 * Linear(b + m));
    }

    private static double ContrastRatioOf(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
}
