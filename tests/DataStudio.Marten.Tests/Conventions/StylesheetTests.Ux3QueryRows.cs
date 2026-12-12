using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-QUERY-ROWS: the viewer's collapsed rows (a click opens one, and a collapsed row does not look selected) and the Query page's small faults
/// (D55), appended last (D26).
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3QueryRowsHeader = "UX3-QUERY-ROWS: a collapsed row opens by a click, and it does not look selected (D55)";

    private static string Ux3QueryRowsSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3QueryRowsHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    private static string BeforeUx3QueryRows()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        return CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3QueryRowsHeader, StringComparison.Ordinal)], string.Empty);
    }

    [Fact]
    public void The_UX3_QUERY_ROWS_section_is_appended_once_after_UX3_JSON_PREVIEW()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3QueryRowsHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3JsonPreviewHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3QueryRowsHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_query_rows_section_is_prefixed_has_no_has_and_no_colour_is_a_literal()
    {
        string section = Ux3QueryRowsSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        section.Should().NotContain(":has(");
        Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }

    /// <summary>The scoped rules this section means to have: the result's tab strip wraps in the bar's tools zone.</summary>
    private static readonly string[] IntendedScopedSelectors = [".ms-workbench-tools .ms-query-tabs"];

    /// <summary>The check that keeps a section from changing a class an earlier section owns everywhere it is used.</summary>
    [Fact]
    public void No_class_the_query_rows_section_declares_is_declared_anywhere_earlier_in_the_file()
    {
        string section = Ux3QueryRowsSection();
        string earlier = BeforeUx3QueryRows();

        // A class on its own is a declaration of it, which must be new. A selector scoped by a combinator is a rule for that place only, and only the
        // ones named here are meant: ".ms-studio .ms-json-preview { overflow: hidden }" would be scoped too, and would break the Documents list.
        List<string> selectors = [.. AllSelectors(section).Where(static selector => selector.Length > 0)];
        List<string> scoped = [.. selectors.Where(static selector => Regex.IsMatch(selector, @"[\s>+~]", RegexOptions.None, TimeSpan.FromSeconds(5)))];
        scoped.Should().BeSubsetOf(IntendedScopedSelectors, "a scoped selector the section did not mean to have changes a class an earlier section owns");

        var classes = selectors
            .Except(scoped)
            .SelectMany(static selector => Regex.Matches(selector, @"\.(?<name>ms-[A-Za-z0-9_-]+)", RegexOptions.None, TimeSpan.FromSeconds(5)).Select(static m => m.Groups["name"].Value))
            .Distinct()
            .ToList();
        classes.Should().NotBeEmpty();

        foreach (string name in classes)
        {
            Regex.IsMatch(earlier, @"\." + Regex.Escape(name) + @"(?![A-Za-z0-9_-])", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Should().BeFalse($"'.{name}' is declared before this section; the section would change it everywhere it is used");
        }
    }

    /// <summary>
    /// Every collapsed row used to look selected: the row that holds the roving tabindex was filled and barred whether or not its tree had focus, so
    /// twenty-five one-row viewers on a page were twenty-five selected rows. The look is drawn only while its tree has focus.
    /// </summary>
    [Fact]
    public void The_focused_look_of_a_row_is_drawn_only_while_its_tree_has_focus()
    {
        string css = Css.Value;

        Matches(".ms-json:focus-within .ms-json-row-focused").Should().ContainSingle("the focused look sits under the viewer's :focus-within (the copy menu's popover is in the viewer, outside its tree)");
        Matches(".ms-json-row-focused").Should().BeEmpty("no rule draws it for a tree nobody is in");
        Declaration(".ms-json:focus-within .ms-json-row-focused", "background-color").Should().Be("var(--ms-json-row-focus)");
        Declaration(".ms-json:focus-within .ms-json-row-focused", "border-left-color").Should().Be("var(--ms-color-primary)");
        css.Should().Contain(".ms-json-row:focus-visible", "a row the keyboard reached still shows it");
    }

    [Fact]
    public void The_summary_of_a_collapsed_container_shows_a_pointer_and_the_root_label_a_gap()
    {
        Declaration(".ms-json-summary-click", "cursor", Ux3QueryRowsSection()).Should().Be("pointer");
        Declaration(".ms-json-root-gap", "margin-right", Ux3QueryRowsSection()).Should().Be("var(--ms-space-xs)");
    }

    [Fact]
    public void A_refused_box_is_drawn_with_the_danger_token_and_the_result_tab_strip_wraps()
    {
        string section = Ux3QueryRowsSection();

        Declaration(".ms-query-editor-refused", "border-color", section).Should().Be("var(--ms-color-danger)");
        Declaration(".ms-input-refused", "border-color", section).Should().Be("var(--ms-color-danger)");
        Declaration(".ms-workbench-tools .ms-query-tabs", "flex-wrap", section).Should().Be("wrap");
    }
}

