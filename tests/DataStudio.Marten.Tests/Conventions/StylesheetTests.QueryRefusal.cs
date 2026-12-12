namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The UX-8 section: a refused query's message and excerpt, which sat side by side in two narrow columns at 390 px -
/// the message wrapping every two or three words and the excerpt cut off after "System.Diagnos" - found by the 0.4 UI
/// sweep in a real browser, where no markup test can see it.
/// </summary>
public partial class StylesheetTests
{
    /// <summary>The query container the narrow rule asks about.</summary>
    private const string QueryStatusContainer = "ms-query-status";

    /// <summary>
    /// When the box is narrower than 40rem the excerpt goes under the message, as wide as the box: a column, stretched,
    /// in place of <c>.ms-alert</c>'s row of shrink-wrapped children.
    /// </summary>
    [Fact]
    public void A_refusal_puts_its_excerpt_under_the_message_when_the_box_is_narrow()
    {
        string block = ContainerBlock(QueryStatusContainer, "max-width: 40rem", ".ms-query-error");

        Declaration(".ms-alert.ms-query-error", "flex-direction", block).Should().Be("column");
        Declaration(".ms-alert.ms-query-error", "align-items", block).Should().Be("stretch",
            ".ms-alert's flex-start would leave the excerpt as wide as its line, past the box's edge");

        Declaration(".ms-alert.ms-query-error > .ms-query-caret", "margin", block).Should().Be("0",
            "the alert's gap spaces the two once they are stacked");
    }

    /// <summary>
    /// The excerpt scrolls inside itself rather than wrapping, and the caret stays under its character: one unwrapped
    /// line over the caret line, and a tab as wide as the one space the caret line has for it.
    /// </summary>
    [Fact]
    public void The_excerpt_scrolls_inside_itself_and_its_caret_keeps_its_column()
    {
        Declaration(".ms-query-caret", "white-space").Should().Be("pre", "a wrapped excerpt would move the caret off its character");
        Declaration(".ms-query-caret", "overflow-x").Should().Be("auto");

        Declaration(".ms-query-error > .ms-query-caret", "tab-size").Should().Be("1",
            "the caret line has one space for each character before the error, a tab included");
    }

    /// <summary>
    /// The JSON editor's parse error draws its caret line the same way - one space for each UTF-8 byte before the
    /// error, and a tab is one byte - so a tab in the document is one column wide there too.
    /// </summary>
    [Fact]
    public void The_JSON_editor_s_caret_keeps_its_column_past_a_tab()
    {
        Declaration(".ms-editor-error > .ms-editor-caret", "tab-size").Should().Be("1",
            "a tab drawn up to eight columns wide puts the caret up to seven columns left of the character it points at");
        Declaration(".ms-editor-caret", "white-space").Should().Be("pre");
    }

    /// <summary>
    /// A refusal is drawn by the shared alert, and every component that renders it sits in a <c>&lt;Workbench Class="X"&gt;</c> whose result zone
    /// the stylesheet declares the named container the narrow rule queries - otherwise the rule is a rule for nothing. Read from the markup,
    /// where the class names are.
    /// </summary>
    [Fact]
    public void Every_component_that_renders_the_refusal_alert_sits_in_a_workbench_whose_result_zone_is_the_container()
    {
        // No component draws a refusal box of its own: the class as a whole token ("ms-query-error" followed by the attribute's end or
        // another class, never the "-message" of the element inside it) appears in the shared alert only.
        StudioProjects.Files("*.razor", SearchOption.AllDirectories)
            .Where(static x => File.ReadAllText(x).Contains("ms-query-error\"", StringComparison.Ordinal) || File.ReadAllText(x).Contains("ms-query-error ", StringComparison.Ordinal))
            .Select(static x => Path.GetFileName(x))
            .Should().Equal(["QueryErrorAlert.razor"], "a refusal is drawn in one place, by the shared alert");

        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        List<string> hosts = [.. StudioProjects.Files("*.razor", SearchOption.AllDirectories)
            .Where(static x => Path.GetFileName(x) != "QueryErrorAlert.razor" && File.ReadAllText(x).Contains("<QueryErrorAlert", StringComparison.Ordinal))];

        hosts.Select(static x => Path.GetFileName(x)).Should().Contain(["SqlConsolePanel.razor", "Query.razor", "LinqQueryPanel.razor", "PlanPage.razor"],
            "the scan sees the hosts of the alert");

        foreach (string host in hosts)
        {
            string markup = File.ReadAllText(host);
            List<string> classes = [.. System.Text.RegularExpressions.Regex
                .Matches(markup, "<Workbench Class=\"(?<value>[^\"]+)\"", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5))
                .SelectMany(static m => m.Groups["value"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))];

            classes.Should().NotBeEmpty($"{Path.GetFileName(host)} renders the alert inside a <Workbench Class=\"…\">");
            classes.Any(x => System.Text.RegularExpressions.Regex.IsMatch(
                    css,
                    "\\." + System.Text.RegularExpressions.Regex.Escape(x) + @" > \.ms-workbench-result\s*\{[^}]*container: " + QueryStatusContainer + " / inline-size",
                    System.Text.RegularExpressions.RegexOptions.None,
                    TimeSpan.FromSeconds(5)))
                .Should().BeTrue($"the result zone of {Path.GetFileName(host)}'s workbench ({string.Join(", ", classes)}) is a {QueryStatusContainer} container, so the narrow refusal rule reaches its alert");
        }
    }

    /// <summary>UX-8 is appended at the end, after PGV, as D26 has every section appended in cascade order.</summary>
    [Fact]
    public void The_refusal_section_comes_last()
    {
        string css = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio", "wwwroot", "css", "studio.css"));

        int section = css.IndexOf("UX-8. A query refusal on a narrow screen", StringComparison.Ordinal);
        section.Should().BePositive();

        css.IndexOf("PGV. pgvector awareness", StringComparison.Ordinal).Should().BePositive().And.BeLessThan(section);
        css.IndexOf("@container " + QueryStatusContainer, StringComparison.Ordinal).Should().BeGreaterThan(section);
        css.IndexOf("container: " + QueryStatusContainer, StringComparison.Ordinal).Should().BeGreaterThan(section);
    }
}
