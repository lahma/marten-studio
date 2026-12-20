using AngleSharp.Dom;

using Bunit;

using DataStudio.Marten.Tests.Documents;
using DataStudio.Marten.Tests.Events;
using DataStudio.Marten.Tests.Support;
using DataStudio.StoreKit.Components.Pages;
using DataStudio.StoreKit.Components.Pages.Events;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// UX3-LISTS-STORE (D55): the store kit's list pages draw the shared header, mark their one main content, keep the notices that change how
/// to read what is on screen, and say nothing standing that belongs in an About. What each page shows is the other tests' business.
/// </summary>
public class ListPagesStoreAnatomyTests
{
    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static IElement Header<T>(IRenderedComponent<T> page)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        page.Find(".ms-page > .ms-page-header");

    /// <summary>A notice that changes how to read the page is visible as it stands: not in a disclosure, not hidden, not in a popover or an About.</summary>
    private static void NotFolded(IElement notice, string what) =>
        notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull(what + " stays visible, and is not folded away");

    private static void MainContentHolds<T>(IRenderedComponent<T> page, string selector)
        where T : Microsoft.AspNetCore.Components.IComponent
    {
        page.FindAll("[data-ms-main]").Should().ContainSingle("a page has exactly one main content")
            .Which.QuerySelector(selector).Should().NotBeNull("the main content is the page's table or list");
    }

    // ------------------------------------------------------------------------------------------------
    // Event types
    // ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Event_types_draws_the_shared_header_with_its_actions_and_its_lead_in_the_about_word_for_word()
    {
        using StudioComponentContext context = new();
        await context.ReadyAsync();
        context.EventData.TypesWithoutCounts = new EventTypeList([new EventTypeInfo("OrderPlaced", "Sample.OrderPlaced", true)], false);

        IRenderedComponent<EventTypes> page = context.Render<EventTypes>();

        IElement header = Header(page);
        header.QuerySelector("h1.ms-page-title")!.TextContent.Should().Be("Event types");
        header.QuerySelectorAll(".ms-page-head-actions > button.ms-btn:not(.ms-about-toggle)").Select(static x => x.TextContent.Trim())
            .Should().Equal("Load counts", "Check shapes");

        IElement toggle = header.QuerySelector("button.ms-about-toggle")!;
        toggle.GetAttribute("data-ms-toggle").Should().Be("about:store/event-types");
        toggle.GetAttribute("aria-expanded").Should().Be("false");

        IElement about = page.Find(".ms-about");
        about.HasAttribute("hidden").Should().BeTrue("the About is closed until asked for");
        about.TextContent.Should().Contain("Every event type this store registers, in the colour it wears everywhere else.")
            .And.Contain("Counts are behind")
            .And.Contain("They are cached for this session once loaded.");
        page.FindAll(".ms-page > p.ms-muted").Select(static x => x.TextContent).Should().NotContain(x => x.Contains("Every event type this store registers"), "the lead is no longer standing text");

        MainContentHolds(page, "table.ms-table");
    }

    [Fact]
    public async Task Event_types_keeps_the_notice_that_counts_are_unknown_visible_beside_the_table()
    {
        using StudioComponentContext context = new();
        await context.ReadyAsync();
        context.EventData.TypesWithoutCounts = new EventTypeList([new EventTypeInfo("OrderPlaced", "Sample.OrderPlaced", true)], false);

        IRenderedComponent<EventTypes> page = context.Render<EventTypes>();

        IElement notice = page.FindAll(".ms-page > p.ms-muted").Should().ContainSingle("a partial result says so on screen").Subject;
        notice.TextContent.Should().Contain("Unknown is not")
            .And.Contain("zero");
        notice.Closest(".ms-about").Should().BeNull();
    }

