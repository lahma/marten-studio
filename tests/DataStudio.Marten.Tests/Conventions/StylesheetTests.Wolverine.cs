using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The Wolverine module's four sections of the stylesheet (D26): WM-14, the module's own classes; WM-15, the shell rule that keeps the header one row with "Other…" open in every module; WM-16, the shell rule that gives a
/// detail page's side panel a key column that fits it; and WM-17, the module's own classes of a text body and of a replay to confirm. Each is appended once, after the WM-10 (review) section and before UX3-BRAND, which UX3-LOOK follows and ends the stylesheet; the module's own sections hold only
/// <c>ms-wm-</c> classes, as the module's earlier sections hold only theirs.
/// </summary>
public partial class StylesheetTests
{
    private const string Wm10ReviewBanner = "/* ===== WM-10 (review): a compact filter bar";
    private const string Wm14Banner = "/* ===== WM-14: the Wolverine module's pages in the shape of the Marten pages";
    private const string Wm15Banner = "/* ===== WM-15: the header stays one row with \"Other…\" open";
    private const string Wm16Banner = "/* ===== WM-16: a side panel's key column fits the panel";
    private const string Wm17Banner = "/* ===== WM-17: a dead letter's text body, and what a visitor confirms before a replay";

    private static string SectionAt(string banner)
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(banner, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start + 10, StringComparison.Ordinal);
        int nextBanner = css.IndexOf("\n/* ====", start + 10, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        int stop = new[] { next, nextBanner }.Where(static x => x >= 0).DefaultIfEmpty(css.Length).Min();

        return CommentExpression().Replace(css[(end + 2)..stop], string.Empty);
    }

    [Fact]
    public void The_Wolverine_sections_are_appended_once_after_the_WM_10_review_section_and_before_UX3_BRAND_and_UX3_LOOK()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int wm10 = css.IndexOf(Wm10ReviewBanner, StringComparison.Ordinal);
        int wm14 = css.IndexOf(Wm14Banner, StringComparison.Ordinal);
        int wm15 = css.IndexOf(Wm15Banner, StringComparison.Ordinal);
        int wm16 = css.IndexOf(Wm16Banner, StringComparison.Ordinal);
        int wm17 = css.IndexOf(Wm17Banner, StringComparison.Ordinal);

        css.Split(Wm14Banner, StringSplitOptions.None).Length.Should().Be(2, "WM-14 is appended once");
        css.Split(Wm15Banner, StringSplitOptions.None).Length.Should().Be(2, "WM-15 is appended once");
        css.Split(Wm16Banner, StringSplitOptions.None).Length.Should().Be(2, "WM-16 is appended once");
        css.Split(Wm17Banner, StringSplitOptions.None).Length.Should().Be(2, "WM-17 is appended once");
        wm14.Should().BeGreaterThan(wm10, "D26: a section is appended, so a later one wins by source order");
        wm15.Should().BeGreaterThan(wm14);
        wm16.Should().BeGreaterThan(wm15);
        wm17.Should().BeGreaterThan(wm16);
        wm17.Should().BeLessThan(css.IndexOf(Ux3BrandBanner, StringComparison.Ordinal), "they are page sections, and the page sections stand before UX3-BRAND and UX3-LOOK, which end the stylesheet");
        css.IndexOf("/* ===== " + Ux3LookHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(wm17, "UX3-LOOK stays last");
    }

    [Theory]
    [InlineData(Wm14Banner)]
    [InlineData(Wm17Banner)]
    public void Every_selector_in_the_modules_own_sections_names_an_ms_wm_class_and_no_colour_is_a_literal(string banner)
    {
        string section = SectionAt(banner);

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.Contains(".ms-wm-", StringComparison.Ordinal), "the module's section styles the module's own classes (it may name a shell class beside one)");
        Regex.IsMatch(section, @"#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(").Should().BeFalse("a colour is a token");
    }

    [Fact]
    public void The_WM_15_header_rule_changes_only_the_header_find_and_the_typed_tenant_box_from_1024_px()
    {
        string section = SectionAt(Wm15Banner);

        section.Should().Contain("@media (min-width: 1024px)");
        selectorsOf(section).Should().BeEquivalentTo(
            ".ms-header",
            ".ms-header .ms-header-left",
            ".ms-header .ms-header-right",
            ".ms-header .ms-header-find",
            ".ms-scope-selector select + .ms-input.ms-header-select");
        Regex.IsMatch(section, @"#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(").Should().BeFalse("a colour is a token");

        static IEnumerable<string> selectorsOf(string text) =>
            Regex.Matches(text, @"(?<selector>[^{}@]+)\{", RegexOptions.None, TimeSpan.FromSeconds(5)).Select(static m => m.Groups["selector"].Value.Trim()).Where(static x => x.Length > 0 && !x.StartsWith("media", StringComparison.Ordinal));
    }
    [Fact]
    public void A_hints_note_resets_what_a_table_header_would_pass_on_to_it()
    {
        // A note in a header cell (.ms-table thead th: uppercase, letter-spaced, semibold, unselectable) is a sentence and reads as one.
        Declaration(".ms-hint-popover", "text-transform").Should().Be("none");
        Declaration(".ms-hint-popover", "letter-spacing").Should().Be("normal");
        Declaration(".ms-hint-popover", "font-weight").Should().Be("var(--ms-font-weight-normal)");
        Declaration(".ms-hint-popover", "user-select").Should().Be("text");
    }

    [Fact]
    public void The_WM_16_rule_changes_only_the_key_column_of_a_detail_panels_rows_and_the_dead_wolverine_rules_are_gone()
    {
        string section = SectionAt(Wm16Banner);

        // The one rule stands in a query for 1025 px and up: the base rule stacks a row at 1024 px and below, and this selector is the more specific.
        Regex.Replace(section, @"\s+", " ").Trim().Should().Be("@media (min-width: 1025px) { .ms-doc-meta-section .ms-kv-row { grid-template-columns: 7rem 1fr; } }");

        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        css.Should().NotContain(".ms-wdl-grid").And.NotContain(".ms-wdl-primary").And.NotContain(".ms-wdl-side", "no component draws them since the detail page took the document detail's split");
    }
}
