using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-LOOK: how the tokens are used (D55), appended in cascade order (D26). Unlike the page sections it declares no class of its own: it
/// restyles classes the sheet already declares, on purpose, by source order, so the test that a section declares nothing an earlier one owns
/// is inverted here: every class it names is declared before it.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3LookHeader = "UX3-LOOK: how the tokens are used (D55)";

    private static readonly string[] HouseStyleHeadings =
    [
        ".ms-section > h2",
        ".ms-ovw-region-head > h2",
        ".ms-conn-compare-summary .ms-section-title",
    ];

    private static string Ux3LookSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3LookHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3Look()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3LookHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_LOOK_section_is_appended_once_after_UX3_CHROME()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3LookHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3ChromeHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3LookHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_look_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3LookSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
        Regex.IsMatch(section, @"\b(rgb|rgba|hsl|hsla)\(").Should().BeFalse("colours come from the tokens");
        section.Should().NotContain(":has(");
    }

    /// <summary>The inverse of the page sections' check: this section changes how the sheet's classes look, so it may only name classes that exist.</summary>
    [Fact]
    public void Every_class_the_look_section_names_is_declared_earlier_in_the_file()
    {
        string section = Ux3LookSection();
        string earlier = BeforeUx3Look();

        var classes = Regex.Matches(section, @"\.(?<name>ms-[A-Za-z0-9_-]+)", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Select(static m => m.Groups["name"].Value)
            .Distinct()
            .ToList();
        classes.Should().NotBeEmpty();

        foreach (string name in classes)
        {
            Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Should().BeTrue($"'.{name}' is only restyled here: a class this section invents would be a typo");
        }
    }

    /// <summary>Item 1: the table is the box; the section, the card and the scroll region around it draw none of their own.</summary>
    [Fact]
    public void A_section_a_card_and_a_scroll_region_draw_no_box_round_a_table()
    {
        string section = Ux3LookSection();

        foreach (string selector in new[] { ".ms-section", ".ms-config-card", ".ms-database-card" })
        {
            Declaration(selector, "border", section).Should().Be("0", selector + " has no border of its own");
            Declaration(selector, "border-radius", section).Should().Be("0");
        }

        Declaration(".ms-section", "box-shadow", section).Should().Be("none");
        Declaration(".ms-section", "padding", section).Should().Be("0");
        Declaration(".ms-table-wrap .ms-table", "border", section).Should().Be("0", "the scroll region keeps its border and the table inside it gives up its own");
        Matches(".ms-table-wrap", section).Should().BeEmpty("the scroll region's own border is untouched (D25)");
        Matches(".ms-table", section).Should().BeEmpty("the table keeps its border");
    }

    /// <summary>Item 2: a stripe three pixels wide or more is in a status colour that asks for attention, and never a decoration.</summary>
    [Fact]
    public void A_thick_stripe_in_the_look_section_is_for_a_warning_or_a_failure()
    {
        string section = Ux3LookSection();

        var stripes = Regex.Matches(
                section,
                @"border-(?<edge>left|top):\s*(?<width>\d+)px\s+solid\s+var\((?<colour>--[a-z-]+)\)",
                RegexOptions.None,
                TimeSpan.FromSeconds(5))
            .Select(static m => (Edge: m.Groups["edge"].Value, Width: int.Parse(m.Groups["width"].Value, System.Globalization.CultureInfo.InvariantCulture), Colour: m.Groups["colour"].Value))
            .Where(static s => s.Width >= 3)
            .ToList();

        stripes.Should().NotBeEmpty();
        stripes.Should().OnlyContain(
            static s => s.Colour == "--ms-color-danger" || s.Colour == "--ms-color-warning" || s.Colour == "--ms-stat-accent",
            "the primary, the info and the neutral colours are never a stripe, and neither is success");

        // The stat card's accent is the tone's own, and only a warning or an error tone gets the thick one.
        Declaration(".ms-stat-card", "border-top", section).Should().Be("1px solid var(--ms-color-border)");
        Declaration(".ms-stat-tile", "border-left", section).Should().Be("1px solid var(--ms-color-border)", "a neutral tile has no accent");
        Declaration(".ms-finding-row", "border-left", section).Should().Be("1px solid var(--ms-color-border)", "info and ok say so with their dot and word");
        Declaration(".ms-finding-critical", "border-left", section).Should().Be("4px solid var(--ms-color-danger)");
        Declaration(".ms-finding-warning", "border-left", section).Should().Be("4px solid var(--ms-color-warning)");
    }

    /// <summary>Item 3: what the sheet still uppercases, once the look section has had its say, is a column header or a house-style section heading.</summary>
    [Fact]
    public void Only_a_column_header_and_a_house_style_heading_are_uppercase()
    {
        string section = Ux3LookSection();
        string earlier = BeforeUx3Look();

        section.Should().NotContain("uppercase", "this section removes uppercase, it never adds it");

        HashSet<string> reset = [];
        foreach (Match match in RuleExpression().Matches(section))
        {
            if (match.Groups["body"].Value.Contains("text-transform: none", StringComparison.Ordinal))
            {
                foreach (string selector in match.Groups["selectors"].Value.Split(','))
                {
                    reset.Add(selector.Trim());
                }
            }
        }

        List<string> uppercase = [];
        foreach (Match match in RuleExpression().Matches(earlier))
        {
            if (!match.Groups["body"].Value.Contains("text-transform: uppercase", StringComparison.Ordinal))
            {
                continue;
            }

            uppercase.AddRange(match.Groups["selectors"].Value.Split(',').Select(static x => x.Trim()).Where(x => !reset.Contains(x)));
        }

        uppercase.Should().NotBeEmpty("the column headers are still uppercase");
        uppercase.Should().OnlyContain(
            static x => x.EndsWith("thead th", StringComparison.Ordinal)
                || x.EndsWith(".ms-table-header th", StringComparison.Ordinal)
                || HouseStyleHeadings.Contains(x),
            "uppercase is for column headers; the three headings that wear the section house style stay (ui.md D55), and the plan's report says if they should not");

        // A group's or a row's header names an identifier now and then, so it keeps its case.
        reset.Should().Contain(".ms-table tbody th").And.Contain(".ms-flow-group-row > th");
    }

    /// <summary>Item 4: labels, counts and status words take the UI font; identifiers and code keep the code font.</summary>
    [Fact]
    public void Status_words_labels_and_counts_take_the_ui_font_and_identifiers_keep_the_code_font()
    {
        string section = Ux3LookSection();

        string[] ui = [".ms-badge", ".ms-fact-value", ".ms-stat-tile-value", ".ms-stat-card-value", ".ms-tab-count", ".ms-menu-item-detail", ".ms-row-count"];
        foreach (string selector in ui)
        {
            Matches(selector, section).Should().HaveCount(1, selector + " is in the section's UI-font list");
        }

        Declaration(".ms-badge", "font-family", section).Should().Be("var(--ms-font-family)");
        Declaration(".ms-badge", "font-variant-numeric", section).Should().Be("tabular-nums");

        foreach (string selector in new[] { ".ms-id-text", ".ms-sql", ".ms-code", ".ms-json-tree", ".ms-mono", ".ms-table-cell-mono", ".ms-editor-input", ".ms-db-name", ".ms-health-code", ".ms-finding-code" })
        {
            Matches(selector, BeforeUx3Look()).Should().Contain(static x => x.Contains("--ms-font-mono", StringComparison.Ordinal), selector + " is an identifier or code");
            Matches(selector, section).Should().BeEmpty(selector + " keeps the code font");
        }
    }

    /// <summary>Item 5: a table row is 32 px, on one token pair the look section declares.</summary>
    [Fact]
    public void A_table_row_is_thirty_two_pixels()
    {
        string section = Ux3LookSection();

        Declaration(".ms-studio", "--ms-row-height", section).Should().Be("32px");
        Declaration(".ms-studio", "--ms-row-pad", section).Should().Be("3px");
        Declaration(".ms-table td", "padding-block", section).Should().Be("var(--ms-row-pad)");
        Declaration(".ms-table tbody tr", "height", section).Should().Be("var(--ms-row-height)");
        Declaration(".ms-list li", "min-height", section).Should().Be("var(--ms-row-height)");
    }

    /// <summary>
    /// Item 6: <c>ms-button</c> is the alias of <c>ms-btn</c>, with no markup renamed: wherever the sheet styles one of the three button classes
    /// (the button, its primary and its danger look), the same rule styles the other.
    /// </summary>
    [Fact]
    public void Ms_button_is_an_alias_of_ms_btn_in_every_rule_that_names_either()
    {
        const string family = @"\.ms-(btn|button)(?<variant>-primary|-danger)?(?![A-Za-z0-9_-])";

        List<string> missing = [];
        foreach (Match match in RuleExpression().Matches(Css.Value))
        {
            // A :not(.ms-btn) says what a rule leaves out, so it is not a use of the class.
            List<string> selectors = [.. match.Groups["selectors"].Value.Split(',').Select(static x => Regex.Replace(x.Trim(), @":not\([^)]*\)", string.Empty, RegexOptions.None, TimeSpan.FromSeconds(5)))];
            foreach (string selector in selectors)
            {
                Match named = Regex.Match(selector, family, RegexOptions.None, TimeSpan.FromSeconds(5));
                if (!named.Success)
                {
                    continue;
                }

                string other = named.Groups[1].Value == "btn" ? "button" : "btn";
                string twin = selector.Remove(named.Index, named.Length).Insert(named.Index, ".ms-" + other + named.Groups["variant"].Value);
                if (!selectors.Contains(twin))
                {
                    missing.Add(selector);
                }
            }
        }

        missing.Should().BeEmpty("every selector of a button class has its twin in the same rule");
    }

    /// <summary>Item 6, second half: a link in a list or a table underlines on hover, and a button that is a link does not.</summary>
    [Fact]
    public void A_link_in_a_list_or_a_table_underlines_on_hover_and_a_link_that_is_a_button_does_not()
    {
        string section = Ux3LookSection();

        string rule = Rule(".ms-table a:not(.ms-btn):not(.ms-button):hover", section);
        rule.Should().Contain("text-decoration: underline");
        Matches(".ms-list a:not(.ms-btn):not(.ms-button):hover", section).Should().HaveCount(1);
    }
}