    // ------------------------------------------------------------------------------------------------
    // Streams
    // ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Streams_draws_the_shared_header_and_the_orders_note_is_a_hint_its_select_names()
    {
        using StudioComponentContext context = new();
        await context.ReadyAsync();
        context.EventData.Streams = new StreamPage([FakeEventDataService.Stream("order-1")], null, false);

        IRenderedComponent<Streams> page = context.Render<Streams>();

        Header(page).QuerySelector("h1.ms-page-title")!.TextContent.Should().Be("Streams");
        page.FindAll(".ms-page-header .ms-about-toggle").Should().BeEmpty("the page has no explanation of its own to put in an About");

        IElement select = page.Find("#ms-streams-order");
        select.GetAttribute("aria-describedby").Should().Be("ms-streams-order-note");
        IElement note = page.Find("#ms-streams-order-note");
        note.TextContent.Should().Contain("\"Recently active\" orders by the highest event sequence per stream")
            .And.Contain("It pages by offset, and the offset is capped.");
        note.Closest(".ms-hint").Should().NotBeNull("the note belongs to its control");
        page.FindAll(".ms-page > p.ms-muted").Should().BeEmpty("the note is not standing text, whichever order is chosen");

        MainContentHolds(page, "table.ms-table");
    }

    // ------------------------------------------------------------------------------------------------
    // Event feed
    // ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_feed_marks_its_timeline_as_the_main_content_and_keeps_its_follow_line_above_it()
    {
        using StudioComponentContext context = new();
        context.Options.Capabilities.RunLinqQueries = true;
        await context.ReadyAsync();
        context.EventData.Feed = new EventPage([FakeEventDataService.Event(7, streamId: "order-17")], 7, false);

        IRenderedComponent<Feed> page = context.Render<Feed>();

        Header(page).QuerySelector("h1.ms-page-title")!.TextContent.Should().Be("Event feed");
        Header(page).QuerySelector(".ms-page-head-actions a.ms-feed-linq-link")!.TextContent.Trim().Should().Be("Query these events with LINQ");

        IElement timeline = page.FindAll("[data-ms-main]").Should().ContainSingle().Subject;
        timeline.ClassList.Should().Contain("ms-timeline");

        IElement follow = page.Find(".ms-follow-bar");
        follow.QuerySelector(".ms-follow-state")!.TextContent.Trim().Should().NotBeEmpty("the live state stays visible as one line");
        NotFolded(follow, "the follow line");
        follow.CompareDocumentPosition(timeline).Should().HaveFlag(DocumentPositions.Following, "the follow line is above the rows it describes");

        // UX3-POLISH: the follow switch stands in the filter row, so the page has no bar of its own for it and the rows start higher.
        follow.Closest(".ms-event-filters").Should().NotBeNull("the follow switch is a cell of the filter row");
        follow.ParentElement!.ClassList.Should().Contain("ms-event-filter-trailing");
        page.FindAll(".ms-page > .ms-follow-bar").Should().BeEmpty("no bar of its own under the filters");
        follow.QuerySelector("input[type=checkbox]")!.ParentElement!.TextContent.Trim().Should().Be("Follow");
        page.Find(".ms-event-filters").Children.Select(static x => x.ClassList.Contains("ms-event-filter-trailing")).ToList()
            .IndexOf(true).Should().Be(page.Find(".ms-event-filters").Children.Length - 2, "the switch stands just before Clear filters");
        page.Find(".ms-event-filters").Children[^1].TextContent.Trim().Should().Be("Clear filters");
    }

    // ------------------------------------------------------------------------------------------------
    // Tenants
    // ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Tenants_draws_the_shared_header_with_refresh_and_keeps_every_notice_visible_above_the_table()
    {
        FakeTenantOverviewService data = new()
        {
            Answer = static (_, _) => new TenantOverview
            {
                Rows = [FakeTenantOverviewService.Row("acme")],
                UnderPolicy = true,
                EventsNotPerTenant = true,
                UntenantedNotCounted = true,
            },
        };
        await using StudioComponentContext context = new(services => services.AddSingleton<ITenantOverviewService>(data));
        await context.ReadyAsync();

        IRenderedComponent<Tenants> page = context.Render<Tenants>();
        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());

        Header(page).QuerySelector("h1.ms-page-title")!.TextContent.Should().Be("Tenants");
        Header(page).QuerySelector(".ms-page-head-actions > button.ms-tenants-refresh")!.TextContent.Trim().Should().Be("Refresh");

