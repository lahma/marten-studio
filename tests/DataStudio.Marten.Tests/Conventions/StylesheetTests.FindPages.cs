using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// #204: the shell's own Find box on a page with a scope to show (a Kafka page's cluster) keeps its toggle on the scope's row on a phone, so the
/// header is as tall as it was before the box. The rules are in <c>1.2-FIND</c>'s phone block, edited in place; the browser suite measures the height.
/// </summary>
public partial class StylesheetTests
{
    private const string PhoneScopeRow = ".ms-header:has(.ms-scope-selector > .ms-header-control)";

    private static string PhoneFindRule(string selector)
    {
        string block = MediaBlock("max-width: 720px", ".ms-header-find-pages");
        Match rule = Regex.Match(
            block,
            Regex.Escape(PhoneScopeRow + " " + selector) + @"\s*\{(?<body>[^}]*)\}",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        rule.Success.Should().BeTrue("the phone block has a rule for " + selector + " under a header that has a scope");
        return rule.Groups["body"].Value;
    }

    [Fact]
    public void On_a_phone_the_scope_selector_gives_the_Find_toggle_the_end_of_its_row()
    {
        string body = PhoneFindRule(".ms-scope-selector");

        body.Should().MatchRegex(@"flex:\s*1 1 0\s*;", "it grows from nothing into what the toggle leaves, so the toggle fits its row");
        body.Should().Contain("min-width: calc(100% - ", "the row less the toggle and the gap is its floor, so the environment cannot join the row and squeeze the cluster's name");
    }

    [Fact]
    public void On_a_phone_the_shells_Find_toggle_keeps_its_size_and_sits_after_the_scope_selector()
    {
        string body = PhoneFindRule(".ms-header-find-pages");

        body.Should().MatchRegex(@"order:\s*1\s*;", "after the scope selector (order 1, earlier in the markup), on its row");
        body.Should().MatchRegex(@"flex:\s*0 0 auto\s*;");
        body.Should().MatchRegex(@"align-self:\s*flex-start\s*;", "level with the select, not with the middle of a two-line scope");
    }

    [Fact]
    public void The_phone_rules_are_the_shells_own_box_only_so_the_database_boxs_header_is_as_it_was()
    {
        string phone = MediaBlock("max-width: 720px", ".ms-header-find-pages");

        phone.Should().NotContain(PhoneScopeRow + " .ms-header-find {", "a module's box composes the frame without the marker and keeps the rules it had");
        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "Components", "Layout", "HeaderFind.razor"))
            .Should().Contain("ms-header-find-pages");
        File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio.Database", "Components", "Layout", "FindBox.razor"))
            .Should().Contain("InModule=\"true\"");
    }
}
