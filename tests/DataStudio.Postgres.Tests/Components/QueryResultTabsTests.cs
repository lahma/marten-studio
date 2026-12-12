using Bunit;

using DataStudio.Database.Components.Pages.Query;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>The result's tablist (UX3-QUERY, UX3-LINQ fixes): a tab that shows a count is named with it.</summary>
public class QueryResultTabsTests
{
    [Fact]
    public void A_tab_with_a_count_is_named_with_a_comma_and_the_count_and_its_visible_text_is_unchanged()
    {
        using BunitContext context = new();

        IRenderedComponent<QueryResultTabs> tabs = context.Render<QueryResultTabs>(parameters => parameters
            .Add(x => x.Tabs, [QueryResultTabs.ResultsTab, QueryResultTabs.SqlTab, QueryResultTabs.AdviceTab, QueryResultTabs.MessagesTab])
            .Add(x => x.SqlTabLabel, "Generated SQL")
            .Add(x => x.AdviceCount, 2)
            .Add(x => x.MessageCount, 1));

        tabs.Find("#ms-query-tab-advice").GetAttribute("aria-label").Should().Be("Advice, 2");
        tabs.Find("#ms-query-tab-messages").GetAttribute("aria-label").Should().Be("Messages, 1");
        tabs.Find("#ms-query-tab-advice").TextContent.Replace(" ", string.Empty, StringComparison.Ordinal).Trim().Should().Be("Advice2", "the visible text is the label and its badge");
        tabs.Find("#ms-query-tab-advice .ms-query-tab-count").TextContent.Should().Be("2");

        tabs.Find("#ms-query-tab-results").HasAttribute("aria-label").Should().BeFalse("a tab with no count is named by its text");
        tabs.Find("#ms-query-tab-sql").HasAttribute("aria-label").Should().BeFalse();
        tabs.Find("#ms-query-tab-sql").TextContent.Trim().Should().Be("Generated SQL");
    }

    [Fact]
    public void A_count_of_nothing_draws_no_badge_and_no_name()
    {
        using BunitContext context = new();

        IRenderedComponent<QueryResultTabs> tabs = context.Render<QueryResultTabs>(parameters => parameters
            .Add(x => x.Tabs, [QueryResultTabs.AdviceTab, QueryResultTabs.MessagesTab]));

        tabs.FindAll(".ms-query-tab-count").Should().BeEmpty();
        tabs.FindAll("[aria-label]").Where(static x => x.Id!.StartsWith("ms-query-tab-", StringComparison.Ordinal)).Should().BeEmpty();
    }
}
