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
    public void The_UX3_LOOK_section_is_appended_once_after_UX3_BRAND_and_last()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        int look = css.IndexOf("/* ===== " + Ux3LookHeader + " ===== */", StringComparison.Ordinal);
        look.Should().BeGreaterThan(css.IndexOf(Ux3BrandBanner, StringComparison.Ordinal), "D26: LOOK is how the tokens are used and BRAND's are the values, so LOOK is appended after it and BRAND's value wins where they meet");
        css.Split("/* ===== " + Ux3LookHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
        css.IndexOf("\n/* =====", look + 10, StringComparison.Ordinal).Should().BeLessThan(0, "nothing is appended after it");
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

        // A marker class that markup wears in a class attribute and no earlier rule styled (an alias badge) is allowed: it exists, and this section is its first rule.
        string markup = string.Join(
            '\n',
            Directory.EnumerateFiles(RepositoryRoot.Combine("src"), "*.razor", SearchOption.AllDirectories)
                .Where(static x => !x.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .Select(File.ReadAllText));

        foreach (string name in classes)
        {
            bool declared = Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5))
                || Regex.IsMatch(markup, @"class\s*=\s*""[^""]*(?<![\w-])" + Regex.Escape(name) + @"(?![\w-])", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(5));
            declared.Should().BeTrue($"'.{name}' is only restyled here: a class this section invents would be a typo");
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

        // A stripe is a left or top edge three pixels wide or more, written as the shorthand or as a width and a colour of its own.
        List<(string Rule, int Width, string Colour)> stripes = [];
        foreach (Match match in RuleExpression().Matches(section))
        {
            string body = match.Groups["body"].Value;
            foreach (string edge in new[] { "left", "top" })
            {
                Match shorthand = Regex.Match(body, $@"border-{edge}:\s*(?<width>\d+)px\s+solid\s+var\((?<colour>--[a-z-]+)\)", RegexOptions.None, TimeSpan.FromSeconds(5));
                Match width = Regex.Match(body, $@"border-{edge}-width:\s*(?<width>\d+)px", RegexOptions.None, TimeSpan.FromSeconds(5));
                Match colour = Regex.Match(body, $@"border-{edge}-color:\s*var\((?<colour>--[a-z-]+)\)", RegexOptions.None, TimeSpan.FromSeconds(5));

                if (shorthand.Success)
                {
                    stripes.Add((match.Groups["selectors"].Value.Trim(), int.Parse(shorthand.Groups["width"].Value, System.Globalization.CultureInfo.InvariantCulture), shorthand.Groups["colour"].Value));
                }
                else if (width.Success && colour.Success)
                {
                    stripes.Add((match.Groups["selectors"].Value.Trim(), int.Parse(width.Groups["width"].Value, System.Globalization.CultureInfo.InvariantCulture), colour.Groups["colour"].Value));
                }
            }
        }

        stripes.Should().NotBeEmpty();
        stripes.Where(static s => s.Width >= 3).Should().OnlyContain(
            static s => s.Colour == "--ms-color-danger" || s.Colour == "--ms-color-warning",
            "the primary, the info and the neutral colours are never a stripe, and neither is success");

        // The look section draws no stripe for these: a longhand that recoloured a 3 px bar to the border colour would still be a bar.
        foreach (string selector in new[] { ".ms-search-strip.ms-verdict-green", ".ms-s2-chip-usable", ".ms-s2-chip-blocked", ".ms-blocking-chain-unrooted", ".ms-toast-info", ".ms-toast-success" })
        {
            Declaration(selector, "border-left-width", section).Should().Be("1px", selector + " is a hairline");
        }

        Declaration(".ms-row-note", "border-left", section).Should().Be("0", "a note is a tinted box, not a stripe");

        // A Kafka note is a hairline box; only its warning variant is a bar, and it is set after the note so it wins.
        Declaration(".ms-k-note", "border-left-width", section).Should().Be("1px");
        Declaration(".ms-k-note-warning", "border-left-width", section).Should().Be("3px");
        section.IndexOf(".ms-k-note-warning {", StringComparison.Ordinal).Should().BeGreaterThan(section.IndexOf(".ms-k-note {", StringComparison.Ordinal));

        Declaration(".ms-stat-tile", "border-left", section).Should().Be("1px solid var(--ms-color-border)", "a neutral tile has no accent");
        Declaration(".ms-finding-row", "border-left", section).Should().Be("1px solid var(--ms-color-border)", "info and ok say so with their dot and word");
        Declaration(".ms-finding-critical", "border-left", section).Should().Be("4px solid var(--ms-color-danger)");
        Declaration(".ms-finding-warning", "border-left", section).Should().Be("4px solid var(--ms-color-warning)");
    }

    /// <summary>Item 3: what the sheet still uppercases, once the look section has had its say, is a column header.</summary>
    [Fact]
    public void Only_a_column_header_is_uppercase()
    {
        string section = Ux3LookSection();
        string earlier = BeforeUx3Look();

        section.Should().NotContain("uppercase", "this section removes uppercase, it never adds it");

        HashSet<string> reset = [];
        foreach (Match match in RuleExpression().Matches(section))
        {
            if (match.Groups["body"].Value.Contains("text-transform: none", StringComparison.Ordinal))
            {
                foreach (string selector in SplitSelectors(match.Groups["selectors"].Value))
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

            uppercase.AddRange(SplitSelectors(match.Groups["selectors"].Value).Select(static x => x.Trim()).Where(x => !reset.Contains(x)));
        }

        uppercase.Should().NotBeEmpty("the column headers are still uppercase");
        uppercase.Should().OnlyContain(
            static x => x.EndsWith("thead th", StringComparison.Ordinal) || x.EndsWith(".ms-table-header th", StringComparison.Ordinal),
            "uppercase is for column headers; the section headings are sentence case too");

        // A group's or a row's header names an identifier now and then, so it keeps its case.
        reset.Should().Contain(".ms-table tbody th").And.Contain(".ms-flow-group-row > th").And.Contain(".ms-query-grid thead th").And.Contain(".ms-doc-table thead th");

        // The section headings are sentence case at the source (the grey and the hairline stay).
        foreach (string heading in new[] { ".ms-section > h2", ".ms-ovw-region-head > h2", ".ms-conn-compare-summary .ms-section-title" })
        {
            Matches(heading, earlier).Should().OnlyContain(static x => !x.Contains("text-transform", StringComparison.Ordinal), heading);
        }
    }

    /// <summary>Item 4: labels, counts and status words take the UI font; identifiers and code keep the code font.</summary>
    [Fact]
    public void Status_words_labels_and_counts_take_the_ui_font_and_identifiers_keep_the_code_font()
    {
        string section = Ux3LookSection();

        string[] ui = [".ms-fact-value", ".ms-stat-tile-value", ".ms-tab-count", ".ms-menu-item-detail", ".ms-row-count"];
        foreach (string selector in ui)
        {
            Matches(selector, section).Should().HaveCount(1, selector + " is in the section's UI-font list");
        }

        // A badge is a chip (task mczr): it has no font rule of its own, and the one that names something (a tenant, a subclass, an alias) is ms-chip-mono, which is the chip's.
        foreach (string selector in new[] { ".ms-badge", ".ms-badge-tenant", ".ms-shard-tenant", ".ms-badge-subclass", ".ms-query-example-alias" })
        {
            Matches(selector, section).Should().BeEmpty(selector + " has no font rule: the chip's, and ms-chip-mono for an identifier");
        }

        Declaration(".ms-chip-mono", "font-family").Should().Be("var(--ms-font-mono)", "a badge that names something names an identifier");
        // The event metadata's keys are never reset.

        Matches(".ms-event-meta-key", section).Should().BeEmpty("the event metadata's keys keep the code font");

        foreach (string selector in new[] { ".ms-id-text", ".ms-sql", ".ms-code", ".ms-json-tree", ".ms-mono", ".ms-table-cell-mono", ".ms-editor-input", ".ms-db-name", ".ms-health-code", ".ms-finding-code" })
        {
            Matches(selector, BeforeUx3Look()).Should().Contain(static x => x.Contains("--ms-font-mono", StringComparison.Ordinal), selector + " is an identifier or code");
            Matches(selector, section).Should().BeEmpty(selector + " keeps the code font");
        }
    }

    /// <summary>Item 5: a table row is 32 px, on two lengths the look section declares and every use gives a fallback.</summary>
    [Fact]
    public void A_table_row_is_thirty_two_pixels()
    {
        string section = Ux3LookSection();

        Declaration(".ms-studio", "--ms-row-height", section).Should().Be("32px");
        Declaration(".ms-studio", "--ms-row-pad", section).Should().Be("3px");
        Declaration(".ms-table td", "padding-block", section).Should().Be("var(--ms-row-pad, 3px)");
        Declaration(".ms-table tbody tr", "height", section).Should().Be("var(--ms-row-height, 32px)");

        // A row aligned to the top takes its height from its padding, so its one line is centred in it.
        Declaration(".ms-doc-table td", "padding-block", section).Should().Be("calc((var(--ms-row-height, 32px) - 1lh - 1px) / 2)");
        Matches(".ms-kv-row", section).Should().HaveCount(1);
        Matches(".ms-row-grid td", section).Should().HaveCount(1);
        Regex.IsMatch(section, @"var\(--ms-row-(height|pad)\)", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().BeFalse("a use of either length has a fallback");

        // The foreign-key card is a card, not a row.
        section.Should().NotContain(".ms-db-fk-list");
        section.Should().NotContain(".ms-list", "the list family is gone");
    }

    /// <summary>
    /// Item 6: <c>ms-btn</c> is the one button class (#207). Its old alias, <c>ms-button</c>, with its primary and danger looks, is gone from every
    /// stylesheet, component and script under <c>src/</c>: a rule that named it would style nothing, and a component that wore it would draw no button.
    /// </summary>
    [Fact]
    public void No_ms_button_class_token_remains_in_src()
    {
        string src = RepositoryRoot.Combine("src");
        List<string> found = [];

        foreach (string file in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories))
        {
            if (!file.EndsWith(".css", StringComparison.Ordinal) && !file.EndsWith(".razor", StringComparison.Ordinal)
                && !file.EndsWith(".cs", StringComparison.Ordinal) && !file.EndsWith(".js", StringComparison.Ordinal))
            {
                continue;
            }

            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            if (Regex.IsMatch(File.ReadAllText(file), @"(?<![\w-])ms-button(?!\w)", RegexOptions.None, TimeSpan.FromSeconds(10)))
            {
                found.Add(Path.GetRelativePath(src, file));
            }
        }

        found.Should().BeEmpty("the button class is ms-btn, with ms-btn-primary and ms-btn-danger; ms-button was its alias and is gone");
    }

    /// <summary>Item 6, second half: a link in a list or a table underlines on hover, and a button that is a link does not.</summary>
    [Fact]
    public void A_link_in_a_list_or_a_table_underlines_on_hover_and_a_link_that_is_a_button_does_not()
    {
        string section = Ux3LookSection();

        string rule = Rule(".ms-table a:not(.ms-btn):hover", section);
        rule.Should().Contain("text-decoration: underline");
        Matches(".ms-kv a:not(.ms-btn):hover", section).Should().HaveCount(1);
    }

    /// <summary>A focused row of the documents list draws an inset ring, as the row grid's rows do, and the ring keeps 3:1 against every row it can stand on.</summary>
    [Fact]
    public void A_focused_document_row_draws_the_row_grids_inset_ring_which_keeps_three_to_one_in_both_themes()
    {
        string section = Ux3LookSection();

        Matches(".ms-doc-row:focus-visible", section).Should().NotBeEmpty();
        string ring = Matches(".ms-doc-row:focus-visible", section)[0];
        ring.Should().Contain(".ms-row-grid tbody .ms-row-item:focus-visible", "one ring for a focused row, in both lists");
        Declaration(".ms-doc-row:focus-visible", "outline", section).Should().Be("2px solid var(--ms-color-primary-hover)");
        Declaration(".ms-doc-row:focus-visible", "outline-offset", section).Should().Be("-2px", "inset, so the scroll region does not clip it");

        // The rows a ring can stand on: a plain one, a hovered one and a selected one; read from the first palette block of each theme.
        foreach (string theme in new[] { "light", "dark" })
        {
            string palette = Matches($".ms-studio[data-theme=\"{theme}\"]")[0];
            string Token(string name) => Regex.Match(palette, Regex.Escape(name) + @":\s*(?<value>#[0-9a-fA-F]{6})\s*;", RegexOptions.None, TimeSpan.FromSeconds(5)).Groups["value"].Value;

            string ringColour = Token("--ms-color-primary-hover");
            ringColour.Should().NotBeEmpty();
            foreach (string background in new[] { "--ms-color-surface", "--ms-color-surface-hover", "--ms-color-primary-light" })
            {
                ContrastRatio(ringColour, Token(background)).Should().BeGreaterThanOrEqualTo(3, $"{theme}: the focus ring on {background} (WCAG 1.4.11)");
            }
        }
    }
}
