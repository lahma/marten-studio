using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The Event flow page's two selects both read "All" until one is picked, so each keeps its label at every width and is never wider than its row. The store kit draws them for every
/// event-store module.
/// </summary>
public partial class StylesheetTests
{
    private static string FlowRule(string css, string selectors)
    {
        Match rule = Regex.Match(css, Regex.Escape(selectors) + @"\s*\{(?<body>[^}]*)\}", RegexOptions.None, TimeSpan.FromSeconds(5));

        rule.Success.Should().BeTrue("there is a rule for " + selectors);
        return rule.Groups["body"].Value;
    }

    [Fact]
    public void The_event_flow_selects_keep_their_labels_and_fit_their_row()
    {
        string css = Css.Value.ReplaceLineEndings("\n");

        string label = FlowRule(css, ".ms-flow-filters .ms-header-control-label");
        label.Should().MatchRegex(@"position:\s*static\s*;", "the header's rule hides this class below 900 px, and here it is the only thing that tells the two selects apart");
        label.Should().MatchRegex(@"clip:\s*auto\s*;");

        string fit = FlowRule(css, ".ms-flow-filters .ms-header-control,\n.ms-flow-filters .ms-select");
        fit.Should().MatchRegex(@"min-width:\s*0\s*;").And.MatchRegex(@"max-width:\s*100%\s*;", "a long projection name does not push the select past the page");

        string phone = MediaBlock("max-width: 720px", ".ms-flow-filters");
        FlowRule(phone, ".ms-flow-filters .ms-header-control").Should().MatchRegex(@"flex:\s*1 0 100%\s*;", "each select is on a line of its own on a phone");
    }
}
