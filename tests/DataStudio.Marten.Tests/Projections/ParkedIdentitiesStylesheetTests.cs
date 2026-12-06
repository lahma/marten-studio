using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// D26 for the parked identities' section (task x6sz): appended after the sections before it, and carrying the rules checked in a real browser at 390 px - the badge's gap, and the expanded exception that
/// fits the table's scroll region (a sticky panel as wide as the region, in a table that lets the region be its scroll container) - so that a later section cannot silently undo them.
/// </summary>
public partial class ParkedIdentitiesStylesheetTests
{
    private static readonly Lazy<string> Stylesheet = new(() =>
        File.ReadAllText(RepositoryRoot.Combine("src/DataStudio/wwwroot/css/studio.css")).Replace("\r\n", "\n"));

    private const string Header = "3.0 (task x6sz follow-up): the parked-identities badge and page";

    private static string Section()
    {
        int start = Stylesheet.Value.IndexOf(Header, StringComparison.Ordinal);
        start.Should().BePositive("the section is in studio.css");

        int next = Stylesheet.Value.IndexOf("/* ====", start, StringComparison.Ordinal);

        return next < 0 ? Stylesheet.Value[start..] : Stylesheet.Value[start..next];
    }

    [GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(")]
    private static partial Regex Literal();

    [Fact]
    public void The_section_is_appended_after_the_one_before_it()
    {
        int earlier = Stylesheet.Value.IndexOf("3.0 UI-5: what a module says about one database", StringComparison.Ordinal);

        earlier.Should().BePositive();
        Stylesheet.Value.IndexOf(Header, StringComparison.Ordinal).Should().BeGreaterThan(earlier, "a later section is appended after the one before it (D26)");
    }

    [Fact]
    public void The_badge_has_a_gap_from_the_name_before_it()
    {
        Section().Should().Contain(".ms-parked-badge {").And.Contain("margin-inline-start: var(--ms-space-sm);");
    }

    [Fact]
    public void The_expanded_exception_wraps_and_the_panel_is_as_wide_as_the_scroll_region_and_sticks_to_its_left_edge()
    {
        string section = Section();

        section.Should().Contain("white-space: pre-wrap;").And.Contain("overflow-wrap: anywhere;");
        section.Should().Contain(".ms-table-scroll:has(.ms-parked-table)").And.Contain("container-type: inline-size;");
        section.Should().Contain("position: sticky;").And.Contain("inset-inline-start: 0;").And.Contain("width: calc(100cqw -");
        section.Should().MatchRegex(@"\.ms-parked-table \{\s*overflow: visible;", "a clipped table would be the panel's scroll container, and sticky would hold nothing");
    }

    [Fact]
    public void Every_colour_in_the_section_is_a_token_never_a_literal()
    {
        Literal().Matches(Section()).Should().BeEmpty("hard rule 3: the styling follows the theme through the design tokens");
    }
}
