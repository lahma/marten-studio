using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// D26 and D55 for the Kafka pages that are workbenches: the <c>UX3-KAFKA</c> section is appended once, after <c>UX3-KIT</c>, holds only <c>ms-k-</c> classes
/// and token colours, carries a rule for each class the Search page's workbench draws, and scopes the strip that restyles the caveats to the workbench, so
/// the pages not yet converted keep the rules they were written for.
/// </summary>
public partial class KafkaWorkbenchStylesheetTests
{
    private const string Title = "UX3-KAFKA: the Kafka pages as workbenches (D55)";

    private const string Header = "/* ===== " + Title + " ===== */";

    /// <summary>The kit's own classes a rule of the section may name, each only under <c>.ms-k-workbench</c>.</summary>
    private static readonly string[] KitZones = ["ms-workbench-actions"];

    private static string Css => File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

    /// <summary>The section's rules, comments removed, read out of the file by its header.</summary>
    private static string Section()
    {
        string css = Css;
        int start = css.IndexOf(Header, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is read by its header");
        start += Header.Length;

        int next = css.IndexOf("\n/* ===== ", start, StringComparison.Ordinal);
        string section = next < 0 ? css[start..] : css[start..next];

        return Comment().Replace(section, string.Empty);
    }

    private static string[] Selectors() =>
        [.. Block().Matches(Section()).SelectMany(static m => m.Groups[1].Value.Split(',')).Select(static x => x.Trim()).Where(static x => x.Length > 0)];

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline, matchTimeoutMilliseconds: 5000)]
    private static partial Regex Comment();

    [GeneratedRegex(@"([^{}]+)\{([^{}]*)\}", RegexOptions.None, matchTimeoutMilliseconds: 5000)]
    private static partial Regex Block();

    [GeneratedRegex(@"\.([a-zA-Z][a-zA-Z0-9_-]*)", RegexOptions.None, matchTimeoutMilliseconds: 5000)]
    private static partial Regex ClassName();

    [Fact]
    public void The_section_is_appended_once_after_the_kit()
    {
        string css = Css;

        Regex.Matches(css, Regex.Escape(Header), RegexOptions.None, TimeSpan.FromSeconds(5)).Should().HaveCount(1);
        css.IndexOf(Header, StringComparison.Ordinal).Should().BeGreaterThan(css.IndexOf("/* ===== UX3-KIT: the shared page parts (D55) ===== */", StringComparison.Ordinal), "sections are appended in cascade order (D26)");
        css.Substring(css.IndexOf(Header, StringComparison.Ordinal) + Header.Length).Should().NotContain("\n/* ===== KS-", "no Kafka section of an earlier family comes after it");
    }

    [Fact]
    public void The_section_holds_only_ms_k_classes_and_no_literal_colour()
    {
        string[] classes = [.. ClassName().Matches(string.Join(" ", Selectors())).Select(static m => m.Groups[1].Value).Distinct()];

        classes.Should().NotBeEmpty();
        classes.Where(static x => !x.StartsWith("ms-k-", StringComparison.Ordinal) && !KitZones.Contains(x)).Should().BeEmpty("the module re-declares no host or kit class (D26, D34)");

        // The one exception (UX3-KAFKA-ROWS 4/4): the kit's actions zone has no class of the module's own to take, and its flex: none cut a paused tail's last button off at 390 px.
        // It is restyled only under the Kafka workbench, so no other page's bar changes.
        Selectors().Where(static x => KitZones.Any(z => x.Contains("." + z, StringComparison.Ordinal))).Should().OnlyContain(static x => x.StartsWith(".ms-k-workbench ", StringComparison.Ordinal));
        Regex.IsMatch(Section(), "#[0-9a-fA-F]{3,8}\\b", RegexOptions.None, TimeSpan.FromSeconds(5)).Should().BeFalse("colours come from the tokens (hard rule 3)");
    }

    [Theory]
    [InlineData(".ms-k-scope")]
    [InlineData(".ms-k-scope > summary")]
    [InlineData(".ms-k-scope-body")]
    [InlineData(".ms-k-disclosures")]
    [InlineData(".ms-k-live")]
    [InlineData(".ms-k-status")]
    [InlineData(".ms-k-workbench .ms-k-result-actions")]
    [InlineData(".ms-k-workbench .ms-k-search-actions")]
    [InlineData(".ms-k-scope-label")]
    [InlineData(".ms-k-workbench-page > nav:first-child")]
    [InlineData(".ms-k-workbench .ms-k-caveats")]
    [InlineData(".ms-k-workbench .ms-k-plan-notes")]
    [InlineData(".ms-k-workbench .ms-k-tail-line")]
    [InlineData(".ms-k-workbench .ms-k-pending")]
    [InlineData(".ms-k-workbench .ms-k-tail-waiting")]
    [InlineData(".ms-k-workbench-page .ms-k-identity")]
    [InlineData(".ms-k-workbench .ms-k-keys")]
    [InlineData(".ms-k-workbench .ms-k-key-list")]
    [InlineData(".ms-k-workbench .ms-k-lane")]
    public void The_section_has_a_rule_for_each_class_the_workbench_draws(string selector)
    {
        Selectors().Should().Contain(selector);
    }

    /// <summary>The classes the earlier sections style for the pages not yet converted (Tail, Related): a rule here that names one stands under the workbench.</summary>
    private static readonly string[] SharedClasses =
    [
        ".ms-k-search-actions",
        ".ms-k-search-form",
        ".ms-k-caveats",
        ".ms-k-plan-notes",
        ".ms-k-sort",
        ".ms-k-compare-bar",
        ".ms-k-allowance",
        ".ms-k-estimate",
        ".ms-k-progress",
        ".ms-k-result-actions",
    ];

    [Fact]
    public void A_rule_that_restyles_a_class_the_unconverted_pages_use_stands_under_the_workbench()
    {
        string[] shared = [.. Selectors().Where(static x => SharedClasses.Any(c => Regex.IsMatch(x, Regex.Escape(c) + @"(?![\w-])", RegexOptions.None, TimeSpan.FromSeconds(5))))];

        shared.Should().NotBeEmpty();
        shared.Should().OnlyContain(static x => x.StartsWith(".ms-k-workbench ", StringComparison.Ordinal), "the Tail and Related pages still stand on the earlier rules until their own packets");
    }

    [Fact]
    public void The_caveats_list_is_capped_at_three_line_heights_and_scrolls_inside_so_no_line_is_cut_and_its_lines_flow()
    {
        string section = Section();

        Declarations(".ms-k-workbench .ms-k-caveats ul").Should().Contain("max-height: 3lh", "the LIST is three whole lines tall, not the box at a rem value that includes its padding").And.Contain("overflow-y: auto");
        Declarations(".ms-k-workbench .ms-k-caveats").Should().NotContain("max-height", "the box has no height of its own: its padding is outside the scrolling list");
        Declarations(".ms-k-workbench .ms-k-plan-notes").Should().Contain("max-height: 9rem", "what a plan says before a run keeps its own height");

        string list = Block().Matches(section).Single(static m => m.Groups[1].Value.Split(',').Select(static x => x.Trim()).Contains(".ms-k-workbench .ms-k-caveats ul") && m.Groups[2].Value.Contains("display", StringComparison.Ordinal)).Groups[2].Value;

        list.Should().Contain("display: flex").And.Contain("flex-flow: row wrap");
    }

    [Fact]
    public void The_caveats_strip_has_two_tones_the_warning_one_and_a_quiet_panel_for_general_notes()
    {
        Declarations(".ms-k-workbench .ms-k-caveats").Should().Contain("overflow: visible");

        string quiet = Declarations(".ms-k-workbench .ms-k-caveats.ms-k-caveats-quiet");
        quiet.Should().Contain("border-color: var(--ms-color-border)").And.Contain("background: var(--ms-color-surface)");
        quiet.Should().NotContain("warning", "a quiet panel has none of the warning colours");
        Declarations(".ms-k-workbench .ms-k-caveats.ms-k-caveats-quiet h2").Should().Contain("font-weight: var(--ms-font-weight-normal)");

        string warning = Block().Matches(Section()).Single(static m => m.Groups[1].Value.Split(',').Select(static x => x.Trim()).Contains(".ms-k-workbench .ms-k-caveats") && m.Groups[2].Value.Contains("border", StringComparison.Ordinal)).Groups[2].Value;
        warning.Should().Contain("border: 1px solid var(--ms-color-warning)").And.Contain("background: var(--ms-color-warning-bg)");
    }

    private static string Declarations(string selector) =>
        string.Join(' ', Block().Matches(Section()).Where(m => m.Groups[1].Value.Split(',').Select(static x => x.Trim()).Contains(selector)).Select(static m => m.Groups[2].Value));

    [Fact]
    public void The_tails_running_live_line_is_one_line_cut_by_an_ellipsis_and_its_chips_never_wrap_but_a_sentence_that_says_why_is_never_cut()
    {
        Declarations(".ms-k-workbench .ms-k-tail-line").Should().Contain("white-space: nowrap").And.Contain("overflow: hidden").And.Contain("text-overflow: ellipsis");
        Declarations(".ms-k-workbench .ms-k-tail-chips").Should().Contain("flex-wrap: nowrap").And.Contain("overflow: hidden");
        Declarations(".ms-k-workbench .ms-k-tail-chip").Should().Contain("white-space: nowrap");
        Declarations(".ms-k-workbench .ms-k-tail-live").Should().Contain("flex-wrap: nowrap");
        Declarations(".ms-k-workbench .ms-k-tail-bar").Should().Contain("flex-wrap: nowrap");

        // The sentence of a pause or an end says WHY (D46): it is never cut, and may take a second line once the tail has stopped and the bar does not move.
        string why = Declarations(".ms-k-workbench .ms-k-tail-bar .ms-k-status-stop");
        why.Should().Contain("overflow-wrap: anywhere").And.NotContain("text-overflow").And.NotContain("nowrap").And.NotContain("overflow: hidden");
    }

    [Fact]
    public void The_tails_row_asks_for_room_and_the_allowance_line_is_not_held_in_one_line_beside_it()
    {
        Declarations(".ms-k-workbench .ms-k-tail-bar").Should().Contain("flex: 1 1 24rem").And.Contain("flex-wrap: nowrap");
        Selectors().Should().NotContain(static x => x.Contains("ms-k-tail-bar-stopped", StringComparison.Ordinal), "a stopped tail's sentence is alone in its row, so it needs no rule of its own");
        Selectors().Should().NotContain(".ms-k-workbench .ms-k-tail-bar > .ms-k-allowance", "the allowance is beside the row and may wrap inside itself");
        Declarations(".ms-k-workbench .ms-k-allowance").Should().NotContain("nowrap").And.NotContain("flex: none");
    }

    [Fact]
    public void The_folded_topics_summary_is_never_cut_because_its_last_clause_carries_what_was_not_read_and_the_partial_one_is_stronger()
    {
        Declarations(".ms-k-workbench .ms-k-lanes-summary").Should().Contain("overflow-wrap: anywhere").And.NotContain("text-overflow").And.NotContain("nowrap").And.NotContain("overflow: hidden");
        Declarations(".ms-k-workbench .ms-k-lanes-partial").Should().Contain("font-weight");
        Declarations(".ms-k-workbench .ms-k-lanes-fold").Should().Contain("min-width: 0");
    }

    [Fact]
    public void Everything_the_bar_draws_may_shrink_and_break()
    {
        Section().Should().Contain("overflow-wrap: anywhere");
        Section().Should().Contain("min-width: 0");
    }

    [Fact]
    public void The_cells_of_a_match_that_carry_a_number_never_wrap_and_the_text_cells_are_one_line_cut_by_an_ellipsis()
    {
        foreach (string cell in new[] { "time", "topic", "position", "size", "actions", "compare" })
        {
            Declarations(".ms-k-workbench .ms-k-matches .ms-k-cell-" + cell).Should().Contain("white-space: nowrap", "the " + cell + " cell is one line");
        }

        foreach (string cell in new[] { "key", "type", "matched" })
        {
            string rules = Declarations(".ms-k-workbench .ms-k-matches .ms-k-cell-" + cell);
            rules.Should().Contain("white-space: nowrap").And.Contain("overflow: hidden").And.Contain("text-overflow: ellipsis").And.Contain("max-width", "the " + cell + " cell is cut, and its title holds the whole text");
        }
    }

    [Fact]
    public void A_records_two_rows_are_one_unit_the_line_stands_under_the_fields_row_and_the_hover_covers_both()
    {
        Declarations(".ms-k-workbench .ms-k-matches .ms-k-match > tr:not(:last-child) > td").Should().Contain("border-bottom: none", "no line between a record's rows");
        Declarations(".ms-k-workbench .ms-k-matches .ms-k-match > tr > td").Should().Contain("border-bottom: 1px solid var(--ms-color-border)", "the line between records is under the last row");
        Declarations(".ms-k-workbench .ms-k-matches .ms-k-match:hover > tr").Should().Contain("background-color", "the hover is on the tbody, so it covers both rows");
        Declarations(".ms-k-workbench .ms-k-matches .ms-k-fields").Should().Contain("display: flex").And.Contain("flex-flow: row wrap");
    }

    [Fact]
    public void A_record_is_two_compact_lines_the_buttons_are_24_px_and_the_chips_stand_under_the_facts_text()
    {
        Declarations(".ms-k-workbench .ms-k-matches .ms-k-cell-actions .ms-k-action").Should().Contain("min-height: 24px").And.Contain("padding-block: 2px");
        Declarations(".ms-k-workbench .ms-k-matches .ms-k-match-fields > td").Should().Contain("padding-top: 0");
    }

    [Fact]
    public void The_pending_note_is_a_quiet_chip_of_the_bar_in_the_attention_tone_and_takes_no_room_below_it()
    {
        string note = Declarations(".ms-k-workbench .ms-k-pending");

        note.Should().Contain("flex: none").And.Contain("margin: 0", "it adds no gap under itself: it is in the bar, not above the rows");
        note.Should().Contain("border-color: var(--ms-color-warning)").And.Contain("background: var(--ms-color-warning-bg)");
        note.Should().NotContain("margin: 0 0", "the old line's gap under it is gone with the line");
    }

    [Fact]
    public void While_the_pending_note_stands_the_allowance_after_it_gives_way_in_one_line_so_the_bar_keeps_its_height()
    {
        string rules = Declarations(".ms-k-workbench .ms-k-pending ~ .ms-k-allowance");

        rules.Should().Contain("flex: 1 1 6rem").And.Contain("min-width: 0").And.Contain("text-overflow: ellipsis").And.Contain("white-space: nowrap");
        Declarations(".ms-k-workbench .ms-k-allowance").Should().NotContain("nowrap", "the allowance wraps as it did wherever the note is not there");
    }

    [Fact]
    public void The_bars_actions_may_shrink_and_wrap_on_a_narrow_screen_so_no_button_is_cut_off()
    {
        Declarations(".ms-k-workbench .ms-workbench-actions").Should().Contain("flex: 0 1 auto").And.Contain("min-width: 0").And.NotContain("flex: none");
        Declarations(".ms-k-workbench .ms-workbench-actions > .ms-k-search-actions").Should().Contain("max-width: 100%");
        Declarations(".ms-k-workbench .ms-k-search-actions").Should().Contain("flex-wrap: wrap", "the buttons of the zone wrap");
    }
}
