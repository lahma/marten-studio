using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// D56: the studio's own typeface, palette and mark. The palette is measured where it is declared: every check reads the token values out of the
/// theme blocks of the stylesheet, so a palette change moves the numbers and a value that fails is a failing test, never a fixed colour written here.
/// </summary>
public partial class StylesheetTests
{
    /// <summary>The colour tokens a theme declares.</summary>
    private static readonly string[] ColorTokens =
    [
        "primary", "primary-hover", "primary-light", "secondary", "secondary-hover",
        "bg", "surface", "surface-hover", "surface-alt", "border", "border-strong",
        "text", "text-secondary", "text-muted", "text-inverse",
        "success", "success-bg", "warning", "warning-bg", "danger", "danger-bg", "danger-hover",
        "info", "info-bg", "executing", "executing-bg",
    ];

    /// <summary>
    /// The colour tokens of each way the stylesheet spells a theme, the later declaration winning as it does in the browser: the light system
    /// (<c>:root</c>, and the <c>not all and (prefers-color-scheme: dark)</c> overrides), the dark system (<c>@media (prefers-color-scheme: dark)</c>), and the
    /// explicit <c>data-theme</c> choices.
    /// </summary>
    private static Dictionary<string, Dictionary<string, string>> ThemeTokens()
    {
        Dictionary<string, Dictionary<string, string>> found = new(StringComparer.Ordinal)
        {
            ["light-system"] = new(StringComparer.Ordinal),
            ["dark-system"] = new(StringComparer.Ordinal),
            ["light-explicit"] = new(StringComparer.Ordinal),
            ["dark-explicit"] = new(StringComparer.Ordinal),
        };

        List<string> stack = [];
        StringBuilder buffer = new();

        foreach (char c in Css.Value)
        {
            switch (c)
            {
                case '{':
                    stack.Add(Regex.Replace(buffer.ToString().Trim(), @"\s+", " ", RegexOptions.None, TimeSpan.FromSeconds(5)));
                    buffer.Clear();
                    break;
                case '}':
                    stack.RemoveAt(stack.Count - 1);
                    buffer.Clear();
                    break;
                case ';':
                    string key = string.Join(" > ", stack) switch
                    {
                        ":root" or "@media not all and (prefers-color-scheme: dark) > :root" => "light-system",
                        "@media (prefers-color-scheme: dark) > :root" => "dark-system",
                        ".ms-studio[data-theme=\"light\"]" => "light-explicit",
                        ".ms-studio[data-theme=\"dark\"]" => "dark-explicit",
                        _ => string.Empty,
                    };
                    Match declaration = Regex.Match(buffer.ToString(), @"^\s*--ms-(?<kind>color|json)-(?<name>[a-z-]+)\s*:\s*(?<value>#[0-9a-fA-F]{6})\s*$", RegexOptions.None, TimeSpan.FromSeconds(5));
                    if (!declaration.Success)
                    {
                        RefuseWhatThisDoesNotParse(string.Join(" > ", stack), buffer.ToString());
                    }
                    else if (key.Length == 0 && declaration.Groups["kind"].Value == "color")
                    {
                        throw new InvalidOperationException($"'{buffer.ToString().Trim()}' is a colour token declared in '{string.Join(" > ", stack)}', a form of theme block this test does not parse: teach ThemeTokens the block, or the contrast tests would skip it.");
                    }

                    if (key.Length > 0 && declaration.Success)
                    {
                        string name = declaration.Groups["kind"].Value == "json" ? "json-" + declaration.Groups["name"].Value : declaration.Groups["name"].Value;
                        found[key][name] = declaration.Groups["value"].Value.ToLowerInvariant();
                    }

                    buffer.Clear();
                    break;
                default:
                    buffer.Append(c);
                    break;
            }
        }

        return found;
    }

    /// <summary>
    /// A colour token is read only as a six-digit hex in a theme block it knows. A <c>--ms-color-*</c> value in any other form (a <c>var()</c>, a colour function, a shorter or longer hex) is refused,
    /// not skipped: a contrast test that silently measured nothing for such a token would pass on the one colour no one had measured. The JSON toolkit's colours are held to the same rule where they
    /// look like a colour (its lengths, <c>--ms-json-indent</c> and the like, are not colours).
    /// </summary>
    private static void RefuseWhatThisDoesNotParse(string context, string declaration)
    {
        Match colour = Regex.Match(declaration, @"^\s*(?<name>--ms-(?:color|json)-[a-z-]+)\s*:\s*(?<value>.+?)\s*$", RegexOptions.Singleline, TimeSpan.FromSeconds(5));
        if (!colour.Success)
        {
            return;
        }

        string name = colour.Groups["name"].Value;
        string value = colour.Groups["value"].Value;
        bool looksLikeAColour = name.StartsWith("--ms-color-", StringComparison.Ordinal) || Regex.IsMatch(value, @"^(#|rgb|hsl|oklch|oklab|color|var\()", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(5));
        if (looksLikeAColour)
        {
            throw new InvalidOperationException($"{name}: {value} (in '{context}') is a colour in a form this test does not parse (a six-digit hex): teach ThemeTokens the form, or the contrast tests would skip it.");
        }
    }

