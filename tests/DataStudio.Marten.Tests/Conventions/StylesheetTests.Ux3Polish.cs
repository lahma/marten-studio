using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-POLISH: the pages' leftovers (D55), appended in cascade order among the page sections, before UX3-BRAND and UX3-LOOK (D26). The section polishes pages that earlier sections drew, so it names the earlier classes it restyles on purpose, and
/// every other class it declares must be new: a class an earlier rule owns is changed by a later one everywhere it is used.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3PolishHeader = "UX3-POLISH: the pages' leftovers (D55)";

    /// <summary>The earlier classes the section restyles, each for the reason beside it: the page it polishes draws no other element for it.</summary>
    private static readonly string[] Ux3PolishRestyled =
    [
        "ms-query-editor-input", // the SQL editor's box, which grows with its text where its wrapper says so
        "ms-plan-workbench", "ms-plan-modes", "ms-plan-options", "ms-plan-mode", "ms-plan-option", "ms-plan-choices", // the Plan page's options at a phone's width
        "ms-k-workbench", "ms-k-tail-bar", "ms-k-tail-live", "ms-k-tail-line", "ms-k-tail-chips", // the live tail's line at a phone's width
        "ms-lists-feed-filters", "ms-lists-feed-types", "ms-follow-bar", // the Event feed's filter row
    ];

    private static string Ux3PolishSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3PolishHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3Polish()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3PolishHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_POLISH_section_is_appended_once_after_UX3_CHROME()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3PolishHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3ChromeHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3PolishHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
        css.IndexOf("/* ===== " + Ux3PolishHeader + " ===== */", StringComparison.Ordinal).Should().BeLessThan(
            css.IndexOf("UX3-BRAND: the studio's own look", StringComparison.Ordinal),
            "it is a page section, and the page sections stand before UX3-BRAND and UX3-LOOK, which end the stylesheet");
    }

    [Fact]
    public void Every_selector_in_the_polish_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3PolishSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
        section.Should().NotContain(":has(");
    }

    /// <summary>A class the section declares is new, unless it is one of the earlier classes it restyles on purpose, named above.</summary>
    [Fact]
    public void No_class_the_section_declares_is_declared_earlier_except_the_ones_it_restyles_on_purpose()
    {
        string section = Ux3PolishSection();
        string earlier = BeforeUx3Polish();

        var classes = Regex.Matches(section, @"\.(?<name>ms-[A-Za-z0-9_-]+)", RegexOptions.None, TimeSpan.FromSeconds(5))
            .Select(static m => m.Groups["name"].Value)
            .Distinct()
            .ToList();
        classes.Should().NotBeEmpty();

        foreach (string name in classes)
        {
            bool declaredEarlier = Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5));

            if (Ux3PolishRestyled.Contains(name, StringComparer.Ordinal))
            {
                declaredEarlier.Should().BeTrue($"'.{name}' is named as restyled, so an earlier rule owns it: the list must not hold a class that is not one");
            }
            else
            {
                declaredEarlier.Should().BeFalse($"'.{name}' is declared before this section and is not one it restyles on purpose; the section would change it everywhere it is used");
            }
        }
    }

    [Fact]
    public void The_growing_editor_sizes_to_its_text_between_the_rows_its_wrapper_gives_and_scrolls_past_the_cap()
    {
        string section = Ux3PolishSection();
        const string Selector = ".ms-query-editor-grows .ms-query-editor-input";

        Declaration(Selector, "field-sizing", section).Should().Be("content");
        Declaration(Selector, "min-height", section).Should().Contain("var(--ms-editor-min-rows, 2)").And.Contain("1lh");
        Declaration(Selector, "max-height", section).Should().Contain("var(--ms-editor-max-rows, 12)").And.Contain("1lh");
        Declaration(Selector, "overflow-y", section).Should().Be("auto", "past the cap the text scrolls inside the box");
        Declaration(Selector, "box-sizing", section).Should().Be("border-box");
    }

    [Fact]
    public void An_error_of_the_query_alert_is_the_surface_with_a_danger_edge_and_never_the_danger_fill()
    {
        string section = Ux3PolishSection();

        Declaration(".ms-query-outcome", "background-color", section).Should().Be("var(--ms-color-surface)");
        Declaration(".ms-query-outcome", "border-left", section).Should().Be("3px solid var(--ms-color-danger)");
        Declaration(".ms-query-outcome", "color", section).Should().Be("var(--ms-color-text)", "the message is read in the text colour, so it does not rest on the danger colour");
        section.Should().NotContain("danger-bg", "no danger fill");
    }

    [Fact]
    public void The_plan_options_are_even_columns_and_the_tails_line_has_a_row_of_its_own_below_640_px()
    {
        string section = Ux3PolishSection();

        string plan = MediaBlock("max-width: 639.98px", ".ms-plan-modes");
        Declaration(".ms-plan-workbench .ms-plan-options", "display", plan).Should().Be("grid");
        Declaration(".ms-plan-workbench .ms-plan-options", "grid-template-columns", plan).Should().Be("repeat(auto-fit, minmax(6.5rem, 1fr))");
        Declaration(".ms-plan-workbench .ms-plan-options > legend", "grid-column", plan).Should().Be("1 / -1");

        string tail = MediaBlock("max-width: 639.98px", ".ms-k-tail-chips");
        Declaration(".ms-k-workbench .ms-k-tail-line", "flex", tail).Should().Be("1 1 100%", "the live line has the row to itself, full width");
        tail.Should().NotContain("white-space", "it stays one line cut by an ellipsis, as the desktop decision says: a running status may be cut");
        Declaration(".ms-k-workbench .ms-k-tail-live", "flex", tail).Should().Be("1 1 100%");
        Declaration(".ms-k-workbench .ms-k-tail-bar", "flex-wrap", tail).Should().Be("wrap");
        Declaration(".ms-k-workbench .ms-k-tail-chips", "flex", tail).Should().Be("1 1 100%", "the chips have a row of their own after the line");
        Declaration(".ms-k-workbench .ms-k-tail-chips", "min-height", tail).Should().Be("1.75rem", "the row keeps its height with or without a chip, so the bar does not change height as a tail runs");
        tail.Should().NotContain("flex-wrap: wrap;\n        overflow", "the chips are one line that does not wrap: the earlier nowrap stands");

        section.Should().Contain("@media (max-width: 639.98px)");
    }

    [Fact]
    public void A_datum_is_cut_to_one_line_closed_and_whole_open_and_a_notice_is_never_cut()
    {
        string section = Ux3PolishSection();

        // The datum: text from the object.
        Declaration(".ms-line-disclosure-text", "white-space", section).Should().Be("nowrap");
        Declaration(".ms-line-disclosure-text", "text-overflow", section).Should().Be("ellipsis");
        Declaration(".ms-line-disclosure-text", "overflow", section).Should().Be("hidden");
        Declaration(".ms-line-disclosure[open] > summary .ms-line-disclosure-text", "white-space", section).Should().Be("normal");
        Declaration(".ms-line-disclosure[open] > summary .ms-line-disclosure-text", "overflow", section).Should().Be("visible");
        Declaration(".ms-line-disclosure > summary", "display", section).Should().Be("flex");

        // The notice: the studio's own sentence, whole, wrapping, in a closed fold as in a plain line.
        Declaration(".ms-line-disclosure-notice .ms-line-disclosure-text", "white-space", section).Should().Be("normal");
        Declaration(".ms-line-disclosure-notice .ms-line-disclosure-text", "overflow", section).Should().Be("visible");
        Declaration(".ms-line-disclosure-notice .ms-line-disclosure-text", "text-overflow", section).Should().Be("clip");

        // The marker glyphs of a fold are drawn with an empty alternative text, so a screen reader does not read them.
        Declaration(".ms-line-disclosure > summary::before", "content", section).Should().Be("\"\\25B8\" / \"\"");
        Declaration(".ms-line-disclosure[open] > summary::before", "content", section).Should().Be("\"\\25BE\" / \"\"");

        // The Dead letters notice is this component now: nothing of its own is left in the stylesheet.
        Css.Value.Should().NotContain(".ms-dl-parked-");
    }

    [Fact]
    public void The_feeds_follow_cell_is_a_cell_of_the_filter_row_and_the_row_is_one_step_tighter()
    {
        string section = Ux3PolishSection();

        Declaration(".ms-event-filter-trailing .ms-follow-bar", "margin", section).Should().Be("0");
        Declaration(".ms-lists-feed-filters", "row-gap", section).Should().Be("var(--ms-space-xs)");
        Declaration(".ms-lists-feed-types", "max-height", section).Should().Be("calc(2 * (1.6 * var(--ms-font-size-xs) + 6px) + 3 * var(--ms-space-xs) + 2px)",
            "two whole chip rows (the chip's line height, padding and border), the gap, and the box's own padding and border, all from tokens");
        Declaration(".ms-lists-feed-filters", "padding-block", section).Should().Be("var(--ms-space-xs)");
    }
}