        IElement notes = page.Find(".ms-tenants-notes");
        notes.QuerySelectorAll("p.ms-muted").Select(static x => x.ClassList.First(c => c.StartsWith("ms-tenants-", StringComparison.Ordinal)))
            .Should().Equal("ms-tenants-policy", "ms-tenants-events-shared", "ms-tenants-untenanted-uncounted");
        NotFolded(notes, "the notes");
        foreach (IElement note in notes.QuerySelectorAll("p.ms-muted"))
        {
            NotFolded(note, "the note " + note.ClassList.First(c => c.StartsWith("ms-tenants-", StringComparison.Ordinal)));
        }

        page.FindAll(".ms-about").Should().BeEmpty("every note of this page changes how to read the table, so none is moved into an About");

        MainContentHolds(page, "table.ms-tenants-table");
        page.Find(".ms-tenants-filter-apply").Should().NotBeNull("the filter row stays as it was");
    }

    // ------------------------------------------------------------------------------------------------
    // Stores
    // ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Stores_draws_the_shared_header_with_its_two_actions_and_marks_its_stores_as_the_main_content()
    {
        await using StudioComponentContext context = new();
        context.StoreInfo.WithDatabases("default", "Default", "db-a");

        IRenderedComponent<Stores> page = context.Render<Stores>();
        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());

        Header(page).QuerySelector("h1.ms-page-title")!.TextContent.Should().Be("Stores");
        Header(page).QuerySelectorAll(".ms-page-head-actions button.ms-btn").Select(static x => x.TextContent.Trim())
            .Should().Equal("Check all", "Refresh");

        MainContentHolds(page, "table.ms-stores-databases");
        page.Find("[data-ms-main]").QuerySelectorAll("section.ms-stores-store").Should().ContainSingle();
    }

    // ------------------------------------------------------------------------------------------------
    // Documents
    // ------------------------------------------------------------------------------------------------

    [Fact]
    public void Documents_draws_the_shared_header_with_the_collection_and_its_facts_beside_the_title_and_marks_its_table()
    {
        using DocumentsComponentContext context = new();
        context.Data.Rail = FakeDocuments.Rail(documents: [FakeDocuments.Collection("customer")], discovered: [FakeDocuments.Collection("orphan", registered: false)]);
        context.Data.Page = FakeDocuments.Page(rows: [FakeDocuments.Row("1")]);

        IRenderedComponent<DataStudio.StoreKit.Components.Pages.Documents.Documents> page =
            context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>(parameters => parameters.Add(x => x.Alias, "customer"));

        IElement header = page.Find(".ms-doc-collection > .ms-page-header");
        header.QuerySelector("h1.ms-page-title")!.TextContent.Should().Be("Documents");
        header.QuerySelector(".ms-page-head-title .ms-collection-chip, .ms-page-head-title .ms-collection-alias")!.TextContent.Should().Contain("customer");
        header.QuerySelector(".ms-page-head-actions > button.ms-btn")!.TextContent.Trim().Should().Be("Check shapes");

        MainContentHolds(page, "table.ms-doc-table");
    }

    [Fact]
    public void Recent_keeps_the_sentence_that_says_what_it_covers_visible_word_for_word_and_marks_its_table()
    {
        using DocumentsComponentContext context = new();
        context.Data.Rail = FakeDocuments.Rail();
        context.Data.Recent = [new RecentDocument("customer", "1", DateTimeOffset.UnixEpoch, Hue: 0)];

        IRenderedComponent<DataStudio.StoreKit.Components.Pages.Documents.Documents> page =
            context.Render<DataStudio.StoreKit.Components.Pages.Documents.Documents>(parameters => parameters.Add(x => x.Alias, CollectionAliases.Recent));

        page.Find(".ms-doc-collection > .ms-page-header h1.ms-page-title").TextContent.Should().Be("Recently modified", "the pseudo-collection is drawn under its label and never under its key");
        page.FindAll(".ms-about-toggle, .ms-about").Should().BeEmpty("the one sentence of this view says what it covers, so there is nothing left to put in an About");

        IElement scope = page.Find(".ms-doc-collection > p.ms-doc-recent-scope");
        scope.TextContent.Split(Array.Empty<char>(), StringSplitOptions.RemoveEmptyEntries).Should().Equal(
            "The most recently written documents across every collection that keeps mt_last_modified.".Split(' '),
            "the sentence is word for word what it was");
        NotFolded(scope, "the scope sentence");

        MainContentHolds(page, "table.ms-doc-table");
    }
}
