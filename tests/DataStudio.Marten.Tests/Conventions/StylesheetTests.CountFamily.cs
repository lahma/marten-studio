using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The count (#207): the second shared base of section 27, beside the chip. <c>.ms-count</c> is a solid pill that holds a number, with two tones (<c>-danger</c>, <c>-warning</c>: a
/// background from the tone and the inverse text) and <c>-dot</c> for a badge with no number. A page's class rides on it for its layout (the sidebar's <c>ms-nav-badge</c> keeps the
/// end of its row), and no C# names the classes: the shell's <c>StudioNavBadge</c> carries a tone, and the markup spells it.
/// </summary>
public partial class StylesheetTests
{
    /// <summary>The count's selectors: the base, its tones and its dot. Each is one rule in the whole stylesheet, in the chip block of section 27 after the chip family.</summary>
    private static readonly string[] CountSelectors = [".ms-count", ".ms-count-danger", ".ms-count-warning", ".ms-count-dot"];

    /// <summary>The count's base declares what a count looks like, and nothing a page's layout says.</summary>
    [Fact]
    public void The_count_base_is_a_centred_pill_of_at_least_one_and_a_quarter_rem_with_tabular_numbers()
    {
        Declaration(".ms-count", "display").Should().Be("inline-flex");
        Declaration(".ms-count", "align-items").Should().Be("center");
        Declaration(".ms-count", "justify-content").Should().Be("center");
        Declaration(".ms-count", "min-width").Should().Be("1.25rem");
        Declaration(".ms-count", "height").Should().Be("1.25rem");
        Declaration(".ms-count", "padding").Should().Be("0 var(--ms-space-xs)");
        Declaration(".ms-count", "border-radius").Should().Be("var(--ms-radius-full)");
        Declaration(".ms-count", "font-size").Should().Be("var(--ms-font-size-xs)");
        Declaration(".ms-count", "font-weight").Should().Be("var(--ms-font-weight-semibold)");
        Declaration(".ms-count", "font-variant-numeric").Should().Be("tabular-nums");
        Declaration(".ms-count", "line-height").Should().Be("1");
        RuleProperties(Rule(".ms-count")).Should().Equal(
            "align-items", "border-radius", "display", "font-size", "font-variant-numeric", "font-weight", "height", "justify-content", "line-height", "min-width", "padding");
    }

    /// <summary>Each tone is a solid background from the tone and the inverse text: two declarations.</summary>
    [Theory]
    [InlineData("danger")]
    [InlineData("warning")]
    public void Each_count_tone_is_a_solid_background_with_the_inverse_text(string tone)
    {
        string selector = ".ms-count-" + tone;

        Declaration(selector, "background").Should().Be("var(--ms-color-" + tone + ")");
        Declaration(selector, "color").Should().Be("var(--ms-color-text-inverse)");
        RuleProperties(Rule(selector)).Should().Equal("background", "color");
    }

    /// <summary>The dot is a count with no number: half a rem square, with no padding.</summary>
    [Fact]
    public void The_count_dot_is_half_a_rem_square_with_no_padding()
    {
        Declaration(".ms-count-dot", "min-width").Should().Be("0.5rem");
        Declaration(".ms-count-dot", "width").Should().Be("0.5rem");
        Declaration(".ms-count-dot", "height").Should().Be("0.5rem");
        Declaration(".ms-count-dot", "padding").Should().Be("0");
        RuleProperties(Rule(".ms-count-dot")).Should().Equal("height", "min-width", "padding", "width");
    }

    /// <summary>The sidebar's badge keeps the end of its row and does not shrink: its layout, and nothing of the look.</summary>
    [Fact]
    public void The_nav_badge_keeps_only_its_layout()
    {
        List<string> own = OwnRules(".ms-nav-badge");

        own.Should().HaveCount(1);
        RuleProperties(own[0]).Should().Equal("flex", "margin-left");
        Declaration(".ms-nav-badge", "margin-left").Should().Be("auto");
        Declaration(".ms-nav-badge", "flex").Should().Be("0 0 auto");
    }

    /// <summary>The badge's old tone and dot classes are gone from the stylesheet and from every component: a tone is the count's, spelt by the markup.</summary>
    [Theory]
    [InlineData(".ms-nav-badge-danger")]
    [InlineData(".ms-nav-badge-warning")]
    [InlineData(".ms-nav-badge-dot")]
    public void A_nav_badge_has_no_tone_or_dot_class_of_its_own(string selector)
    {
        Matches(selector).Should().BeEmpty(selector + " is ms-count-" + selector[(selector.LastIndexOf('-') + 1)..] + " now");

        string token = selector[1..];
        string src = RepositoryRoot.Combine("src");
        List<string> found = [];
        foreach (string file in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories))
        {
            if (!(file.EndsWith(".razor", StringComparison.Ordinal) || file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".js", StringComparison.Ordinal))
                || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            if (Regex.IsMatch(File.ReadAllText(file), @"(?<![\w-])" + Regex.Escape(token) + @"(?![\w-])", RegexOptions.None, TimeSpan.FromSeconds(10)))
            {
                found.Add(Path.GetRelativePath(src, file));
            }
        }

        found.Should().BeEmpty();
    }

    /// <summary>The count's base comes after the chip family and before the popover in section 27, and before the rule of every class that rides on it: a rider says only its layout.</summary>
    [Fact]
    public void The_count_base_comes_before_the_rule_of_every_class_that_rides_on_it()
    {
        string css = Css.Value;
        int popover = FirstRuleIndex(css, ".ms-popover");
        int lastChip = ChipBaseSelectors.Max(selector => FirstRuleIndex(css, selector));

        foreach (string selector in CountSelectors)
        {
            int at = FirstRuleIndex(css, selector);
            at.Should().BeGreaterThan(lastChip, selector + " follows the chip family in section 27");
            at.Should().BeLessThan(popover, selector + " is in section 27, before the popover");
        }

        FirstRuleIndex(css, ".ms-nav-badge").Should().BeGreaterThan(FirstRuleIndex(css, ".ms-count-dot"), "the rider's rule is after every rule of the base");
    }

    /// <summary>No section after 27 re-declares a count selector.</summary>
    [Fact]
    public void No_later_section_re_declares_a_count_selector()
    {
        foreach (string selector in CountSelectors)
        {
            Matches(selector).Should().HaveCount(1, selector + " is one rule: a page class rides on the base and does not repeat it (D26)");
        }
    }
}
