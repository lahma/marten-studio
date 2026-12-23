using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The chip family (#207): one base rule, <c>.ms-chip</c>, in section 27, and modifiers named <c>ms-chip-</c> and a word. The base is the one
/// exception to "appended" in D26: it and its modifiers are edited in place, in one early section, and a page's own classes ride on it from
/// later sections, so these tests hold the order (the base before everything that rides on it, found in the markup), what each modifier and each
/// rider declares, and that nothing re-declares the base.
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
        { ".ms-chip-muted", "color", "var(--ms-color-text-muted)" },
        { ".ms-chip-flat", "border-width", "0" },
        { ".ms-chip-square", "border-radius", "var(--ms-radius-sm)" },
        { ".ms-chip-mono", "font-family", "var(--ms-font-mono)" },
        { ".ms-chip-dashed", "border-style", "dashed" },
    };

    /// <summary>
    /// The classes that ride on the base and what their own rule keeps, as the sorted property names: what the base cannot say. A class whose
    /// rule grows a property the base already says fails here, which is how a duplicate of the base comes back.
    /// </summary>
    private static readonly (string Selector, string Properties)[] ChipRiderTable =
    [
        (".ms-k-chip", "cursor,margin"),
        (".ms-k-profile-chip", "flex-shrink"),
        (".ms-k-tail-chip", "max-width,overflow-wrap"),
        (".ms-k-tail-chip-live", "background,border-color"),
        (".ms-find-chip", "flex-shrink"),
        (".ms-query-json-chip", "appearance,cursor"),
        (".ms-plan-critical-flag", "border-color,color"),
        (".ms-follow-pill", "cursor,padding-inline,white-space"),
        (".ms-index-flag", "margin-right,white-space"),
        (".ms-index-flag-danger", "font-weight"),
        (".ms-verdict-badge", "font-weight,white-space"),
        (".ms-stores-chip", "font-weight"),
        (".ms-query-tab-count", "font-variant-numeric,margin-left"),
        (".ms-event-flag", "font-weight"),
        (".ms-drift-badge", "font-size,font-weight,line-height,padding-inline,white-space"),
        (".ms-db-badge", "cursor,font-family,gap"),
        (".ms-db-badge-kind", "cursor"),
        (".ms-env-badge", "flex-shrink,font-weight,max-width,overflow,text-overflow"),
    ];

    /// <summary>The theory rows of <see cref="ChipRiderTable" />.</summary>
    public static TheoryData<string, string> ChipRiderDeclarations
    {
        get
        {
            TheoryData<string, string> rows = [];
            foreach ((string selector, string properties) in ChipRiderTable)
            {
                rows.Add(selector, properties);
            }

            return rows;
        }
    }

    /// <summary>
    /// The base, the modifiers and the link rules of the interactive chip: each is one rule in the whole stylesheet, in the chip block of section 27.
    /// </summary>
    private static readonly string[] ChipBaseSelectors =
    [
        ".ms-chip",
        ".ms-chip-success", ".ms-chip-warning", ".ms-chip-danger", ".ms-chip-info", ".ms-chip-executing", ".ms-chip-accent",
        ".ms-chip-muted", ".ms-chip-flat", ".ms-chip-square", ".ms-chip-mono", ".ms-chip-dashed",
        ".ms-chip-interactive", ".ms-chip-interactive:hover", "a.ms-chip-interactive",
        ".ms-table td > a.ms-chip-interactive", ".ms-table td > a.ms-chip-interactive:hover",
        "a.ms-chip-interactive.ms-chip-interactive.ms-chip-interactive.ms-chip-interactive:hover",
        ".ms-chip-button",
    ];

    /// <summary>
    /// A chip's class set from C# code, which the markup scan cannot see. No <c>.cs</c> file sets one (<see cref="No_source_file_sets_a_chip_class_in_code" />
    /// says so); a class a component builds in its <c>@code</c> and that rides on the base is listed here, with the reason.
    /// </summary>
    private static readonly string[] ChipRidersSetInCode =
    [
        // The badge of a marked plan line: QueryPlanTree builds its nested lines in code.
        ".ms-query-plan-mark",
    ];

    /// <summary>Each tone sets the border, the fill and the text from one token pair, and nothing else.</summary>
    [Theory]
    [MemberData(nameof(ChipTones))]
    public void Each_chip_tone_sets_its_token_pair(string tone, string token, string fill)
    {
        string selector = ".ms-chip-" + tone;

        Declaration(selector, "border-color").Should().Be("var(--ms-color-" + token + ")");
        Declaration(selector, "background").Should().Be("var(--ms-color-" + fill + ")");
        Declaration(selector, "color").Should().Be("var(--ms-color-" + token + ")");
        RuleProperties(Rule(selector)).Should().Equal("background", "border-color", "color");
    }

    /// <summary>The modifiers that are not tones each set the one thing their name says, and nothing else.</summary>
    [Theory]
    [MemberData(nameof(ChipModifiers))]
    public void Each_chip_modifier_sets_one_thing(string selector, string property, string value)
    {
        Declaration(selector, property).Should().Be(value);
        RuleProperties(Rule(selector)).Should().Equal([property], selector + " sets one thing, so a chip can combine it with another without undoing it");
    }

    /// <summary>
    /// One border colour (task mczr, decision 1): the base's, <c>--ms-color-border-strong</c>, and every chip that has a rule of its own for its border says the same. A toned
    /// chip keeps its tone's border, which is a modifier's and not a rider's.
    /// </summary>
    [Theory]
    [InlineData(".ms-chip", "border")]
    [InlineData(".ms-event-meta-chip", "border")]
    [InlineData(".ms-graph-table-chip", "border")]
    [InlineData(".ms-holders-tag", "border")]
    public void A_chip_draws_its_outline_in_the_one_border_colour(string selector, string property)
    {
        // The holders' tag has a second rule, in a narrow-screen block, that sets no border; the rule that draws the outline is the one that declares it.
        string[] outlines = [.. Matches(selector).Where(static x => x.Contains("border:", StringComparison.Ordinal))];
        outlines.Should().ContainSingle(selector + " draws its outline in one rule");
        Regex.Match(outlines[0], @"(?m)^\s*" + property + @"\s*:\s*(?<v>[^;]+);", RegexOptions.None, TimeSpan.FromSeconds(5)).Groups["v"].Value.Should().Be("1px solid var(--ms-color-border-strong)");
    }

    /// <summary>
    /// One chip height per density (task mczr, decision 4): <c>--ms-chip-height</c> is 22 px and 20 px compact, beside the control height, and the base is a centred
    /// inline flex box with that <c>min-height</c> (a chip that wraps must not clip, so it is not <c>height</c>) and no vertical padding. <c>ms-event-chip</c>, which keeps
    /// its own hue, takes the same height in its own rule.
    /// </summary>
    [Fact]
    public void A_chip_has_one_height_a_density_and_the_base_takes_it_as_a_minimum()
    {
        Regex.Match(Matches(":root")[0], @"--ms-chip-height:\s*(?<v>[^;]+);", RegexOptions.None, TimeSpan.FromSeconds(5)).Groups["v"].Value.Should().Be("22px");
        Declaration(".ms-studio[data-density=\"compact\"]", "--ms-chip-height").Should().Be("20px");
        Declaration(".ms-studio[data-density=\"compact\"]", "--ms-control-height").Should().Be("28px", "the chip height sits beside the control height it stays clear of");

        Declaration(".ms-chip", "display").Should().Be("inline-flex");
        Declaration(".ms-chip", "align-items").Should().Be("center");
        Declaration(".ms-chip", "min-height").Should().Be("var(--ms-chip-height)");
        Declaration(".ms-chip", "padding").Should().Be("0 var(--ms-space-sm)", "no vertical padding: the height is the token's");
        RuleProperties(Rule(".ms-chip")).Should().NotContain(["height", "line-height", "padding-block"]);

        Declaration(".ms-drift-badge", "line-height").Should().Be("1.25", "13 px text at 1.25 is 16.25 px, which with the 2 px border is under the compact token, so the badge is the token's height like every chip");

        Declaration(".ms-event-chip", "min-height").Should().Be("var(--ms-chip-height)");
        Declaration(".ms-event-chip", "padding").Should().Be("0 var(--ms-space-sm)");
        RuleProperties(Rule(".ms-event-chip")).Should().NotContain(["height", "line-height"]);
    }

    /// <summary>
    /// A class that rides on the chip's base says nothing of its height: a residual that set a line height, a vertical padding or a block display only existed to keep the
    /// old height, and it is gone. (A rider's own rule is the one that names only it, so a context's rule, <c>.ms-plan-table-node .ms-chip</c>, is not one.)
    /// </summary>
    [Fact]
    public void No_chip_rider_sets_its_own_height()
    {
        string[] forbidden = ["height", "min-height", "max-height", "line-height", "padding", "padding-block", "padding-top", "padding-bottom"];
        List<string> offenders = [];
        foreach (string rider in ChipRidersInMarkup().Concat(ChipRiderTable.Select(static x => x.Selector)).Distinct(StringComparer.Ordinal))
        {
            foreach (string rule in OwnRules(rider))
            {
                // The drift badge's text is a size larger than a chip's (13 px), which at the page's line height holds a compact chip open at 21.5 px: its line is 1.25, so that its one line is the token's height.
                string[] allowed = rider == ".ms-drift-badge" ? ["line-height"] : [];
                offenders.AddRange(RuleProperties(rule).Intersect(forbidden, StringComparer.Ordinal).Except(allowed, StringComparer.Ordinal).Select(x => rider + " " + x));
            }
        }

        offenders.Should().BeEmpty("the base's height is the chip's: a rider that sets one of these is a chip of another height");
    }

    /// <summary>
    /// A modifier that task mczr removed has no rule and is named by no markup, script or code: the chip it described takes the base's look. The classes stay out of
    /// the markup altogether (they are not hooks: no test selects them).
    /// </summary>
    [Theory]
    [InlineData(".ms-chip-quiet")]
    [InlineData(".ms-chip-ink")]
    [InlineData(".ms-chip-xs")]
    [InlineData(".ms-chip-sm")]
    public void A_removed_chip_modifier_has_no_rule_and_no_use(string selector)
    {
        Matches(selector).Should().BeEmpty(selector + " is gone");
        SourceFilesNaming(selector[1..]).Should().BeEmpty();
    }

    /// <summary>
    /// One tone recipe, the full tint (task mczr, decision 2): the text of a tone is the tone's own token, on the tone's own fill, and no chip keeps the page's text colour
    /// to stay readable. Each pair is measured on the values the theme blocks declare, in both spellings of both themes, against WCAG AA's 4.5:1 for small text, so a later
    /// palette change cannot make a tone unreadable. The plain chip, which an environment badge of no kind takes, is measured as well.
    /// </summary>
    [Theory]
    [InlineData("success")]
    [InlineData("warning")]
    [InlineData("danger")]
    [InlineData("info")]
    [InlineData("executing")]
    [InlineData("accent")]
    [InlineData("plain")]
    [InlineData("muted")]
    [InlineData("hover")]
    public void A_chips_text_is_readable_on_its_own_fill_in_every_theme(string tone)
    {
        // The plain chip draws its own pair; a tone draws its pair; muted is a text colour on the plain chip's fill; the hovered interactive chip draws the hover fill and its text.
        (string textSelector, string fillSelector) = tone switch
        {
            "plain" => (".ms-chip", ".ms-chip"),
            "muted" => (".ms-chip-muted", ".ms-chip"),
            "hover" => (".ms-chip-interactive:hover", ".ms-chip-interactive:hover"),
            _ => (".ms-chip-" + tone, ".ms-chip-" + tone),
        };
        string text = Declaration(textSelector, "color");
        string fill = Declaration(fillSelector, "background");

        Dictionary<string, Dictionary<string, string>> themes = ThemeTokens();
        themes.Should().HaveCount(4);
        foreach ((string theme, Dictionary<string, string> tokens) in themes)
        {
            double ratio = ContrastRatio(ColorOf(text, tokens), ColorOf(fill, tokens));
            ratio.Should().BeGreaterThanOrEqualTo(4.5, "{0} on {1} in the {2} theme (a chip's text is small text)", text, fill, theme);
        }
    }

    /// <summary>
    /// The classes that ride on the chip and are spelled by an interpolation (<c>ms-k-profile-</c> and the profile's name), which the markup scan leaves out because a class that ends in a hyphen is an
    /// interpolation. They paint a fill, so they are measured with the riders that are found.
    /// </summary>
    private static readonly string[] ChipRidersSpelledByInterpolation = [".ms-k-profile-production", ".ms-k-profile-test"];

    /// <summary>
    /// A rider that paints (task mczr): a class that rides on the chip and says its own text colour or fill (the Kafka profile chip, the live tail chip, the plan's critical flag) draws a pair the
    /// tones' measure does not see, so each is measured as it is drawn: its own value where it has one and the chip's where it has not, on the plain chip and on each tone the markup puts it with.
    /// </summary>
    [Fact]
    public void A_rider_that_paints_is_readable_in_every_theme()
    {
        string[] riders = [.. ChipRidersInMarkup().Concat(ChipRiderTable.Select(static x => x.Selector)).Concat(ChipRidersSpelledByInterpolation).Distinct(StringComparer.Ordinal)];
        Dictionary<string, Dictionary<string, string>> themes = ThemeTokens();
        string plainText = Declaration(".ms-chip", "color");
        string plainFill = Declaration(".ms-chip", "background");
        List<string> measured = [];
        List<string> unreadable = [];

        foreach (string rider in riders)
        {
            foreach (string rule in OwnRules(rider))
            {
                string? text = ValueIn(rule, "color");
                string? fill = ValueIn(rule, "background") ?? ValueIn(rule, "background-color");
                if (text is null && fill is null)
                {
                    continue;
                }

                List<(string Base, string Text, string Fill)> bases = [("plain", plainText, plainFill)];
                bases.AddRange(TonesSeenWith(rider).Select(tone => (tone, Declaration(".ms-chip-" + tone, "color"), Declaration(".ms-chip-" + tone, "background"))));

                foreach ((string baseName, string baseText, string baseFill) in bases)
                {
                    measured.Add(rider + " on " + baseName);
                    foreach ((string theme, Dictionary<string, string> tokens) in themes)
                    {
                        double ratio = ContrastRatio(ColorOf(text ?? baseText, tokens), ColorOf(fill ?? baseFill, tokens));
                        if (ratio < 4.5)
                        {
                            unreadable.Add($"{rider} on {baseName} in {theme}: {text ?? baseText} on {fill ?? baseFill} is {ratio:0.00}");
                        }
                    }
                }
            }
        }

        measured.Select(static x => x.Split(" on ")[0]).Distinct(StringComparer.Ordinal).Should().Contain(
            [".ms-k-profile-production", ".ms-k-profile-test", ".ms-k-tail-chip-live", ".ms-plan-critical-flag"],
            "the scan finds the riders that paint; if it finds none, it is broken, not the stylesheet");
        unreadable.Should().BeEmpty("a rider's own colour or fill is small text on a fill, and 4.5:1 is the floor");
    }

    /// <summary>The value of <paramref name="property" /> in a rule, or <see langword="null" /> when it declares none.</summary>
    private static string? ValueIn(string rule, string property)
    {
        Match match = Regex.Match(rule, @"(?m)^\s*" + Regex.Escape(property) + @"\s*:\s*(?<v>[^;]+);", RegexOptions.None, TimeSpan.FromSeconds(5));
        return match.Success ? match.Groups["v"].Value.Trim() : null;
    }

    /// <summary>The tones the markup puts <paramref name="rider" /> with: the <c>ms-chip-</c> tones named in the same literal class attribute as the rider.</summary>
    private static List<string> TonesSeenWith(string rider)
    {
        string[] tones = ["success", "warning", "danger", "info", "executing", "accent"];
        HashSet<string> seen = new(StringComparer.Ordinal);
        string src = RepositoryRoot.Combine("src");
        foreach (string file in Directory.EnumerateFiles(src, "*.razor", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (string attribute in ClassAttributes(File.ReadAllText(file)))
            {
                string[] tokens = [.. Regex.Matches(attribute, @"(?<![\w-])ms-[a-z0-9][a-z0-9-]*", RegexOptions.None, TimeSpan.FromSeconds(5)).Select(static x => x.Value)];
                if (tokens.Contains(rider[1..], StringComparer.Ordinal))
                {
                    foreach (string tone in tones.Where(x => tokens.Contains("ms-chip-" + x, StringComparer.Ordinal)))
                    {
                        seen.Add(tone);
                    }
                }
            }
        }

        return [.. seen.Order(StringComparer.Ordinal)];
    }

    /// <summary>A colour as the tokens of one theme spell it: a <c>var(--ms-color-…)</c> of a six-digit hex token, or such a hex. A token that is a function is not read here, and is refused, not skipped.</summary>
    private static string ColorOf(string value, Dictionary<string, string> tokens)
    {
        Match reference = Regex.Match(value.Trim(), @"^var\(--ms-color-(?<name>[a-z-]+)\)$", RegexOptions.None, TimeSpan.FromSeconds(5));
        if (reference.Success)
        {
            return tokens.TryGetValue(reference.Groups["name"].Value, out string? hex)
                ? hex
                : throw new InvalidOperationException($"--ms-color-{reference.Groups["name"].Value} is not a six-digit hex token of this theme: teach this test the colour function it is written in.");
        }

        return Regex.IsMatch(value.Trim(), "^#[0-9a-fA-F]{6}$", RegexOptions.None, TimeSpan.FromSeconds(5))
            ? value.Trim()
            : throw new InvalidOperationException($"'{value}' is neither a token nor a six-digit hex.");
    }

    /// <summary>
    /// A badge is a chip (task mczr, decision 5): every element whose class carries <c>ms-badge</c> carries <c>ms-chip</c> and <c>ms-chip-flat</c> (a badge that has a rule
    /// for its border, <c>ms-referenced-notcounted</c>, is not flat), and the tone its hook names: warning is <c>-warning</c>, deleted is <c>-danger</c>, a tenant is <c>-info</c> in the
    /// code font and a subclass is the plain chip in the code font. The hooks have no rule (<see cref="A_class_whose_declarations_all_moved_to_the_base_has_no_rule" />). A class
    /// that a component builds in its code (the relationships' states) is read in the component's own test.
    /// </summary>
    [Fact]
    public void A_badge_is_a_chip_with_the_tone_its_hook_names()
    {
        (string Hook, string[] Classes)[] hooks =
        [
            ("ms-badge-warning", ["ms-chip-warning"]),
            ("ms-badge-deleted", ["ms-chip-danger"]),
            ("ms-badge-tenant", ["ms-chip-info", "ms-chip-mono"]),
            ("ms-badge-subclass", ["ms-chip-mono"]),
        ];

        List<string> problems = [];
        int seen = 0;
        string src = RepositoryRoot.Combine("src");
        foreach (string file in Directory.EnumerateFiles(src, "*.razor", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (string attribute in ClassAttributes(File.ReadAllText(file)))
            {
                string[] tokens = [.. Regex.Matches(attribute, @"(?<![\w-])ms-[a-z0-9][a-z0-9-]*", RegexOptions.None, TimeSpan.FromSeconds(5)).Select(static x => x.Value)];
                if (!tokens.Contains("ms-badge", StringComparer.Ordinal))
                {
                    continue;
                }

                seen++;
                string where = Path.GetRelativePath(src, file) + ": " + attribute;
                if (!tokens.Contains("ms-chip", StringComparer.Ordinal))
                {
                    problems.Add(where + " is not a chip");
                }
                else if (!tokens.Contains("ms-chip-flat", StringComparer.Ordinal) && !tokens.Contains("ms-referenced-notcounted", StringComparer.Ordinal))
                {
                    problems.Add(where + " is not flat");
                }

                foreach ((string hook, string[] classes) in hooks.Where(x => tokens.Contains(x.Hook, StringComparer.Ordinal)))
                {
                    problems.AddRange(classes.Where(x => !tokens.Contains(x, StringComparer.Ordinal)).Select(x => where + " names " + hook + " and lacks " + x));
                }
            }
        }

        seen.Should().BeGreaterThan(25, "the scan finds the badges the family took in (the markup scan is broken if it finds none)");
        problems.Should().BeEmpty();
    }

    /// <summary>The source files (markup, code and script, never <c>obj</c> or <c>bin</c>) that carry <paramref name="token" /> as a whole class name.</summary>
    private static List<string> SourceFilesNaming(string token)
    {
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

        return found;
    }

    /// <summary>The interactive chip is the pointer, the hover fill and the font a button would not inherit; a link in it is not underlined.</summary>
    [Fact]
    public void An_interactive_chip_has_a_pointer_a_hover_fill_and_the_page_font()
    {
        Declaration(".ms-chip-interactive", "cursor").Should().Be("pointer");
        Declaration(".ms-chip-interactive", "font-family").Should().Be("inherit", "a button does not inherit the page font on its own");
        RuleProperties(Rule(".ms-chip-interactive")).Should().Equal("cursor", "font-family");

        Declaration(".ms-chip-interactive:hover", "background").Should().Be("var(--ms-color-surface-hover)");
        Declaration(".ms-chip-interactive:hover", "color").Should().Be("var(--ms-color-text)");
        RuleProperties(Rule(".ms-chip-interactive:hover")).Should().Equal("background", "color");

        Declaration("a.ms-chip-interactive", "text-decoration").Should().Be("none");
        RuleProperties(Rule("a.ms-chip-interactive")).Should().Equal("text-decoration");
    }

    /// <summary>
    /// A link chip in a table cell keeps the chip's look. The shell's link rules (accent text, and an underline on hover) are more specific than
    /// the chip's, so the chip's link rules name the cell or repeat the class until they outweigh them.
    /// </summary>
    [Fact]
    public void A_link_chip_outweighs_the_link_rules_of_a_table()
    {
        Declaration(".ms-table td > a.ms-chip-interactive", "color").Should().Be("var(--ms-color-text-secondary)", "the chip's own text, not the table link's accent");
        Declaration(".ms-table td > a.ms-chip-interactive", "text-decoration").Should().Be("none");
        RuleProperties(Rule(".ms-table td > a.ms-chip-interactive")).Should().Equal("color", "text-decoration");

        Declaration(".ms-table td > a.ms-chip-interactive:hover", "color").Should().Be("var(--ms-color-text)", "the chip's hover colour");
        Declaration(".ms-table td > a.ms-chip-interactive:hover", "text-decoration").Should().Be("none");

        const string repeated = "a.ms-chip-interactive.ms-chip-interactive.ms-chip-interactive.ms-chip-interactive:hover";
        Declaration(repeated, "text-decoration").Should().Be("none");
        RuleProperties(Rule(repeated)).Should().Equal("text-decoration");

        string[] selectors = [.. Selectors()];
        string[] tableLinks = [".ms-table td > a", ".ms-table td > a:hover"];
        foreach (string link in tableLinks)
        {
            selectors.Should().Contain(link, "the rule the chip's link rule has to outweigh is there");
        }

        Specificity(".ms-table td > a.ms-chip-interactive").Should().BeGreaterThan(Specificity(".ms-table td > a"));
        Specificity(".ms-table td > a.ms-chip-interactive:hover").Should().BeGreaterThan(Specificity(".ms-table td > a:hover"));

        // UX3-LOOK 6 underlines a link on hover in a table, the document table, a key-value list, the configuration grid and a finding.
        string[] underlines = [.. selectors.Where(static x => x.EndsWith("a:not(.ms-btn):hover", StringComparison.Ordinal))];
        underlines.Should().NotBeEmpty("UX3-LOOK's underline on hover is what the repeated class outweighs");
        foreach (string underline in underlines)
        {
            Specificity(repeated).Should().BeGreaterThan(Specificity(underline), repeated + " outweighs " + underline);
        }
    }

    /// <summary>The capability chip's class stays as its hook and keeps only what belongs to the popover it opens.</summary>
    [Fact]
    public void The_capability_chip_keeps_only_the_anchor_of_its_popover()
    {
        Declaration(".ms-chip-button", "anchor-name").Should().Be("--ms-capability-anchor");
        RuleProperties(Rule(".ms-chip-button")).Should().Equal("anchor-name");
    }

    /// <summary>
    /// A rider keeps in its own rule what the base cannot say: a margin, a width, a pointer, a wrap the base forbids. The sorted property names of
    /// its own rule (the one that names only it) are the table above.
    /// </summary>
    [Theory]
    [MemberData(nameof(ChipRiderDeclarations))]
    public void A_chip_that_rides_on_the_base_keeps_only_what_the_base_cannot_say(string selector, string properties)
    {
        List<string> own = OwnRules(selector);

        own.Should().HaveCount(1, selector + " has one rule of its own (a rule of a list or of a page's context is another rule)");
        string.Join(',', RuleProperties(own[0])).Should().Be(properties);
    }

    /// <summary>
    /// A rider undoes the base where its old rule set nothing: the pill never set its wrapping, so it takes it from where it stands (<c>inherit</c>), which is the identity;
    /// <c>normal</c> would be a change inside a parent that does not wrap. The same holds for the flags and the verdict badge.
    /// </summary>
    [Theory]
    [InlineData(".ms-follow-pill")]
    [InlineData(".ms-index-flag")]
    [InlineData(".ms-verdict-badge")]
    [InlineData(".ms-drift-badge")]
    public void A_rider_that_never_set_its_wrapping_takes_it_from_where_it_stands(string selector)
    {
        Declaration(selector, "white-space").Should().Be("inherit");
    }

    /// <summary>A rule that only repeated the base, or that the later UI-font rule overrode, is gone; the class stays in the markup as a hook.</summary>
    [Theory]
    [InlineData(".ms-badge")]
    [InlineData(".ms-badge-deleted")]
    [InlineData(".ms-badge-tenant")]
    [InlineData(".ms-badge-subclass")]
    [InlineData(".ms-badge-warning")]
    [InlineData(".ms-referenced-notcounted")]
    [InlineData(".ms-shape-kind")]
    [InlineData(".ms-shape-kind-unreadable")]
    [InlineData(".ms-shape-kind-dropped")]
    [InlineData(".ms-shape-kind-respelled")]
    [InlineData(".ms-plan-chip")]
    [InlineData(".ms-maint-badge")]
    [InlineData(".ms-vector-chip")]
    [InlineData(".ms-index-flag-info")]
    [InlineData(".ms-index-flag-warn")]
    [InlineData(".ms-maint-badge-due")]
    [InlineData(".ms-maint-badge-behind")]
    [InlineData(".ms-maint-badge-off")]
    [InlineData(".ms-verdict-badge-green")]
    [InlineData(".ms-verdict-badge-amber")]
    [InlineData(".ms-verdict-badge-red")]
    [InlineData(".ms-stores-chip-ok")]
    [InlineData(".ms-stores-chip-muted")]
    [InlineData(".ms-event-flag-archived")]
    [InlineData(".ms-event-flag-skipped")]
    [InlineData(".ms-drift-badge-ok")]
    [InlineData(".ms-drift-badge-warn")]
    [InlineData(".ms-drift-badge-unknown")]
    [InlineData(".ms-db-badge-warning")]
    [InlineData(".ms-db-badge-key")]
    [InlineData(".ms-db-badge-temporal")]
    [InlineData(".ms-env-badge-production")]
    [InlineData(".ms-env-badge-staging")]
    [InlineData(".ms-env-badge-development")]
    public void A_class_whose_declarations_all_moved_to_the_base_has_no_rule(string selector)
    {
        Matches(selector).Should().BeEmpty(selector + " is a hook: the base says everything it said");
    }

    /// <summary>
    /// The base and its modifiers are declared once, in section 27 before the popover, and every class that rides on them comes after: a later
    /// section wins by source order (D26), which is what lets a rider keep its margin or its width. The riders are found in the markup: the other
    /// <c>ms-</c> classes, with a rule, on an element whose literal class attribute carries <c>ms-chip</c>.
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

        SortedSet<string> riders = ChipRidersInMarkup();
        riders.Should().Contain(
            [".ms-k-chip", ".ms-k-profile-chip", ".ms-k-tail-chip", ".ms-find-chip", ".ms-query-json-chip", ".ms-plan-critical-flag", ".ms-follow-pill"],
            "the scan of the markup finds the riders the family is made of; if it finds none, it is broken, not the stylesheet");

        foreach (string rider in riders.Concat(ChipRidersSetInCode).Concat(ChipRiderTable.Select(static x => x.Selector)))
        {
            int at = FirstRuleIndex(css, rider);
            if (at >= 0)
            {
                at.Should().BeGreaterThan(lastBase, rider + " rides on the base, so it comes after every rule of it");
            }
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

    /// <summary>
    /// No C# source names a chip or count class: the scan of the markup sees every rider only while the classes are written in it. A component that builds a
    /// chip's classes in code adds its riders to <see cref="ChipRidersSetInCode" /> instead.
    /// </summary>
    [Fact]
    public void No_source_file_sets_a_chip_class_in_code()
    {
        string src = RepositoryRoot.Combine("src");
        List<string> named = [];

        foreach (string file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            if (Regex.IsMatch(File.ReadAllText(file), @"""[^""\n]*\b(ms-chip|ms-count)\b", RegexOptions.None, TimeSpan.FromSeconds(10)))
            {
                named.Add(Path.GetRelativePath(src, file));
            }
        }

        named.Should().BeEmpty("a chip class built in code is not seen by the markup scan: list its riders in ChipRidersSetInCode");
    }

    /// <summary>
    /// The <c>.ms-</c> classes, with a rule in the stylesheet, that share an element with <c>ms-chip</c> in a literal class attribute of a component. An
    /// attribute is read up to its closing quote, past the quotes inside <c>@(...)</c>, and a class that ends in a hyphen (an interpolation) is left out.
    /// </summary>
    internal static SortedSet<string> ChipRidersInMarkup()
    {
        SortedSet<string> riders = new(StringComparer.Ordinal);
        string css = Css.Value;
        string src = RepositoryRoot.Combine("src");

        foreach (string file in Directory.EnumerateFiles(src, "*.razor", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (string attribute in ClassAttributes(File.ReadAllText(file)))
            {
                string[] tokens = [.. Regex.Matches(attribute, @"(?<![\w-])ms-[a-z0-9][a-z0-9-]*", RegexOptions.None, TimeSpan.FromSeconds(5)).Select(static x => x.Value).Where(static x => !x.EndsWith('-'))];

                if (!tokens.Contains("ms-chip", StringComparer.Ordinal))
                {
                    continue;
                }

                foreach (string token in tokens.Where(static x => x != "ms-chip" && !x.StartsWith("ms-chip-", StringComparison.Ordinal)))
                {
                    if (FirstRuleIndex(css, "." + token) >= 0)
                    {
                        riders.Add("." + token);
                    }
                }
            }
        }

        return riders;
    }

    /// <summary>The values of the literal <c>class="..."</c> attributes of a component, each read past the quotes inside an <c>@(...)</c> expression.</summary>
    private static IEnumerable<string> ClassAttributes(string text)
    {
        int at = 0;
        while ((at = text.IndexOf("class=\"", at, StringComparison.Ordinal)) >= 0)
        {
            int start = at + "class=\"".Length;
            int i = start;
            while (i < text.Length && text[i] != '"')
            {
                if (text[i] == '@' && i + 1 < text.Length && text[i + 1] == '(')
                {
                    int depth = 0;
                    for (i += 1; i < text.Length; i++)
                    {
                        if (text[i] == '"')
                        {
                            for (i++; i < text.Length && text[i] != '"'; i++)
                            {
                                if (text[i] == '\\')
                                {
                                    i++;
                                }
                            }
                        }
                        else if (text[i] == '(')
                        {
                            depth++;
                        }
                        else if (text[i] == ')' && --depth == 0)
                        {
                            break;
                        }
                    }
                }

                i++;
            }

            yield return text[start..Math.Min(i, text.Length)];
            at = i;
        }
    }

    /// <summary>The rule blocks whose selector list is exactly <paramref name="selector" />: not a list that also names others, not a context.</summary>
    private static List<string> OwnRules(string selector)
    {
        List<string> blocks = [];
        foreach (Match match in RuleExpression().Matches(Css.Value))
        {
            string[] list = [.. SplitSelectors(match.Groups["selectors"].Value).Select(static x => x.Trim()).Where(static x => x.Length > 0)];
            if (list.Length == 1 && string.Equals(list[0], selector, StringComparison.Ordinal))
            {
                blocks.Add(match.Value);
            }
        }

        return blocks;
    }

    /// <summary>The property names a rule declares, sorted: what is between its braces, one name before each colon at the start of a declaration.</summary>
    private static List<string> RuleProperties(string rule)
    {
        string body = rule[(rule.IndexOf('{', StringComparison.Ordinal) + 1)..rule.LastIndexOf('}')];
        List<string> names = [.. Regex.Matches(body, @"(?:^|;)\s*(?<p>[a-z-]+)\s*:", RegexOptions.None, TimeSpan.FromSeconds(5)).Select(static x => x.Groups["p"].Value)];
        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>The specificity of a selector as (ids, classes and pseudo-classes and attributes, elements and pseudo-elements); <c>:not()</c> counts its argument, <c>:where()</c> nothing.</summary>
    private static (int Ids, int Classes, int Types) Specificity(string selector)
    {
        string s = Regex.Replace(selector, @":where\([^)]*\)", string.Empty, RegexOptions.None, TimeSpan.FromSeconds(5));
        s = Regex.Replace(s, @":(?:not|is)\(([^)]*)\)", " $1 ", RegexOptions.None, TimeSpan.FromSeconds(5));

        int ids = Regex.Count(s, @"#[\w-]+", RegexOptions.None, TimeSpan.FromSeconds(5));
        int classes = Regex.Count(s, @"\.[\w-]+", RegexOptions.None, TimeSpan.FromSeconds(5))
            + Regex.Count(s, @"\[[^\]]*\]", RegexOptions.None, TimeSpan.FromSeconds(5))
            + Regex.Count(s, @"(?<!:):(?!:)[\w-]+", RegexOptions.None, TimeSpan.FromSeconds(5));
        int types = Regex.Count(s, @"::[\w-]+", RegexOptions.None, TimeSpan.FromSeconds(5))
            + Regex.Count(s, @"(?:^|[\s>+~])[a-zA-Z][\w-]*", RegexOptions.None, TimeSpan.FromSeconds(5));

        return (ids, classes, types);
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
