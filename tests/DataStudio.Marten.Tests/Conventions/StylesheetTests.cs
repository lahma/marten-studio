using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// Rules in the one stylesheet that no rendered markup can prove, and that are quiet when they break.
/// </summary>
/// <remarks>
/// <para>
/// bUnit renders markup, not pixels: nothing in a component test notices that an <c>h1</c> grew a black
/// box after every navigation, that an id column wraps a GUID over four lines, or that five uppercase
/// labels no longer fit a 390 px header. Those were all found by looking at a real browser, and the
/// smallest thing that stops them coming back is an assertion that the rule is still in the file.
/// </para>
/// <para>
/// These are deliberately assertions about <em>rules</em> — a selector and the one declaration that
/// carries the fix — rather than about the file's text, so reformatting the stylesheet does not fail
/// them and deleting a rule does. Comments are stripped before anything is parsed, so a class named only
/// in prose counts as absent, which is what "no markup uses it" means.
/// </para>
/// </remarks>
public partial class StylesheetTests
{
    private const string StylesheetPath = "src/DataStudio/wwwroot/css/studio.css";

    /// <summary>The stylesheet with its comments removed, which is the thing these tests are about.</summary>
    private static readonly Lazy<string> Css = new(static () =>
        CommentExpression().Replace(
            File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css")),
            string.Empty));

    /// <summary>
    /// Every rule in the stylesheet is closed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the cheapest test in the file and it is here because a missing <c>}</c> cost about ten per
    /// cent of the stylesheet. Chromium supports CSS nesting, so an unclosed rule does not end the
    /// stylesheet or raise a parse error the way it once would have: <b>everything after it is parsed as
    /// rules nested inside it</b>, and applies nowhere a visitor ever looks. The rule left open was
    /// <c>.ms-confirm-dialog:has(.ms-rebuild-scope)</c>, and the six hundred and ninety lines it swallowed
    /// were the document write controls, the JSON editor, the round-trip preview, the nav badges, the
    /// Overview's regions, the relationships diagram and the referenced-by panel — all of which rendered
    /// as unstyled lists and black boxes in a real browser and in no unit test whatsoever.
    /// </para>
    /// <para>
    /// Comments are stripped first, so a brace inside prose is not a brace. Braces inside a string or a
    /// <c>url()</c> would fool this, and there are none; if one is ever added, this counts characters and
    /// will need to learn about them rather than being deleted.
    /// </para>
    /// </remarks>
    [Fact]
    public void Every_rule_in_the_stylesheet_is_closed()
    {
        string css = Css.Value;

        int open = css.Count(static c => c == '{');
        int close = css.Count(static c => c == '}');

        close.Should().Be(open,
            "an unclosed rule does not fail to parse - it swallows the rest of the file as nested rules, " +
            "which apply to nothing and are caught by no unit test");
    }

    /// <summary>
    /// <c>&lt;FocusOnNavigate Selector="h1" /&gt;</c> focuses the page heading after every navigation,
    /// which is right for a screen reader and drew the user agent's own focus ring — a hard black box
    /// round the title — for everybody else.
    /// </summary>
    /// <remarks>
    /// Two rules, because whether a programmatic focus counts as <c>:focus-visible</c> is the browser's
    /// decision and turns on whether the visitor arrived by keyboard. The quiet one alone would take the
    /// ring away from keyboard users; the ring alone would leave the box for everybody else.
    /// </remarks>
    [Fact]
    public void The_focused_page_heading_is_quiet_unless_the_focus_is_a_keyboard_focus()
    {
        Declaration(".ms-studio h1:focus", "outline").Should().Be(
            "none",
            "FocusOnNavigate puts focus on the heading after every navigation, and the user agent's own ring is a black box");

        Declaration(".ms-studio h1:focus-visible", "outline").Should().Contain(
            "var(--ms-color-primary)",
            "a keyboard focus still gets the same ring every other focusable thing in the studio has");
    }

    /// <summary>
    /// Both rules are scoped to <c>.ms-studio</c>. An embeddable component that restyled the host's own
    /// headings would be the failure this project exists not to have (AGENTS.md hard rule 3).
    /// </summary>
    [Fact]
    public void The_heading_rules_never_reach_outside_the_studio()
    {
        foreach (string selector in Selectors())
        {
            if (selector.Contains("h1", StringComparison.Ordinal))
            {
                selector.Should().StartWith(".ms-", $"'{selector}' would style the host's own markup");
            }
        }
    }

