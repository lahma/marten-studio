using System.Globalization;
using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The two 1.1 contrast sections (1.1-UX-FIX-B for the dark theme, 1.1-UX-FIX-B2 for the light one): the values they
/// pin, where they are allowed to declare them, and that the ratios they claim are true.
/// </summary>
/// <remarks>
/// Where a custom property is declared matters as much as its value. A later bare <c>:root</c> would beat an earlier
/// system-dark one and bring the old grey back in dark mode without any value being wrong, so the tests read the
/// declarations by the section that owns them.
/// </remarks>
public partial class StylesheetTests
{
    private const string DarkMuted = "#8fa0a3";
    private const string LightMuted = "#556467";

    /// <summary>
    /// The dark values are pinned, in both spellings of "dark", and the section declares nothing for the light theme.
    /// </summary>
    [Fact]
    public void The_UX_FIX_B_section_pins_the_dark_values_and_declares_nothing_for_light()
    {
        string section = Section("1.1-UX-FIX-B Skip link");

        string systemDark = AtRuleBlock("@media (prefers-color-scheme: dark)", "--ms-color-text-muted: " + DarkMuted);
        Declaration(":root", "--ms-color-text-muted", systemDark).Should().Be(DarkMuted);

        Declaration(".ms-studio[data-theme=\"dark\"]", "--ms-color-text-muted", section).Should().Be(DarkMuted);

        Matches(":root", section).Should().ContainSingle(
            "the only :root in the section is the one inside the system-dark media block; a bare one would declare for light");
        systemDark.Should().Contain(":root");

        AllSelectors(section).Where(DeclaresFor("light")).Should().BeEmpty(
            "the light theme is the next section's, and a light selector here would be the dark section declaring for light");
    }

    /// <summary>
    /// The light values are declared for a light system and for the explicit light theme only, so dark stays as it was.
    /// </summary>
    [Fact]
    public void The_UX_FIX_B2_section_declares_the_light_values_for_light_only()
    {
        string section = Section("1.1-UX-FIX-B2 light-theme contrast");

        string lightSystem = AtRuleBlock("@media not all and (prefers-color-scheme: dark)", ":root");
        Declaration(":root", "--ms-color-text-muted", lightSystem).Should().Be(LightMuted);

        Declaration(".ms-studio[data-theme=\"light\"]", "--ms-color-text-muted", section).Should().Be(LightMuted);

        Matches(":root", section).Should().ContainSingle(
            "a bare :root here, later in the file than the system-dark one, would bring the old grey back in dark mode");
        lightSystem.Should().Contain(":root", "and the one it has is inside the not-dark media block");

        AllSelectors(section).Where(DeclaresFor("dark")).Should().BeEmpty(
            "nothing in the light section may declare for the dark theme");
        section.Should().NotContain(DarkMuted);
    }

    /// <summary>
    /// The two sections' own values (the muted text of each theme and the Connection page's advice badge) read the palette's tokens, so they are measured on
    /// the surfaces, the page and the notice they are drawn on, as the theme blocks declare them (D56; the sections' banners quote the slate values they replaced).
    /// </summary>
    [Theory]
    [InlineData("light", LightMuted, "text-muted")]
    [InlineData("dark", DarkMuted, "text-muted")]
    public void The_muted_text_the_sections_declare_is_the_palettes_and_is_readable_on_every_surface(string theme, string declared, string token)
    {
        Dictionary<string, string> tokens = ThemeTokens()[theme + "-explicit"];

        tokens[token].Should().Be(declared, "the section's override and the theme block say one colour");
        foreach (string surface in new[] { "bg", "surface", "surface-alt", "surface-hover" })
        {
            ContrastRatio(declared, tokens[surface]).Should().BeGreaterThanOrEqualTo(4.5, "muted text on {0} in the {1} theme, WCAG AA for normal text", surface, theme);
        }
    }

    /// <summary>
    /// The Connection page's advice badge has no override of its own in either theme (D56): it is the base rule's info colour on the info notice, and that pair
    /// is measured on the declared tokens in both themes.
    /// </summary>
    [Fact]
    public void The_advice_badge_is_the_info_colour_on_the_info_notice_in_both_themes()
    {
        Matches(".ms-conn-advice").Should().ContainSingle("the badge is drawn by its one rule; a theme override would be the contrast fix the palette made unnecessary");
        Declaration(".ms-conn-advice", "color").Should().Be("var(--ms-color-info)");
        Declaration(".ms-conn-advice", "background").Should().Be("var(--ms-color-info-bg)");
        Regex.Matches(Css.Value, @"\.ms-conn-advice(?![\w-])", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().HaveCount(3, "the rule and its hover and focus: no theme-scoped selector names the badge");

        Dictionary<string, Dictionary<string, string>> tokens = ThemeTokens();
        foreach (string theme in new[] { "light", "dark" })
        {
            ContrastRatio(tokens[theme + "-explicit"]["info"], tokens[theme + "-explicit"]["info-bg"]).Should().BeGreaterThanOrEqualTo(4.5, "the badge's text on its notice in the {0} theme", theme);
        }
    }

    /// <summary>The raw stylesheet from the section's banner to the next banner, comments removed.</summary>
    private static string Section(string heading)
    {
        string raw = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        int marker = raw.IndexOf("===== " + heading, StringComparison.Ordinal);
        marker.Should().BeGreaterThan(-1, "the section '{0}' must exist in {1}", heading, StylesheetPath);

        // The banner that holds the heading is the first one after its own opening; the next banner ends the section.
        int end = raw.IndexOf("\n/* =====", marker, StringComparison.Ordinal);
        int closing = raw.IndexOf("*/", marker, StringComparison.Ordinal);
        string body = raw[(closing + 2)..(end < 0 ? raw.Length : end)];

        return CommentExpression().Replace(body, string.Empty);
    }

    private static IEnumerable<string> AllSelectors(string source)
    {
        foreach (Match match in RuleExpression().Matches(source))
        {
            foreach (string candidate in SplitSelectors(match.Groups["selectors"].Value))
            {
                // `@position-try --ms-*` names a place for a popover and selects nothing.
                if (!candidate.Contains("position-try --ms-", StringComparison.Ordinal))
                {
                    yield return candidate.Trim();
                }
            }
        }
    }

    /// <summary>A selector that names the theme as a requirement rather than excluding it with <c>:not(...)</c>.</summary>
    private static Func<string, bool> DeclaresFor(string theme) => selector =>
        selector.Replace($":not([data-theme=\"{theme}\"])", string.Empty, StringComparison.Ordinal)
            .Contains($"[data-theme=\"{theme}\"]", StringComparison.Ordinal);

    private static double ContrastRatio(string foreground, string background)
    {
        double a = Luminance(foreground);
        double b = Luminance(background);

        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(string hex)
    {
        double Channel(int offset)
        {
            double value = int.Parse(hex.AsSpan(offset, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255d;

            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(1)) + (0.7152 * Channel(3)) + (0.0722 * Channel(5));
    }
}
