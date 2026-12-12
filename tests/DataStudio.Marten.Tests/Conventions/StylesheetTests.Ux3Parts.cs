namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// UX3-PARTS: the section of the four shared parts (D55). Markup tests see none of it: a fact line without its dot, a tile without its
/// tone or a row whose summary is cut off would pass every one of them.
/// </summary>
public partial class StylesheetTests
{
    private const string Ux3PartsHeader = "UX3-PARTS: the four shared parts of phases 2 and 3 (D55)";

    private static string Ux3PartsSection()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        int start = css.IndexOf(Ux3PartsHeader, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the section is there");

        int next = css.IndexOf("\n/* =====", start, StringComparison.Ordinal);
        int end = css.IndexOf("*/", start, StringComparison.Ordinal);
        string section = next < 0 ? css[(end + 2)..] : css[(end + 2)..next];

        return CommentExpression().Replace(section, string.Empty);
    }

    [Fact]
    public void The_UX3_PARTS_section_is_appended_once_after_UX3_KIT()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        css.IndexOf("/* ===== " + Ux3PartsHeader + " ===== */", StringComparison.Ordinal).Should().BeGreaterThan(
            css.IndexOf("/* ===== " + Ux3KitHeader + " ===== */", StringComparison.Ordinal),
            "D26: a section is appended, so a later one wins by source order");
        css.Split("/* ===== " + Ux3PartsHeader, StringSplitOptions.None).Length.Should().Be(2, "it is appended once");
    }

    [Fact]
    public void Every_selector_in_the_parts_section_is_prefixed_and_no_colour_is_a_literal()
    {
        string section = Ux3PartsSection();

        List<string> selectors = [.. AllSelectors(section).Where(static x => x.Length > 0)];
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(static x => x.StartsWith(".ms-", StringComparison.Ordinal), "every class is ms- prefixed (hard rule 3)");
        System.Text.RegularExpressions.Regex.IsMatch(section, "#[0-9a-fA-F]{3,8}\\b").Should().BeFalse("colours come from the tokens");
    }

    [Fact]
    public void Facts_are_separated_by_a_dot_nobody_reads_that_a_wrapped_row_clips_and_wrap_between_and_a_value_longer_than_its_line_breaks_inside_its_own_fact()
    {
        string section = Ux3PartsSection();

        Declaration(".ms-fact::before", "content", section).Should().Be("\"·\" / \"\"", "the alternative text is empty, so it is not read aloud");
        Declaration(".ms-fact::before", "position", section).Should().Be("absolute");
        Declaration(".ms-fact", "position", section).Should().Be("relative");
        Declaration(".ms-fact-line", "flex-flow", section).Should().Be("row wrap");
        Declaration(".ms-fact-line", "gap", section).Should().Contain("var(--ms-space-md)", "the dot is centred in the column gap, which also keeps facts apart where the dot is not drawn");
        Declaration(".ms-fact-line", "overflow", section).Should().Be("hidden", "the dot at the start of a row is outside the padding box and clipped");
        Declaration(".ms-fact-line", "--ms-fact-ring-room", section).Should().Be("4px", "the room for a focus ring is one value");
        Declaration(".ms-fact-line", "padding", section).Should().Be("var(--ms-fact-ring-room)");
        Declaration(".ms-fact-line", "margin", section).Should().Be("calc(var(--ms-fact-ring-room) * -1)", "the padding leaves room for a focus ring and the margin takes it back");
        Declaration(".ms-fact", "white-space", section).Should().Be("nowrap", "the label and the facts' own spaces stay whole");
        Declaration(".ms-fact", "max-width", section).Should().Be("100%", "a fact is never wider than its line");
        Declaration(".ms-fact", "min-width", section).Should().Be("0", "so it can shrink to its line");
        Declaration(".ms-fact-link", "min-width", section).Should().Be("0");
        Declaration(".ms-fact-link", "max-width", section).Should().Be("100%");
        Declaration(".ms-fact-label", "white-space", section).Should().Be("nowrap", "the label is kept whole");
        Declaration(".ms-fact-value", "white-space", section).Should().Be("normal", "a value longer than its line breaks");
        Declaration(".ms-fact-value", "overflow-wrap", section).Should().Be("anywhere", "even a path or a version string with no space in it");
        Declaration(".ms-fact-value", "min-width", section).Should().Be("0");
        Declaration(".ms-fact-link .ms-fact-label", "text-decoration", section).Should().Be("underline", "a linked fact is found as a link");
    }

    [Fact]
    public void Only_the_tone_colours_a_stat_tile_and_only_its_left_edge()
    {
        string section = Ux3PartsSection();

        Declaration(".ms-stat-tile-warning", "border-left-color", section).Should().Be("var(--ms-color-warning)");
        Declaration(".ms-stat-tile-danger", "border-left-color", section).Should().Be("var(--ms-color-danger)");
        section.Should().NotContain(".ms-stat-tile-warning .", "the value keeps the text colour in every tone");
        section.Should().NotContain(".ms-stat-tile-danger .");
        Rule(".ms-stat-tile-value", section).Should().NotContain("color:", "the value is the text colour the tile gives it");

        string hover = Rule(".ms-stat-tile:hover", section);
        hover.Should().NotContain("background", "a hover never puts the label on a hover surface");
        hover.Should().NotContain("border-left", "a hover leaves the tone's edge alone");
        hover.Should().Contain("border-top-color").And.Contain("border-bottom-color");
        Declaration(".ms-stat-tile:focus-visible", "outline", section).Should().StartWith("2px solid");
        Declaration(".ms-stat-tile", "text-decoration", section).Should().Be("none");
    }

    /// <summary>The numbers of the report: a tile's value is the text colour and its label the secondary text colour, on the surface, in both themes, at rest and hovered (the same: a hover moves the border).</summary>
    [Theory]
    [InlineData("#0f172a", "#ffffff", 17.85)]
    [InlineData("#475569", "#ffffff", 7.58)]
    [InlineData("#f1f5f9", "#1e293b", 13.35)]
    [InlineData("#94a3b8", "#1e293b", 5.71)]
    public void A_stat_tiles_value_and_label_have_the_contrast_the_section_claims(string foreground, string background, double claimed)
    {
        double ratio = ContrastRatio(foreground, background);

        Math.Round(ratio, 2).Should().Be(claimed);
        ratio.Should().BeGreaterThanOrEqualTo(4.5);
    }

    [Fact]
    public void A_finding_rows_summary_wraps_and_is_never_cut_and_its_severity_has_a_colour_each()
    {
        string section = Ux3PartsSection();

        Declaration(".ms-finding-row > summary", "flex-flow", section).Should().Be("row wrap");
        section.Should().NotContain("text-overflow", "a summary line wraps, it is never cut with an ellipsis");
        Declaration(".ms-finding-critical", "border-left-color", section).Should().Be("var(--ms-color-danger)");
        Declaration(".ms-finding-warning", "border-left-color", section).Should().Be("var(--ms-color-warning)");
        Declaration(".ms-finding-info", "border-left-color", section).Should().Be("var(--ms-color-info)");
        Declaration(".ms-finding-ok", "border-left-color", section).Should().Be("var(--ms-color-success)");
        Declaration(".ms-finding-row > summary:focus-visible", "outline", section).Should().StartWith("2px solid");
    }

    /// <summary>A flex summary has no native marker in Chromium or Firefox: the open and closed marker is drawn, with an empty alternative text.</summary>
    [Fact]
    public void A_finding_row_and_a_collapsible_draw_their_own_open_and_closed_marker()
    {
        string section = Ux3PartsSection();

        foreach ((string root, string summary) in new[] { (".ms-finding-row", ".ms-finding-row > summary"), (".ms-collapsible", ".ms-collapsible > summary") })
        {
            Declaration(summary, "list-style", section).Should().Be("none");
            Declaration(summary + "::-webkit-details-marker", "display", section).Should().Be("none");
            Declaration(summary + "::before", "content", section).Should().Be("\"▸\" / \"\"");
            Declaration(root + "[open] > summary::before", "content", section).Should().Be("\"▾\" / \"\"");
        }
    }

    /// <summary>The check that would have caught the first draft, whose <c>.ms-stat-link</c> was the overview tiles' own link and gave each of them a second frame.</summary>
    [Fact]
    public void No_class_the_parts_section_declares_is_declared_anywhere_earlier_in_the_file()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));
        string earlier = CommentExpression().Replace(css[..css.IndexOf("/* ===== " + Ux3PartsHeader, StringComparison.Ordinal)], string.Empty);

        List<string> classes = [.. System.Text.RegularExpressions.Regex.Matches(Ux3PartsSection(), @"\.(?<name>ms-[A-Za-z0-9_-]+)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5))
            .Select(static m => m.Groups["name"].Value)
            .Distinct()];
        classes.Should().NotBeEmpty();

        foreach (string name in classes)
        {
            System.Text.RegularExpressions.Regex.IsMatch(earlier, @"\." + System.Text.RegularExpressions.Regex.Escape(name) + @"(?![A-Za-z0-9_-])", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5))
                .Should().BeFalse($"'.{name}' is declared before this section; the section would change it everywhere it is used");
        }
    }
}
