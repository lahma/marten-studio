using Bunit;

using DataStudio.StoreKit.Components.Pages;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// D55 (UX3-OVERVIEWS): the store overview is a monitor. What needs attention comes first, as links; then the facts on one line; then the main
/// content, the projection health table. The page keeps its notices and loses its tiles, its standing note and its block of settings.
/// </summary>
public class OverviewAnatomyTests
{
    [Fact]
    public async Task The_header_is_the_shared_page_header_with_Refresh_and_no_about()
    {
        using StudioComponentContext context = await ScopedAsync();

        var page = context.Render<Overview>();

        page.Find(".ms-page-head h1").TextContent.Trim().Should().Be("Overview");
        page.Find(".ms-page-head-actions .ms-overview-refresh").TextContent.Trim().Should().Be("Refresh");
        page.FindAll(".ms-about-toggle").Should().BeEmpty("the page has no standing explanation of its own: its one note is a hint beside its list");
    }

    [Fact]
    public async Task What_needs_attention_comes_first_then_the_facts_then_the_main_content()
    {
        using StudioComponentContext context = await ScopedAsync();

        var page = context.Render<Overview>();

        string markup = page.Markup;
        int attention = markup.IndexOf("ms-stat-tiles", StringComparison.Ordinal);
        int facts = markup.IndexOf("ms-fact-line", StringComparison.Ordinal);
        int main = markup.IndexOf("data-ms-main", StringComparison.Ordinal);

        attention.Should().BePositive();
        facts.Should().BeGreaterThan(attention);
        main.Should().BeGreaterThan(facts);
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-overview-projections");
        page.FindAll(".ms-stat-card, .ms-stat-grid").Should().BeEmpty("a number is a tile only when it links to what it counts");
    }

    [Fact]
    public async Task With_no_event_tables_the_empty_state_is_the_main_content()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.Counts = EventStoreCounts.NoEventStorage;

        var page = context.Render<Overview>();

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-overview-no-events");
    }

    [Fact]
    public async Task A_lag_that_is_fine_has_no_tone_and_the_tiles_that_need_attention_are_the_only_tiles()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.DeadLetterCount = 0;
        context.ProjectionData.WithProjection("OrderSummary", sequence: 1000);

        var page = context.Render<Overview>();

        page.StatLinkTone("Max projection lag").Should().BeEmpty();
        page.StatLinkTone("Dead letters").Should().BeEmpty();
        page.StatLinkLabels().Should().Contain(["Dead letters", "Max projection lag", "Health"]).And.NotContain("Streams");
    }

    [Fact]
    public async Task A_linked_fact_is_a_link_and_a_fact_without_a_list_is_not()
    {
        using StudioComponentContext context = await ScopedAsync();

        var page = context.Render<Overview>();

        page.FactHref("streams").Should().StartWith("marten/events/streams?");
        page.FactHref("events").Should().StartWith("marten/events/feed?");
        page.FactHref("databases").Should().BeEmpty();
        page.FactHref("document types").Should().BeEmpty();
    }

    [Fact]
    public async Task The_order_of_the_newest_streams_is_a_hint_beside_the_list_word_for_word()
    {
        using StudioComponentContext context = await ScopedAsync();

        var page = context.Render<Overview>();

        page.Find(".ms-overview-streams .ms-ovw-region-head .ms-hint").Should().NotBeNull();
        page.Find("#ms-overview-streams-order-note .ms-overview-streams-note").TextContent.Should().Contain("column");
        page.FindAll("p.ms-overview-streams-note").Should().BeEmpty("the note is no standing paragraph");
    }

    [Fact]
    public async Task The_configuration_is_one_line_of_links()
    {
        using StudioComponentContext context = await ScopedAsync();

        var page = context.Render<Overview>();

        page.FindAll(".ms-overview-store .ms-ovw-links").Should().ContainSingle();
        page.Find(".ms-overview-store .ms-ovw-links a").TextContent.Should().Be("Configuration");
    }

    private static async Task<StudioComponentContext> ScopedAsync()
    {
        var context = new StudioComponentContext();
        context.StoreInfo.WithStore();
        await context.ReadyAsync();
        return context;
    }
}