    /// <summary>
    /// The heading's focus ring uses the colour token the rest of the stylesheet uses. There is no
    /// <c>--ms-focus-ring</c> token and this deliberately did not invent one: every focus ring in the file
    /// is <c>2px solid var(--ms-color-primary)</c>, and a second spelling would be one more thing to keep
    /// in step.
    /// </summary>
    /// <summary>
    /// <c>.ms-table thead th</c> aligns every heading left and is more specific than a number cell's class, so a heading over numbers is right-aligned only where a
    /// rule names it with that class.
    /// </summary>
    [Theory]
    [InlineData("ms-num")]
    [InlineData("ms-storage-number")]
    [InlineData("ms-db-col-number")]
    [InlineData("ms-row-kind-number")]
    [InlineData("ms-query-kind-number")]
    [InlineData("ms-repl-number")]
    [InlineData("ms-sessions-io")]
    [InlineData("ms-table-cell-number")]
    public void A_heading_over_numbers_stands_where_the_numbers_do(string numberClass)
    {
        Css.Value.Should().MatchRegex(
            @"\.ms-table thead th\." + numberClass + @"\s*(,[^{]*)?\{\s*text-align: right;",
            "a heading that stands left of its numbers reads as the heading of the column beside it");
    }

    /// <summary>A chip faded by <c>opacity</c> loses its text's contrast with its fill (3.4:1 for a type of the store's own on Event flow), so it steps back by its colours.</summary>
    [Fact]
    public void An_event_flow_chip_of_the_stores_own_is_not_faded()
    {
        Css.Value.Should().NotMatchRegex(@"\.ms-flow-chip-own[^{}]*\{[^}]*opacity");
        Css.Value.Should().MatchRegex(@"\.ms-flow-chip-own \.ms-event-chip[^{]*\{\s*color: var\(--ms-color-text-secondary\);\s*background-color: var\(--ms-color-surface-alt\);");
    }

    [Fact]
    public void Nothing_invented_a_focus_ring_token()
    {
        Css.Value.Should().NotContain("--ms-focus-ring");
    }

    /// <summary>
    /// The phone header. The labels are hidden by width rather than deleted, so the desktop header keeps
    /// them and the accessibility tree keeps them everywhere.
    /// </summary>
    [Fact]
    public void The_header_labels_are_visually_hidden_below_900_pixels()
    {
        string block = MediaBlock("max-width: 900px", ".ms-header-control-label");

        Declaration(".ms-header-control-label", "position", block).Should().Be("absolute");
        Declaration(".ms-header-control-label", "clip", block).Should().Be("rect(0, 0, 0, 0)");

        block.Should().Contain(
            ".ms-header {",
            "hiding the labels is only half of it - the header's own rule belongs in this block too, "
            + "and it is what decides whether the row it saved is a row at all");
    }

    /// <summary>
    /// Id cells. A GUID is 36 characters with no natural break point, so a cell that lets one wrap made
    /// every row of the documents list about 70 px tall.
    /// </summary>
    [Fact]
    public void An_id_is_one_line_clipped_rather_than_four_lines_wrapped()
    {
        Declaration(".ms-id-cell", "white-space").Should().Be("nowrap");

        string text = Rule(".ms-id-text");
        text.Should().Contain("text-overflow: ellipsis;", "the clip has to read as a clip");
        text.Should().Contain("max-width:", "an unconstrained id column pushes every other column off the table");
        text.Should().Contain("var(--ms-font-mono)");
    }

    /// <summary>
    /// The id rules reach the two shapes an id cell has in this codebase: the documents list's own
    /// <c>ms-id-text</c> anchor, and the Events tables' plain <c>&lt;a&gt;</c> child of the cell.
    /// </summary>
    [Fact]
    public void An_id_cells_bare_anchor_is_styled_without_being_asked()
    {
        Rule(".ms-id-text").Should().Contain(".ms-id-cell > a");
    }

    /// <summary>
    /// Three classes for a rebuild dialog that was rewritten into <c>ConfirmDialog</c> and no longer uses
    /// them. Dead CSS is not free: it is what somebody greps for, finds, and then styles against.
    /// </summary>
    [Theory]
    [InlineData(".ms-rebuild-dialog")]
    [InlineData(".ms-rebuild-summary")]
    [InlineData(".ms-rebuild-input")]
    public void No_rule_survives_for_a_class_no_markup_uses(string selector)
    {
        Matches(selector).Should().BeEmpty($"nothing renders '{selector}' any more");
    }

    /// <summary>
    /// The stylesheet still folds: one rule per selector, so a reader who greps for a class finds the one
    /// place it is defined. Checked over the selectors this packet introduced rather than over the whole
    /// file, where several selectors are legitimately repeated inside media queries.
    /// </summary>
    [Theory]
    [InlineData(".ms-id-cell")]
    [InlineData(".ms-id-text")]
    [InlineData(".ms-doc-sort-hint")]
    [InlineData(".ms-write-refusal")]
    [InlineData(".ms-studio h1:focus")]
    [InlineData(".ms-studio h1:focus-visible")]
    public void A_new_selector_is_defined_exactly_once(string selector)
    {
        Matches(selector).Should().HaveCount(1, $"'{selector}' should be defined in one place");
    }