    /// <summary>
    /// What the browser draws itself (a scrollbar, a date field's button) follows the theme (#306): the system's by default and the explicit choice over it. Both are declared on the document, whose
    /// scrollbar is the window's. The document's text colour is fixed, because Blazor's reconnect dialog is white in both themes and takes its text from the document.
    /// </summary>
    [Fact]
    public void The_document_declares_the_color_scheme_of_each_theme_and_a_fixed_text_color()
    {
        string document = Matches(":root")[0];
        document.Should().Contain("color-scheme: light dark;").And.MatchRegex(@"(?m)^\s*color: #000000;");

        Declaration(":root:has(.ms-studio[data-theme=\"light\"])", "color-scheme").Should().Be("light");
        Declaration(":root:has(.ms-studio[data-theme=\"dark\"])", "color-scheme").Should().Be("dark");
    }

    /// <summary>A collapsible card's header on Configuration is a button, and a button's own border is a bevel the dark scheme draws white: the header has its bottom line only.</summary>
    [Fact]
    public void A_configuration_cards_header_draws_no_border_of_the_browsers()
    {
        Declaration(".ms-config-card-header", "border").Should().Be("0");
        Declaration(".ms-config-card-header", "border-bottom").Should().Be("1px solid var(--ms-color-border)");
    }

    /// <summary>The pairs the studio draws, with the contrast each needs: 4.5:1 for text, 3:1 for the edge of a tile or a control (WCAG 2.2 1.4.3 and 1.4.11).</summary>
    private static IEnumerable<(string Label, string Foreground, string Background, double Minimum)> BrandPairs()
    {
        foreach (string foreground in new[] { "text", "text-secondary", "text-muted" })
        {
            foreach (string background in new[] { "bg", "surface", "surface-alt", "surface-hover" })
            {
                yield return ($"{foreground} on {background}", foreground, background, 4.5);
            }
        }

        yield return ("accent as text on surface", "primary", "surface", 4.5);
        yield return ("accent as text on the page", "primary", "bg", 4.5);
        yield return ("accent on its tint", "primary", "primary-light", 4.5);
        yield return ("button text on the accent", "text-inverse", "primary", 4.5);
        yield return ("button text on the hovered accent", "text-inverse", "primary-hover", 4.5);
        yield return ("accent as an edge on surface", "primary", "surface", 3);

        foreach (string status in new[] { "success", "info", "warning", "danger", "executing" })
        {
            yield return ($"{status} as text on surface", status, "surface", 4.5);
            yield return ($"{status} as text on its notice", status, status + "-bg", 4.5);
            yield return ($"{status} as an edge on surface", status, "surface", 3);
        }

        yield return ("button and badge text on the danger fill", "text-inverse", "danger", 4.5);
        yield return ("badge text on the warning fill", "text-inverse", "warning", 4.5);
        yield return ("control edge on surface", "border-strong", "surface", 3);

        // The text of a selected row (.ms-doc-row-selected, .ms-plan-row-selected, .ms-k-anchor-row) is drawn on the accent's tint.
        foreach (string foreground in new[] { "text", "text-secondary", "text-muted", "primary" })
        {
            yield return ($"{foreground} on the selected row", foreground, "primary-light", 4.5);
        }

        // The JSON viewer's syntax colours on the surface, the hovered row and the focused row, and its gutter and badge.
        foreach (string syntax in new[] { "key", "string", "number", "boolean", "null", "punct", "brace", "date", "guid", "url", "binary" })
        {
            foreach (string row in new[] { "surface", "json-row-hover", "json-row-focus" })
            {
                yield return ($"JSON {syntax} on {row}", "json-" + syntax, row, 4.5);
            }
        }

        foreach (string row in new[] { "json-gutter-bg", "json-row-hover", "json-row-focus" })
        {
            yield return ($"JSON gutter text on {row}", "json-gutter-text", row, 4.5);
        }

        yield return ("JSON badge text on its badge", "json-badge-text", "json-badge-bg", 4.5);
        yield return ("JSON search hit text on its mark", "json-hit-text", "json-hit-bg", 4.5);
    }

