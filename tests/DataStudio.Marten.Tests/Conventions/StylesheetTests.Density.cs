using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The density preference (#206): one token-only block, in section 1 beside the themes, and the four literal control sizes it needed
/// tokenized. Comfortable is the <c>:root</c> values, which are the sizes the stylesheet always had.
/// </summary>
public partial class StylesheetTests
{
    private const string CompactSelector = ".ms-studio[data-density=\"compact\"]";

    [Fact]
    public void The_compact_block_exists_once_and_declares_exactly_the_density_tokens()
    {
        Matches(CompactSelector).Should().ContainSingle("one block, declared once");

        string block = Rule(CompactSelector);
        List<(string Name, string Value)> declared = [.. Regex.Matches(block, @"(?m)^\s*(?<name>--[a-z0-9-]+)\s*:\s*(?<value>[^;]+);", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Select(static m => (m.Groups["name"].Value, m.Groups["value"].Value.Trim()))];

        declared.Should().Equal(
            [
                ("--ms-space-sm", "6px"),
                ("--ms-space-md", "12px"),
                ("--ms-space-lg", "16px"),
                ("--ms-space-xl", "24px"),
                ("--ms-space-2xl", "32px"),
                ("--ms-row-height", "28px"),
                ("--ms-row-pad", "2px"),
                ("--ms-control-height", "28px"),
                ("--ms-chip-height", "20px"),
                ("--ms-header-height", "48px"),
            ],
            "compact moves the spacing steps above the smallest, the row, the control, the chip and the header, and nothing else");

        declared.Should().NotContain(static x => x.Name.Contains("color", StringComparison.Ordinal) || x.Name.Contains("shadow", StringComparison.Ordinal) || x.Name.Contains("font", StringComparison.Ordinal),
            "a colour, a shadow and a font size are the themes' and the type scale's");
        block.Should().NotContain("--ms-space-xs").And.NotContain("--ms-sidebar");
        Regex.Matches(block, @"^\s*(?!--)[a-z-]+\s*:", RegexOptions.Multiline, TimeSpan.FromSeconds(5)).Should().BeEmpty("it is token-only: no property of its own");
    }

    [Fact]
    public void The_compact_block_sits_in_section_one_after_the_dark_theme_override_and_outranks_the_look_sections_row_tokens()
    {
        string css = Css.Value;
        int compact = css.IndexOf(CompactSelector + " {", StringComparison.Ordinal);
        int dark = css.IndexOf(".ms-studio[data-theme=\"dark\"] {", StringComparison.Ordinal);
        int sectionTwo = css.IndexOf(".ms-studio {", StringComparison.Ordinal); // section 2's first rule (the sheet is read without its comments)

        compact.Should().BeGreaterThan(dark, "directly after the dark theme override");
        compact.Should().BeLessThan(sectionTwo, "inside section 1");

        // The attribute selector is more specific than UX3-LOOK's plain .ms-studio, so the row tokens move whichever is declared last.
        Declaration(".ms-studio", "--ms-row-height", Ux3LookSection()).Should().Be("32px", "comfortable is today's row");
        Declaration(".ms-studio", "--ms-row-pad", Ux3LookSection()).Should().Be("3px");
    }

    [Fact]
    public void The_control_height_is_thirty_two_pixels_on_root_and_the_four_literal_sizes_take_it()
    {
        string root = Matches(":root")[0];
        Regex.IsMatch(root, @"--ms-control-height:\s*32px;", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().BeTrue("comfortable is the 32 px of today");
        Regex.Matches(Css.Value, @"--ms-control-height:\s*32px;", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().HaveCount(1);

        Matches(".ms-header")[0].Should().Contain("min-height: var(--ms-header-height);", "the header bar takes its height from the token the compact block moves");
        Regex.Matches(Css.Value, @"--ms-header-height:\s*56px;", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().HaveCount(1, "comfortable is the 56 px of today");
        Declaration(".ms-btn", "min-height").Should().Be("var(--ms-control-height)");
        Declaration(".ms-btn-icon", "width").Should().Be("var(--ms-control-height)");
        Declaration(".ms-btn-icon", "height").Should().Be("var(--ms-control-height)");
        Declaration(".ms-pagination .ms-btn", "height").Should().Be("var(--ms-control-height)");
        Declaration(".ms-input.ms-search-filter", "min-height").Should().Be("calc(var(--ms-control-height) + 4px)", "36 px at 32 px, as it was");

        // No later section re-declares one of these four sizes with a literal: what wins the cascade is the tokenized declaration.
        foreach (string selector in new[] { ".ms-btn-icon", ".ms-pagination .ms-btn", ".ms-input.ms-search-filter" })
        {
            Matches(selector).Should().ContainSingle(selector + " is declared once, so the tokenized rule is the one that wins");
        }

        // A plain button is the floor of the token and its height is its padding's: exactly one rule declares a min-height for it, it is the token, and no rule
        // gives it a height or a width of its own.
        foreach (string selector in new[] { ".ms-btn" })
        {
            List<string> rules = Matches(selector);
            rules.Count(static x => Regex.IsMatch(x, @"(?m)^\s*min-height\s*:", RegexOptions.None, TimeSpan.FromSeconds(5))).Should().Be(1, selector + " has one min-height");
            Declaration(selector, "min-height", rules.Single(static x => x.Contains("min-height", StringComparison.Ordinal))).Should().Be("var(--ms-control-height)");
            rules.Should().NotContain(static x => Regex.IsMatch(x, @"(?m)^\s*(height|width)\s*:", RegexOptions.None, TimeSpan.FromSeconds(5)), selector + " has no height or width of its own");
        }

        // The room for a select's chevron (drawn 8 px from the edge) is a literal, so it does not shrink with the spacing steps; and the back link beside the
        // gear is the gear's width.
        Declaration(".ms-select", "padding").Should().Be("var(--ms-space-sm) 24px var(--ms-space-sm) var(--ms-space-sm)");
        MediaBlock("max-width: 900px", ".ms-back-link {").Should().MatchRegex(@"\.ms-back-link \{\s*width: var\(--ms-control-height\);");
    }

    [Fact]
    public void No_tokenized_size_and_no_density_rule_is_a_colour()
    {
        Regex.IsMatch(Rule(CompactSelector), "#[0-9a-fA-F]{3,8}\\b|\\b(rgb|rgba|hsl|hsla)\\(", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().BeFalse();
    }
}