    /// <summary>
    /// <c>body { margin: 0 }</c> is the only rule in the file that reaches markup the studio did not
    /// write, and it stays that way.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It is not a host leak: this stylesheet is linked from exactly one document — the studio's own
    /// shell, whose <c>&lt;body&gt;</c> the shell's root component renders — and a host page never loads it.
    /// Nor can it be scoped: <c>.ms-studio</c> is on a <c>&lt;div&gt;</c> <em>inside</em> that body, and
    /// the only selector that reaches a descendant's ancestor is <c>:has()</c>, which would re-evaluate
    /// on every DOM mutation to fix a leak that does not exist.
    /// </para>
    /// <para>
    /// So it is pinned instead of removed, and pinned as an <em>allow-list of one</em> rather than as an
    /// assertion that this rule exists: the thing worth catching is the <em>second</em> unprefixed rule —
    /// an <c>a { }</c>, an <c>input { }</c>, a <c>* { box-sizing }</c> — which would restyle the host's
    /// own markup wherever the file is served and is exactly the failure AGENTS.md hard rule 3 exists
    /// for. <c>:root</c> and its dark-mode repeat are permitted with it: they declare nothing but
    /// <c>--ms-*</c> custom properties, which change no rendering anywhere that does not name them.
    /// </para>
    /// </remarks>
    [Fact]
    public void The_body_margin_is_the_only_rule_that_is_not_prefixed()
    {
        // `@font-face` (D56) declares the studio's own named families and no selector: it restyles nothing until a rule names a family.
        // `from` and `to` are keyframe stops inside `@keyframes ms-*`, not element selectors: they style
        // nothing on their own, and the animations they belong to are all `ms-` prefixed.
        // `@position-try --ms-*` names a place for a popover, which only a rule that names it uses.
        string[] permitted = ["body", ":root", "from", "to", "font-face", "position-try --ms-hint-across"];

        // "Contains" rather than "starts with": `a.ms-json-url` and `.ms-studio h1:focus` are both
        // anchored inside the studio's own markup, and the anchor is what matters, not where in the
        // selector it sits. A comma-separated list is already split one selector per entry, so a stray
        // `h1` beside a scoped one is still caught.
        List<string> unprefixed = Selectors()
            .Where(static x => !x.Contains(".ms-", StringComparison.Ordinal))
            .Where(x => !permitted.Contains(x, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        unprefixed.Should().BeEmpty(
            "every rule in the studio's stylesheet is prefixed 'ms-' except the body margin and the "
            + "':root' token blocks; anything else here restyles the host's own markup");

        // And the permitted one is still the rule it is permitted for, rather than a name left behind by
        // a rule that grew into something else.
        Declaration("body", "margin").Should().Be("0");
        Rule("body").Should().NotContain("padding", "the exception is the margin and nothing more");
    }

    /// <summary>
    /// The anti-vacuity half. <see cref="Selectors" /> strips comments and splits on commas, and a
    /// regular expression that quietly stopped matching would make the test above pass over any
    /// stylesheet at all - including one that had grown an <c>a { }</c>.
    /// </summary>
    [Fact]
    public void The_selector_scan_can_still_see_an_unprefixed_rule()
    {
        List<string> selectors = Selectors().ToList();

        selectors.Should().Contain("body", "the one rule the test above permits has to be visible to it");
        selectors.Should().Contain(".ms-id-cell", "and so do the prefixed ones it walks past");
        selectors.Count.Should().BeGreaterThan(100, "the stylesheet is several thousand lines of rules");
    }

    /// <summary>
    /// Visually hidden text in a table is absolute, so the region the table scrolls in has to be its containing block: placed against
    /// the page instead, it is not clipped by the region and widens the whole document at 390 px. Every table is in a region
    /// (<see cref="TablesAreScrollableTests" />), so the rule is the region's alone.
    /// </summary>
    [Theory]
    [InlineData(".ms-table-scroll")]
    [InlineData(".ms-table-wrap")]
    public void A_scroll_region_is_the_containing_block_of_what_is_positioned_inside_it(string region)
    {
        Matches(region).Should().Contain(static x => x.Contains("overflow-x: auto;", StringComparison.Ordinal) && x.Contains("position: relative;", StringComparison.Ordinal));
    }

    /// <summary>A selector list split at its top-level commas: the commas inside <c>:where(a, b)</c> do not split it.</summary>
    private static IEnumerable<string> SplitSelectors(string list)
    {
        int depth = 0;
        int start = 0;
        for (int i = 0; i < list.Length; i++)
        {
            depth += list[i] == '(' ? 1 : list[i] == ')' ? -1 : 0;
            if (list[i] == ',' && depth == 0)
            {
                yield return list[start..i];
                start = i + 1;
            }
        }

        yield return list[start..];
    }

    /// <summary>Every selector the stylesheet declares a rule for, trimmed, one entry per selector.</summary>
    private static IEnumerable<string> Selectors()
    {
        foreach (Match match in RuleExpression().Matches(Css.Value))
        {
            foreach (string candidate in SplitSelectors(match.Groups["selectors"].Value))
            {
                string trimmed = candidate.Trim();
                if (trimmed.Length > 0)
                {
                    yield return trimmed;
                }
            }
        }
    }

    /// <summary>Every rule block whose selector list contains <paramref name="selector" />.</summary>
    private static List<string> Matches(string selector, string? source = null)
    {
        List<string> blocks = [];

        foreach (Match match in RuleExpression().Matches(source ?? Css.Value))
        {
            foreach (string candidate in SplitSelectors(match.Groups["selectors"].Value))
            {
                if (string.Equals(candidate.Trim(), selector, StringComparison.Ordinal))
                {
                    blocks.Add(match.Value);
                    break;
                }
            }
        }

        return blocks;
    }

    /// <summary>The single rule block for <paramref name="selector" />, or a failure that says so.</summary>
    private static string Rule(string selector, string? source = null)
    {
        List<string> blocks = Matches(selector, source);

        return blocks.Count switch
        {
            1 => blocks[0],
            0 => throw new InvalidOperationException($"{StylesheetPath} has no rule for '{selector}'."),
            _ => throw new InvalidOperationException(
                $"{StylesheetPath} has {blocks.Count} rules for '{selector}'; the stylesheet should fold."),
        };
    }

    /// <summary>The value of one declaration in <paramref name="selector" />'s rule, without its semicolon.</summary>
    private static string Declaration(string selector, string property, string? source = null)
    {
        string rule = Rule(selector, source);
        Match match = Regex.Match(
            rule,
            @"(?m)^\s*" + Regex.Escape(property) + @"\s*:\s*(?<value>[^;]+);",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        if (!match.Success)
        {
            throw new InvalidOperationException($"The rule for '{selector}' declares no '{property}'.");
        }

        return match.Groups["value"].Value.Trim();
    }

    /// <summary>
    /// The body of the <c>@media</c> block with the given condition that mentions <paramref name="marker" />.
    /// </summary>
    private static string MediaBlock(string condition, string marker) =>
        AtRuleBlock("@media (" + condition + ")", marker);

    /// <summary>
    /// The body of the <c>@container</c> block for the named container and condition that mentions
    /// <paramref name="marker" />.
    /// </summary>
    private static string ContainerBlock(string container, string condition, string marker) =>
        AtRuleBlock("@container " + container + " (" + condition + ")", marker);

    /// <summary>
    /// The body of the at-rule block that starts with <paramref name="prelude" /> and mentions <paramref name="marker" />.
    /// </summary>
    /// <remarks>
    /// Braces are matched by counting rather than by a regular expression: a media query contains rules,
    /// which contain braces of their own, and a lazy match would stop at the first one.
    /// </remarks>
    private static string AtRuleBlock(string prelude, string marker)
    {
        string css = Css.Value;
        int search = 0;

        while (true)
        {
            int start = css.IndexOf(prelude, search, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidOperationException(
                    $"{StylesheetPath} has no '{prelude}' block mentioning '{marker}'.");
            }

            int open = css.IndexOf('{', start);
            int depth = 0;
            int index = open;

            for (; index < css.Length; index++)
            {
                if (css[index] == '{')
                {
                    depth++;
                }
                else if (css[index] == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        break;
                    }
                }
            }

            string body = css[open..Math.Min(index + 1, css.Length)];
            if (body.Contains(marker, StringComparison.Ordinal))
            {
                return body;
            }

            search = index + 1;
        }
    }

    /// <summary>One CSS rule: a selector list that is not an at-rule, and its declarations.</summary>
    [GeneratedRegex(@"(?<selectors>[^{}@;]+?)\{(?<body>[^{}]*)\}", RegexOptions.Singleline, 5000)]
    private static partial Regex RuleExpression();

    /// <summary>A <c>/* … */</c> comment, which is prose rather than a rule.</summary>
    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline, 5000)]
    private static partial Regex CommentExpression();
}