    /// <summary>Every theme declares every colour token, and the system spelling and the explicit spelling of a theme say the same thing.</summary>
    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void The_two_spellings_of_a_theme_declare_every_colour_token_alike(string theme)
    {
        Dictionary<string, Dictionary<string, string>> tokens = ThemeTokens();

        tokens[theme + "-system"].Keys.Should().Contain(ColorTokens, "the {0} theme's system spelling declares the whole palette", theme);
        tokens[theme + "-explicit"].Keys.Should().Contain(ColorTokens, "the {0} theme's explicit spelling declares the whole palette", theme);
        tokens[theme + "-system"].Keys.Should().BeEquivalentTo(tokens[theme + "-explicit"].Keys, "both spellings declare the same tokens, the JSON viewer's among them");

        foreach (string token in tokens[theme + "-explicit"].Keys)
        {
            tokens[theme + "-system"][token].Should().Be(tokens[theme + "-explicit"][token], "--ms-*-{0} must be one colour however the {1} theme is reached", token, theme);
        }
    }

    /// <summary>Every text pair of the palette is at least 4.5:1 and every edge at least 3:1, measured on the values the theme block declares.</summary>
    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Every_pair_of_the_palette_has_the_contrast_it_needs_in_the_theme(string theme)
    {
        Dictionary<string, string> tokens = ThemeTokens()[theme + "-explicit"];

        List<string> failing = [];
        foreach ((string label, string foreground, string background, double minimum) in BrandPairs())
        {
            double ratio = ContrastRatio(tokens[foreground], tokens[background]);
            if (ratio < minimum)
            {
                failing.Add($"{label}: {tokens[foreground]} on {tokens[background]} is {ratio:0.00}:1, needs {minimum}:1");
            }
        }

        failing.Should().BeEmpty("the {0} theme's palette is measured as it is declared", theme);
    }

    /// <summary>The text on a refused menu item and on a stat tile is measured on the tokens, in both themes.</summary>
    [Theory]
    [InlineData("light", "text-secondary", "surface")]
    [InlineData("dark", "text-secondary", "surface")]
    [InlineData("light", "text", "surface-hover")]
    [InlineData("dark", "text", "surface-hover")]
    [InlineData("light", "text", "surface")]
    [InlineData("dark", "text", "surface")]
    public void The_text_of_a_menu_item_and_of_a_stat_tile_has_the_contrast_the_tokens_give_it(string theme, string foreground, string background)
    {
        Dictionary<string, string> tokens = ThemeTokens()[theme + "-explicit"];

        ContrastRatio(tokens[foreground], tokens[background]).Should().BeGreaterThanOrEqualTo(4.5, "WCAG AA for normal text, in the {0} theme", theme);
    }

    /// <summary>
    /// Each <c>@font-face</c> names a file the package ships, and the package ships nothing else but the licence: the sans weights are exactly the
    /// ones <c>--ms-font-weight-*</c> and the stylesheet's literal weights use, and no source is anywhere but the package.
    /// </summary>
    [Fact]
    public void The_fonts_shipped_are_the_faces_declared_and_the_weights_used()
    {
        string css = Css.Value;
        string fonts = RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "fonts");

        List<(string Family, string Style, int Weight, string Path)> faces = [.. Regex.Matches(
                css,
                @"@font-face\s*\{\s*font-family:\s*""(?<family>[^""]+)"";\s*font-style:\s*(?<style>\w+);\s*font-weight:\s*(?<weight>\d+);[^}]*?src:\s*url\(""(?<path>[^""]+)""\)",
                RegexOptions.None,
                TimeSpan.FromSeconds(5))
            .Select(static m => (m.Groups["family"].Value, m.Groups["style"].Value, int.Parse(m.Groups["weight"].Value, CultureInfo.InvariantCulture), m.Groups["path"].Value))];
        faces.Should().HaveCount(7, "four sans weights and the sans italic, and two mono weights");
        faces.Select(static x => x.Path).Should().OnlyContain(static path => path.StartsWith("../fonts/", StringComparison.Ordinal) && path.EndsWith("-Latin1.woff2", StringComparison.Ordinal),
            "relative to the stylesheet, so they resolve under _content/DataStudio/ at the mount and its mirror, IBM's own split Latin1 files, and no CDN");

