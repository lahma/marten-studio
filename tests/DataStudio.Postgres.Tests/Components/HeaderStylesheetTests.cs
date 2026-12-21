using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// 1.2-HEADER's stylesheet section: the environment badge is the chip in the tone of its kind (Production the danger token, Staging the
/// warning token, Development the success token) and this section holds what the chip cannot say (its dot, its cap, the phone order), every rule is its own,
/// and no colour is a literal (hard rule 3).
/// </summary>
public partial class HeaderStylesheetTests
{
    private const string Stylesheet = "src/DataStudio/wwwroot/css/studio.css";

    private const string Header = "/* ===== 1.2-HEADER ";

    private static string Section()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine([.. Stylesheet.Split('/')]));
        int start = css.IndexOf(Header, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("/* ===== ", start + Header.Length, StringComparison.Ordinal);
        return next < 0 ? css[start..] : css[start..next];
    }

    private static string Rule(string section, string selector)
    {
        Match match = Regex.Match(section, Regex.Escape(selector) + @"\s*\{(?<body>[^}]*)\}", RegexOptions.None, TimeSpan.FromSeconds(5));
        match.Success.Should().BeTrue("the section has a rule for " + selector);
        return match.Groups["body"].Value;
    }

    /// <summary>The whole stylesheet: the chip's base and modifiers are in section 27, the environment badge's own rules in this section.</summary>
    private static string Stylesheet_()
    {
        return File.ReadAllText(RepositoryRoot.Combine([.. Stylesheet.Split('/')]));
    }

    /// <summary>The body of the one rule of <paramref name="css" /> whose selector is exactly <paramref name="selector" />, or <see langword="null" />.</summary>
    private static string? RuleOrNull(string css, string selector)
    {
        Match match = Regex.Match(css, @"(?m)^" + Regex.Escape(selector) + @"\s*\{(?<body>[^}]*)\}", RegexOptions.None, TimeSpan.FromSeconds(5));
        return match.Success ? match.Groups["body"].Value : null;
    }

    /// <summary>Every selector of the section, in any rule, selector list or at-rule block, that names <paramref name="kind" /> (a class, as a whole class name), comments removed.</summary>
    private static List<string> SelectorsNaming(string section, string kind)
    {
        string css = Regex.Replace(section, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline, TimeSpan.FromSeconds(5));
        List<string> found = [];
        foreach (Match rule in Regex.Matches(css, @"(?<selectors>[^{};]+)\{", RegexOptions.None, TimeSpan.FromSeconds(5)))
        {
            foreach (string candidate in rule.Groups["selectors"].Value.Split(','))
            {
                string selector = candidate.Trim();
                if (Regex.IsMatch(selector, Regex.Escape(kind) + @"(?![\w-])", RegexOptions.None, TimeSpan.FromSeconds(5)))
                {
                    found.Add(selector);
                }
            }
        }

        return found;
    }

    /// <summary>
    /// The environment badge is the chip (<c>ms-chip</c>) in the chip tone of its kind, and its own rules are the badge's residuals: the dot of its kind
    /// is this section's, the tone is the chip's, and Production is the danger token, Staging the warning token and Development the success token in both.
    /// </summary>
    [Theory]
    [InlineData(".ms-env-badge-production", "danger")]
    [InlineData(".ms-env-badge-staging", "warning")]
    [InlineData(".ms-env-badge-development", "success")]
    public void Each_kind_of_environment_is_drawn_in_its_tokens_colour(string selector, string token)
    {
        string section = Section();
        string css = Stylesheet_();

        Rule(section, selector + "::before").Should().Contain("var(--ms-color-" + token + ")");
        SelectorsNaming(section, selector).Should().OnlyContain(
            static x => x.EndsWith("::before", StringComparison.Ordinal),
            "the tone of " + selector + " is the chip's, set by the class the component gives the badge: only its dot is this section's, in whatever rule or list or block it is written");

        string tone = RuleOrNull(css, ".ms-chip-" + token) ?? throw new InvalidOperationException("The chip has no ." + "ms-chip-" + token + " tone.");
        tone.Should().Contain("border-color: var(--ms-color-" + token + ")").And.Contain("background: var(--ms-color-" + token + "-bg)");
    }

    /// <summary>
    /// A name that is none of the three is the chip as it is, and the badge's text is the plain chip's (task mczr: no chip keeps the page's own text colour): the section gives the
    /// badge no colour, no fill and no border of its own.
    /// </summary>
    [Fact]
    public void Any_other_name_is_neutral_and_the_badge_text_is_the_plain_chips()
    {
        string section = Section();
        string css = Stylesheet_();

        string badge = Rule(section, ".ms-env-badge");
        badge.Should().NotContain("color:").And.NotContain("background").And.NotContain("border");
        RuleOrNull(css, ".ms-chip-ink").Should().BeNull("the modifier is gone: a badge of no kind takes the plain chip's text colour");
        section.Should().NotContain(".ms-env-badge-other", "an unnamed kind adds no colour of its own");
    }

    /// <summary>The badge's dot, before its name: an 8 px circle that does not shrink, in the muted colour until its kind says another.</summary>
    [Fact]
    public void The_env_badge_draws_its_dot()
    {
        string dot = Rule(Section(), ".ms-env-badge::before");

        dot.Should().Contain("content: \"\"").And.Contain("width: 8px").And.Contain("height: 8px").And.Contain("flex: none")
            .And.Contain("border-radius: var(--ms-radius-full)").And.Contain("background: var(--ms-color-text-muted)");
    }

    /// <summary>The badge's own rule keeps what the chip cannot say: it does not shrink, is capped and cut with an ellipsis, is bolder and a taller line.</summary>
    [Fact]
    public void The_env_badge_keeps_only_what_the_chip_cannot_say()
    {
        string badge = Rule(Section(), ".ms-env-badge");
        List<string> names = [.. Regex.Matches(badge, @"(?:^|;)\s*(?<p>[a-z-]+)\s*:", RegexOptions.None, TimeSpan.FromSeconds(5)).Select(static x => x.Groups["p"].Value)];
        names.Sort(StringComparer.Ordinal);

        names.Should().Equal("flex-shrink", "font-weight", "line-height", "max-width", "overflow", "text-overflow");

        Rule(Section(), ".ms-header .ms-env-badge").Should().Contain("order: 2").And.Contain("margin-right: auto");
    }

    [Fact]
    public void Every_selector_in_the_section_is_its_own_and_no_colour_is_a_literal()
    {
        string section = Section();

        IEnumerable<string> selectors = section
            .Split('\n')
            .Select(static x => x.Trim())
            .Where(static x => x.EndsWith('{') && !x.StartsWith('@'))
            .SelectMany(static x => x.TrimEnd('{').Split(','))
            .Select(static x => x.Trim())
            .Where(static x => x.Length > 0);

        selectors.Should().NotBeEmpty().And.OnlyContain(
            static x => x.StartsWith(".ms-env-badge", StringComparison.Ordinal)
                || x.StartsWith(".ms-back-link", StringComparison.Ordinal)
                || x.StartsWith(".ms-copy-link", StringComparison.Ordinal)
                || x.StartsWith(".ms-chip-word", StringComparison.Ordinal)
                || x.StartsWith(".ms-header .ms-env-badge", StringComparison.Ordinal)
                || x.StartsWith(".ms-header .ms-header-right", StringComparison.Ordinal)
                || x.StartsWith(".ms-header .ms-scope-selector", StringComparison.Ordinal)
                || x == ".ms-header" || x == ".ms-header-left",
            "HEADER adds its own rules and re-declares only the header's own (the phone layout), on purpose (D26)");

        HexColour().IsMatch(section).Should().BeFalse("colours come from the tokens (hard rule 3)");
    }

    [GeneratedRegex("#[0-9a-fA-F]{3,8}\\b")]
    private static partial Regex HexColour();
}
