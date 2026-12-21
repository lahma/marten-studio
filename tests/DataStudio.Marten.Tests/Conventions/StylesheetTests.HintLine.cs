namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The info hint in a line (task 8n3s): the icon-only hint keeps its 24 px target but takes no more of its line than the text does, and a fact's dot is anchored to the fact's text line.
/// The hint's rules and the fact's are edited in place, which D26 allows where a packet says so; a markup test cannot see any of it, because the defect is a box that is taller than its line.
/// </summary>
public partial class StylesheetTests
{
    /// <summary>The icon-only hint: the <c>.ms-hint</c> that holds a <c>.ms-hint-button</c> with no text of its own.</summary>
    private const string IconHint = ".ms-hint:has(> .ms-hint-button:not(.ms-hint-button-text))";

    /// <summary>
    /// The icon button is 1.5rem square (24 CSS px, the target size of WCAG 2.2, 2.5.8) and its hint's box in a line is one line of text: a block margin of half what the line is short of the
    /// button, aligned to the line's top, so that the button overflows its line, centred, and never makes the fact, cell or header it stands in taller.
    /// </summary>
    [Fact]
    public void The_icon_hint_keeps_a_24_px_target_and_its_box_in_a_line_is_one_line_of_text()
    {
        Declaration(".ms-hint-button", "width").Should().Be("1.5rem", "the target is 24 px square (WCAG 2.2, 2.5.8)");
        Declaration(".ms-hint-button", "height").Should().Be("1.5rem");

        Declaration(IconHint, "margin-block").Should().Be("calc((1lh - 1.5rem) / 2)", "half the line's shortfall against the 1.5rem button, so the hint's margin box is exactly one line");
        Declaration(IconHint, "vertical-align").Should().Be("top", "the box is one line and starts at the line's top, so the line box does not grow, as a baseline-aligned 24 px box made it grow");
        Declaration(IconHint, "align-self").Should().Be("center", "in a flex container (a fact, a section title) the hint is centred on the line, not aligned by baseline");
        RuleProperties(Rule(IconHint)).Should().Equal("align-self", "margin-block", "vertical-align");
    }

    /// <summary>
    /// The Connection page's hints (beside a setting's name, a subtitle or a section's title) take the hint's own alignment: that rule once said <c>vertical-align: middle</c> at the same
    /// specificity as the icon hint's and later in the file, which made a section's title a pixel taller than its text.
    /// </summary>
    [Theory]
    [InlineData(".ms-conn-report .ms-conn-keyword .ms-hint")]
    [InlineData(".ms-conn-report .ms-conn-subtitle .ms-hint")]
    [InlineData(".ms-conn-report .ms-conn-section .ms-section-title .ms-hint")]
    public void The_connection_pages_hints_do_not_realign_the_hint(string selector)
    {
        foreach (string rule in Matches(selector))
        {
            RuleProperties(rule).Should().NotContain("vertical-align", "the hint's own rule aligns it to its line's top, and a later rule of the same weight would undo it");
            RuleProperties(rule).Should().NotContain("margin-block").And.NotContain("margin");
        }

        Matches(selector).Should().NotBeEmpty();
    }

    /// <summary>The text variant already sits in its line, so no rule of the line is written for it.</summary>
    [Fact]
    public void The_text_hint_is_left_in_its_line_as_it_was()
    {
        Declaration(".ms-hint-button-text", "height").Should().Be("auto");
        Declaration(".ms-hint-button-text", "width").Should().Be("auto");
        Matches(IconHint.Replace(":not(.ms-hint-button-text)", string.Empty, StringComparison.Ordinal)).Should().BeEmpty("the line rule is for the icon-only hint; the text variant is not given a margin");
    }

    /// <summary>A fact's note is centred on the fact's text line, and the separator dot is anchored to the line's top and has the line's height, with or without a note.</summary>
    [Fact]
    public void A_facts_note_is_centred_on_its_line_and_its_dot_is_anchored_to_the_line()
    {
        Matches(".ms-fact > .ms-hint").Should().BeEmpty("a fact's note is centred by the hint's own rule, which holds in every flex container");

        Declaration(".ms-fact::before", "position").Should().Be("absolute");
        Declaration(".ms-fact::before", "top").Should().Be("0", "anchored to the top of the fact's first line, not to wherever a taller sibling leaves the box");
        Declaration(".ms-fact::before", "line-height").Should().Be("inherit", "the dot's own box is one line of the fact's text, so the dot sits on the line");
    }
}
