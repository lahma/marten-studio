using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The chip family (#207): one base rule, <c>.ms-chip</c>, in section 27, and modifiers named <c>ms-chip-</c> and a word. The base is the one
/// exception to "appended" in D26: it and its modifiers are edited in place, in one early section, and a page's own classes ride on it from
/// later sections, so these tests hold the order (the base before everything that rides on it) and that nothing re-declares it.
/// </summary>
public partial class StylesheetTests
{
    /// <summary>The tones: the class suffix and the pair of tokens it draws from (the text is the token itself, the fill its <c>-bg</c> or <c>-light</c>).</summary>
    public static TheoryData<string, string, string> ChipTones => new()
    {
        { "success", "success", "success-bg" },
        { "warning", "warning", "warning-bg" },
        { "danger", "danger", "danger-bg" },
        { "info", "info", "info-bg" },
        { "executing", "executing", "executing-bg" },
        { "accent", "primary", "primary-light" },
    };

    /// <summary>The modifiers that set one thing each: the selector, the property and its value.</summary>
    public static TheoryData<string, string, string> ChipModifiers => new()
    {
        { ".ms-chip-quiet", "border-color", "var(--ms-color-border)" },
        { ".ms-chip-ink", "color", "var(--ms-color-text)" },
        { ".ms-chip-muted", "color", "var(--ms-color-text-muted)" },
        { ".ms-chip-flat", "border-width", "0" },
        { ".ms-chip-sm", "padding", "1px var(--ms-space-sm)" },
        { ".ms-chip-xs", "padding", "1px 6px" },
        { ".ms-chip-square", "border-radius", "var(--ms-radius-sm)" },
        { ".ms-chip-mono", "font-family", "var(--ms-font-mono)" },
        { ".ms-chip-dashed", "border-style", "dashed" },
        { ".ms-chip-interactive", "cursor", "pointer" },
    };

    private static readonly string[] ChipBaseSelectors =
    [
        ".ms-chip",
        ".ms-chip-quiet", ".ms-chip-success", ".ms-chip-warning", ".ms-chip-danger", ".ms-chip-info", ".ms-chip-executing", ".ms-chip-accent",
        ".ms-chip-ink", ".ms-chip-muted", ".ms-chip-flat", ".ms-chip-sm", ".ms-chip-xs", ".ms-chip-square", ".ms-chip-mono", ".ms-chip-dashed",
        ".ms-chip-interactive", ".ms-chip-interactive:hover", "a.ms-chip-interactive", ".ms-chip-button",
    ];

    /// <summary>The classes that ride on the base from a later section: each keeps only what the base cannot say.</summary>
    private static readonly string[] ChipRiders =
    [
        ".ms-k-chip", ".ms-k-profile-chip", ".ms-k-tail-chip", ".ms-k-tail-chip-live", ".ms-find-chip", ".ms-query-json-chip", ".ms-plan-critical-flag",
        ".ms-follow-pill",
    ];

    /// <summary>Each tone sets the border, the fill and the text from one token pair, and nothing else.</summary>
    [Theory]
    [MemberData(nameof(ChipTones))]
    public void Each_chip_tone_sets_its_token_pair(string tone, string token, string fill)
    {
        string selector = ".ms-chip-" + tone;
        string rule = Rule(selector);

        Declaration(selector, "border-color").Should().Be("var(--ms-color-" + token + ")");
        Declaration(selector, "background").Should().Be("var(--ms-color-" + fill + ")");
        Declaration(selector, "color").Should().Be("var(--ms-color-" + token + ")");
        Regex.Matches(rule, @"[a-z-]+\s*:", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().HaveCount(3, "a tone is the three declarations and no more, so a chip can add a size or a shape without undoing one");
    }

    /// <summary>The modifiers that are not tones each set the one thing their name says.</summary>
    [Theory]
    [MemberData(nameof(ChipModifiers))]
    public void Each_chip_modifier_sets_one_thing(string selector, string property, string value)
    {
        Declaration(selector, property).Should().Be(value);
    }

    /// <summary>The interactive chip is the pointer, the hover fill and the font a button would not inherit; a link in it is not underlined.</summary>
    [Fact]
    public void An_interactive_chip_has_a_pointer_a_hover_fill_and_the_page_font()
    {
        Declaration(".ms-chip-interactive", "font-family").Should().Be("inherit", "a button does not inherit the page font on its own");
        Declaration(".ms-chip-interactive:hover", "background").Should().Be("var(--ms-color-surface-hover)");
        Declaration(".ms-chip-interactive:hover", "color").Should().Be("var(--ms-color-text)");
        Declaration("a.ms-chip-interactive", "text-decoration").Should().Be("none");
    }

    /// <summary>The capability chip's class stays as its hook and keeps only what belongs to the popover it opens.</summary>
    [Fact]
    public void The_capability_chip_keeps_only_the_anchor_of_its_popover()
    {
        Declaration(".ms-chip-button", "anchor-name").Should().Be("--ms-capability-anchor");
        Regex.Matches(Rule(".ms-chip-button"), @"[a-z-]+\s*:", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().HaveCount(1, "the pointer, the hover and the font moved to ms-chip-interactive");
    }

    /// <summary>The riders that moved onto the base keep only what the base cannot say.</summary>
    [Theory]
    [InlineData(".ms-follow-pill", "padding-inline", "var(--ms-space-md)")]
    [InlineData(".ms-follow-pill", "white-space", "normal")]
    [InlineData(".ms-follow-pill", "cursor", "pointer")]
    [InlineData(".ms-k-chip", "cursor", "pointer")]
    [InlineData(".ms-k-profile-chip", "flex-shrink", "0")]
    public void A_chip_that_rides_on_the_base_keeps_only_what_the_base_cannot_say(string selector, string property, string value)
    {
        Declaration(selector, property).Should().Be(value);
    }

    /// <summary>
    /// The JSON chip of a result cell is a button that is not drawn as one and says so with a pointer; its code font and size, which the base and
    /// UX3-LOOK's UI-font rule made redundant, are gone. It has two rules (this one and UX3-LOOK's list), so it is read by its blocks.
    /// </summary>
    [Fact]
    public void The_json_chip_of_a_result_cell_keeps_its_appearance_and_pointer_only()
    {
        List<string> blocks = Matches(".ms-query-json-chip");

        blocks.Should().Contain(static x => x.Contains("appearance: none", StringComparison.Ordinal) && x.Contains("cursor: pointer", StringComparison.Ordinal));
        blocks.Should().NotContain(static x => x.Contains("--ms-font-mono", StringComparison.Ordinal), "the base is the size, and UX3-LOOK's rule is the font");
    }

    /// <summary>A rule that only repeated the base, or that the later UI-font rule overrode, is gone; the class stays in the markup as a hook.</summary>
    [Theory]
    [InlineData(".ms-plan-chip")]
    [InlineData(".ms-vector-chip")]
    public void A_class_whose_declarations_all_moved_to_the_base_has_no_rule(string selector)
    {
        Matches(selector).Should().BeEmpty(selector + " is a hook: the base says everything it said");
    }

    /// <summary>
    /// The base and its modifiers are declared once, in section 27 before the popover, and the classes that ride on them come after: a later
    /// section wins by source order (D26), which is what lets a rider keep its margin or its width.
    /// </summary>
    [Fact]
    public void The_chip_base_comes_before_every_class_that_rides_on_it()
    {
        string css = Css.Value;
        int popover = FirstRuleIndex(css, ".ms-popover");
        popover.Should().BeGreaterThan(-1);

        int lastBase = 0;
        foreach (string selector in ChipBaseSelectors)
        {
            int at = FirstRuleIndex(css, selector);
            at.Should().BeGreaterThan(-1, selector + " is declared");
            at.Should().BeLessThan(popover, selector + " is in the chip block of section 27");
            lastBase = Math.Max(lastBase, at);
        }

        foreach (string rider in ChipRiders)
        {
            FirstRuleIndex(css, rider).Should().BeGreaterThan(lastBase, rider + " rides on the base, so it comes after every rule of it");
        }
    }

    /// <summary>No section after 27 re-declares the base or a modifier: each selector is one rule in the whole stylesheet.</summary>
    [Fact]
    public void No_later_section_re_declares_a_chip_selector()
    {
        foreach (string selector in ChipBaseSelectors)
        {
            Matches(selector).Should().HaveCount(1, selector + " is one rule: a page class rides on the base and does not repeat it (D26)");
        }
    }

    private static int FirstRuleIndex(string css, string selector)
    {
        foreach (Match match in RuleExpression().Matches(css))
        {
            foreach (string candidate in SplitSelectors(match.Groups["selectors"].Value))
            {
                if (string.Equals(candidate.Trim(), selector, StringComparison.Ordinal))
                {
                    return match.Index;
                }
            }
        }

        return -1;
    }
}
