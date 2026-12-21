using AngleSharp.Dom;

using Bunit;

using DataStudio.Marten.Tests.Components;

using DataStudio.StoreKit.Components.Pages.Projections;

using EventTypesPage = DataStudio.StoreKit.Components.Pages.Events.EventTypes;
using ProjectionsPage = DataStudio.StoreKit.Components.Pages.Projections.Projections;

namespace DataStudio.Marten.Tests.Events;

/// <summary>
/// 1.2, M6: the cross-links into the Event flow - "Show its flow" on each Projections row and Event types row, and the row
/// anchor the flow links to.
/// </summary>
public class EventFlowLinksTests
{
    // ---------------------------------------------------------------------------------------------
    // The anchors
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("DailySales", "projection-DailySales")]
    [InlineData("Order Summary", "projection-Order-Summary")]
    [InlineData("a/b?c=d#e", "projection-a-b-c-d-e")]
    public void The_row_anchor_is_an_element_id(string name, string anchor)
    {
        EventLinks.ProjectionAnchor(name).Should().Be(anchor);
    }

    [Fact]
    public void A_link_to_a_projection_carries_the_scope_and_ends_in_its_anchor()
    {
        string link = EventLinks.ToProjection(new DataStudio.Database.Services.StudioScope("default", "db1", null), "DailySales");

        link.Should().Be("marten/projections?store=default&db=db1#projection-DailySales");
    }

    // ---------------------------------------------------------------------------------------------
    // The Projections page
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Each_projection_row_has_an_anchor_and_a_link_to_its_flow_that_carries_the_scope()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        IElement row = page.Find("tr[data-projection='DailySales']");
        row.GetAttribute("id").Should().Be("projection-DailySales");
        IElement link = row.QuerySelector("a.ms-projection-flow-link")!;
        link.TextContent.Should().Be("Show its flow");
        link.GetAttribute("href").Should().StartWith("marten/events/flow?projection=DailySales").And.Contain("store=default");
    }

    // ---------------------------------------------------------------------------------------------
    // The Event types page and the flow's own links
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Each_registered_event_type_links_to_its_flow_and_an_unregistered_one_does_not()
    {
        await using StudioComponentContext context = new StudioComponentContext();
        context.EventData.TypesWithoutCounts = new EventTypeList(
            [new EventTypeInfo("OrderPlaced", "Sample.OrderPlaced", true), new EventTypeInfo("legacy", null, false)], false);
        await context.ReadyAsync();

        IRenderedComponent<EventTypesPage> page = context.Render<EventTypesPage>();

        IReadOnlyList<IElement> links = page.FindAll("a.ms-event-flow-link");
        links.Should().ContainSingle();
        links[0].GetAttribute("href").Should().StartWith("marten/events/flow?type=OrderPlaced").And.Contain("store=default");
    }

    [Fact]
    public async Task The_flow_links_each_projection_to_its_row_on_the_projections_page()
    {
        await using StudioComponentContext context = new StudioComponentContext();
        context.EventData.EventFlow = new EventFlowResult(EventFlowFixtures.Sample(), null);
        await context.ReadyAsync();
        context.Navigate("studio/marten/events/flow");

        IRenderedComponent<DataStudio.StoreKit.Components.Pages.Events.EventFlow> page = context.Render<DataStudio.StoreKit.Components.Pages.Events.EventFlow>();

        page.Find("tr[data-source='Orders'] a.ms-flow-source-link").GetAttribute("href").Should().StartWith("marten/projections?").And.EndWith("#projection-Orders");
    }

    [Fact]
    public async Task A_flow_link_is_drawn_only_when_the_page_gave_one()
    {
        await using StudioComponentContext context = new StudioComponentContext();

        foreach (string? href in new string?[] { null, string.Empty })
        {
            IRenderedComponent<ProjectionRow> row = context.Render<ProjectionRow>(parameters => parameters
                .Add(x => x.Name, "DailySales")
                .Add(x => x.Lifecycle, "Async")
                .Add(x => x.FlowHref, href));

            row.FindAll("a.ms-projection-flow-link").Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Opening_the_projections_page_does_not_read_the_event_flow()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();
        page.WaitForElement("tr[data-projection='DailySales']");

        context.EventData.EventFlowReads.Should().Be(0, "the flow is read on the Event flow page, never to draw the rows");
    }

    [Fact]
    public async Task The_row_header_is_named_by_the_projection_and_its_lifecycle_and_the_link_names_what_it_is_for()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();

        IElement row = page.Find("tr[data-projection='DailySales']");
        IElement header = row.QuerySelector("th")!;
        string[] named = header.GetAttribute("aria-labelledby")!.Split(' ');
        named.Should().HaveCount(2);
        named.Select(id => row.QuerySelector("#" + id)!.TextContent.Trim()).Should().Equal("DailySales", "Async");
        row.QuerySelector("a.ms-projection-flow-link")!.GetAttribute("aria-label").Should().Be("Show its flow: DailySales");
        header.QuerySelector("a.ms-projection-flow-link").Should().NotBeNull("inline after the badges, and outside the header's name");
    }

    [Fact]
    public async Task The_page_scrolls_once_to_the_row_an_address_fragment_names_after_the_rows_are_drawn()
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();
        context.Navigate("studio/marten/projections#projection-DailySales");

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();
        page.WaitForElement("tr[data-projection='DailySales']");

        page.WaitForAssertion(() => context.JSInterop.Invocations["martenStudio.scroll.intoView"].Should().ContainSingle()
            .Which.Arguments.Should().Equal("projection-DailySales", "start"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("#other-DailySales")]
    public async Task An_address_that_names_no_projection_row_scrolls_nothing(string fragment)
    {
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();
        context.Navigate("studio/marten/projections" + fragment);

        IRenderedComponent<ProjectionsPage> page = context.Render<ProjectionsPage>();
        page.WaitForElement("tr[data-projection='DailySales']");

        context.JSInterop.Invocations["martenStudio.scroll.intoView"].Should().BeEmpty();
    }

    [Fact]
    public void The_fragment_is_prefix_checked_and_bounded()
    {
        EventLinks.ProjectionFragment("http://x/marten/projections#projection-A%20b").Should().Be("projection-A b");
        EventLinks.ProjectionFragment("http://x/marten/projections#finding-a").Should().BeNull();
        EventLinks.ProjectionFragment("http://x/marten/projections").Should().BeNull();
        EventLinks.ProjectionFragment("http://x/marten/projections#projection-" + new string('a', 300)).Should().BeNull();
    }

    [Fact]
    public void A_flow_link_for_one_projection_filters_by_its_name_alone()
    {
        EventLinks.ToFlow(null, "Orders").Should().Be("marten/events/flow?projection=Orders");
    }

    [Fact]
    public async Task A_composites_member_links_to_the_composites_row_and_shards_have_no_row_of_their_own()
    {
        EventFlowModel model = new(
            [EventFlowFixtures.Event("a")],
            [
                EventFlowFixtures.Source("Outer", FlowSourceKind.Composite),
                EventFlowFixtures.Source("Inner", FlowSourceKind.Composite, composite: "Outer"),
                EventFlowFixtures.Source("Member", composite: "Inner"),
                EventFlowFixtures.Source("Plain"),
            ],
            [new("a", "Member", null), new("a", "Plain", null)],
            [],
            [],
            [],
            null);
        await using StudioComponentContext context = new StudioComponentContext();
        context.EventData.EventFlow = new EventFlowResult(model, null);
        await context.ReadyAsync();
        context.Navigate("studio/marten/events/flow");

        IRenderedComponent<DataStudio.StoreKit.Components.Pages.Events.EventFlow> page = context.Render<DataStudio.StoreKit.Components.Pages.Events.EventFlow>();

        page.Find("tr[data-source='Member'] a.ms-flow-source-link").GetAttribute("href").Should().EndWith("#projection-Outer");
        page.Find("tr[data-source='Inner'] a.ms-flow-source-link").GetAttribute("href").Should().EndWith("#projection-Outer");
        page.Find("tr[data-source='Plain'] a.ms-flow-source-link").GetAttribute("href").Should().EndWith("#projection-Plain");
        page.Find("tr[data-source='Outer'] a.ms-flow-source-link").GetAttribute("href").Should().EndWith("#projection-Outer");
    }
}