        string[] shipped = [.. Directory.GetFiles(fonts).Select(static x => Path.GetFileName(x)).Order(StringComparer.Ordinal)];
        shipped.Should().BeEquivalentTo([.. faces.Select(static x => x.Path["../fonts/".Length..]), "OFL.txt"]);

        // The weights the stylesheet asks of the UI face: the tokens' own values and the literals.
        Dictionary<string, int> named = Regex.Matches(css, @"--ms-font-weight-(?<name>[a-z]+):\s*(?<value>\d+);", RegexOptions.None, TimeSpan.FromSeconds(5))
            .ToDictionary(static m => m.Groups["name"].Value, static m => int.Parse(m.Groups["value"].Value, CultureInfo.InvariantCulture), StringComparer.Ordinal);
        HashSet<int> used = [];
        foreach (Match match in Regex.Matches(css, @"font-weight:\s*(?:(?<literal>\d{3})|var\(--ms-font-weight-(?<name>[a-z]+))", RegexOptions.None, TimeSpan.FromSeconds(5)))
        {
            used.Add(match.Groups["literal"].Success ? int.Parse(match.Groups["literal"].Value, CultureInfo.InvariantCulture) : named[match.Groups["name"].Value]);
        }

        HashSet<int> sans = [.. faces.Where(static x => x.Family == "IBM Plex Sans" && x.Style == "normal").Select(static x => x.Weight)];
        sans.Should().BeEquivalentTo(used, "the UI face ships the weights the stylesheet uses, no more and no fewer");
        faces.Should().Contain(static x => x.Family == "IBM Plex Sans" && x.Style == "italic" && x.Weight == 400, "the stylesheet's italic rules would otherwise be synthesized");

        Regex.IsMatch(css, @"url\(\s*[""']?(?:https?:)?//|@import", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().BeFalse("nothing is fetched from anywhere but the package");
        Declaration(":root", "--ms-font-family", FirstRoot(css)).Should().StartWith("\"IBM Plex Sans\", ", "the system stack stays behind it as the fallback").And.Contain("sans-serif");
        Declaration(":root", "--ms-font-mono", FirstRoot(css)).Should().StartWith("\"IBM Plex Mono\", ").And.EndWith("monospace");
    }

    /// <summary>The licence beside the fonts is the SIL Open Font License 1.1 with IBM's copyright line.</summary>
    [Fact]
    public void The_licence_beside_the_fonts_is_the_Open_Font_License_with_IBMs_copyright()
    {
        string licence = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "fonts", "OFL.txt"));

        licence.Should().Contain("Copyright © 2017 IBM Corp. with Reserved Font Name \"Plex\"");
        licence.Should().Contain("SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007");
    }

    /// <summary>The mark is three hand-drawn shapes in the shell, drawn by the rail and the front page, with no image, no reference and no colour of its own.</summary>
    [Fact]
    public void The_mark_is_hand_drawn_in_the_shell_and_takes_its_colours_from_the_tokens()
    {
        string shared = RepositoryRoot.Combine("src", "DataStudio", "Components", "Shared");
        string mark = File.ReadAllText(Path.Combine(shared, "BrandMark.razor"));

        mark.Should().Contain("<rect").And.Contain("<path").And.NotContain("<image").And.NotContain("<use").And.NotContain("href").And.NotContain("fill=\"#").And.NotContain("stroke=\"#");
        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "Components", "Layout", "NavMenu.razor")).Should().Contain("<BrandMark Size=\"24\"");
        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "Components", "Pages", "Front.razor")).Should().Contain("<BrandMark");

        Declaration(".ms-brand-tile", "fill").Should().Be("var(--ms-color-primary)");
        Declaration(".ms-brand-d", "fill").Should().Be("var(--ms-color-text-inverse)");
    }

    /// <summary>The favicon is the same mark in the two themes' accent, drawn by the file's own style element.</summary>
    [Fact]
    public void The_favicon_is_the_mark_in_the_accent_of_both_themes()
    {
        string icon = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "favicon.svg"));
        Dictionary<string, Dictionary<string, string>> tokens = ThemeTokens();

        icon.Should().Contain(tokens["light-explicit"]["primary"]).And.Contain(tokens["light-explicit"]["text-inverse"]);
        icon.Should().Contain(tokens["dark-explicit"]["primary"]).And.Contain(tokens["dark-explicit"]["text-inverse"]);
        icon.Should().Contain("@media (prefers-color-scheme: dark)");
    }

    private static string FirstRoot(string css)
    {
        int start = css.IndexOf("\n:root {", StringComparison.Ordinal);
        return css[start..(css.IndexOf("\n}", start, StringComparison.Ordinal) + 2)];
    }
}
