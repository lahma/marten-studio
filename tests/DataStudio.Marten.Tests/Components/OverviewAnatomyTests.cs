using AngleSharp.Dom;

using Bunit;

using DataStudio.StoreKit.Components.Pages;
using DataStudio.Marten.Tests.Events;

using JasperFx.Events;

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
        page.FactHref("database").Should().BeEmpty();
        page.FactHref("document types").Should().BeEmpty();
    }

    [Fact]
    public async Task The_order_of_the_newest_streams_is_a_hint_beside_the_list_word_for_word()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.Recent = new RecentStreams([FakeEventDataService.Stream("order-1")], EventAppendMode.Quick, null);

        var page = context.Render<Overview>();

        page.Find(".ms-overview-streams .ms-ovw-region-head .ms-hint").Should().NotBeNull();
        page.Find("#ms-overview-streams-order-note").TextContent.Should().Contain("mt_streams.timestamp");
        page.FindAll("#ms-overview-streams-order-note p").Should().BeEmpty("the note is no standing paragraph");
        page.Find(".ms-overview-streams ul.ms-overview-list").GetAttribute("aria-describedby").Should().Be("ms-overview-streams-order-note", "the list names the hint's note (D55's convention)");
    }

    [Fact]
    public async Task The_configuration_is_one_line_of_links()
    {
        using StudioComponentContext context = await ScopedAsync();

        var page = context.Render<Overview>();

        page.FindAll(".ms-overview-store .ms-ovw-links").Should().ContainSingle();
        page.Find(".ms-overview-store .ms-ovw-links a").TextContent.Should().Be("Configuration");
    }


    [Theory]
    [InlineData(1, "document type")]
    [InlineData(2, "document types")]
    public async Task A_fact_names_what_it_counts_in_the_singular_for_one(int documentTypes, string label)
    {
        using StudioComponentContext context = new();
        context.StoreInfo.WithStore(documentTypes: documentTypes);
        await context.ReadyAsync();

        var page = context.Render<Overview>();

        page.FactValue(label).Should().Be(documentTypes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        page.FactLabels().Should().Contain("database", "one database is not \"1 databases\"");
    }

    [Fact]
    public async Task Two_databases_are_databases()
    {
        using StudioComponentContext context = new();
        context.StoreInfo.WithDatabases("default", "Default", "localhost.one", "localhost.two");
        await context.ReadyAsync();

        var page = context.Render<Overview>();

        page.FactValue("databases").Should().Be("2");
    }

    [Theory]
    [InlineData(5_000L, "warning", "Max projection lag, warning")]
    [InlineData(200_000L, "danger", "Max projection lag, critical")]
    [InlineData(0L, "", "Max projection lag")]
    public async Task A_toned_lag_tile_says_the_tone_in_a_word_because_a_colour_alone_says_nothing_to_a_reader_who_cannot_see_it(long lag, string tone, string label)
    {
        using StudioComponentContext context = await ScopedAsync();
        context.ProjectionData.HighWaterMark = 1_000 + lag;
        context.ProjectionData.WithProjection("OrderSummary", sequence: 1_000);

        var page = context.Render<Overview>();

        page.StatLinkTone(label).Should().Be(tone);
        page.StatLinkLabels().Where(static x => x.StartsWith("Max projection lag", StringComparison.Ordinal)).Should().Equal(label);
    }

    [Fact]
    public async Task A_health_report_that_could_not_be_read_is_a_warning_tile_and_one_not_yet_read_has_no_tone()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.Health.Failure = new InvalidOperationException("the sweep could not run");

        var page = context.Render<Overview>();

        page.WaitForAssertion(() => page.StatLinkValue("Health").Should().Be("unknown"));
        page.StatLinkTone("Health").Should().Be("warning", "an unknown health is as much a warning as an unknown dead-letter count");
    }

    [Fact]
    public async Task A_health_report_not_yet_read_is_checking_and_has_no_tone_until_it_is_read()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.Health.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var page = context.Render<Overview>();

        page.WaitForAssertion(() => context.Health.Requests.Should().NotBeEmpty());
        page.StatLinkValue("Health").Should().Be("checking");
        page.StatLinkTone("Health").Should().BeEmpty("a report that has not come back is not a warning");

        context.Health.Hold.SetResult();

        page.WaitForAssertion(() => page.StatLinkValue("Health").Should().Be("nothing to report"));
        page.StatLinkTone("Health").Should().BeEmpty();
    }

    [Fact]
    public async Task When_the_counts_read_throws_the_error_notice_is_the_one_main_content()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.CountsException = new InvalidOperationException("the events table is gone");

        var page = context.Render<Overview>();

        IElement main = page.FindAll("[data-ms-main]").Should().ContainSingle().Subject;
        main.QuerySelector(".ms-error-alert")!.TextContent.Should().Contain("InvalidOperationException was thrown; event 9238 in the server log says why");
        page.FindAll(".ms-overview-projections").Should().BeEmpty("no counts, no projection table: the notice is the main content");
    }

    [Fact]
    public async Task When_the_counts_cannot_be_read_the_error_notice_is_the_one_main_content()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.Counts = EventStoreCounts.Failed(new EventDataError("relation \"mt_events\" does not exist", "42P01", false));

        var page = context.Render<Overview>();

        IElement main = page.FindAll("[data-ms-main]").Should().ContainSingle().Subject;
        main.QuerySelector(".ms-error-alert")!.TextContent.Should().Contain("[42P01]");
    }

    private static async Task<StudioComponentContext> ScopedAsync()
    {
        var context = new StudioComponentContext();
        context.StoreInfo.WithStore();
        await context.ReadyAsync();
        return context;
    }
}
