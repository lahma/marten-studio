using AngleSharp.Dom;

using Bunit;

using DataStudio.StoreKit.Components.Pages.Events;
using DataStudio.Marten.Services;
using DataStudio.Marten.Services.Events;
using DataStudio.Marten.Tests.Components;

using StreamState = DataStudio.StoreKit.Services.Events.StreamState;
using DataStudio.Marten.Tests.Support;

namespace DataStudio.Marten.Tests.Events;

/// <summary>
/// The stream detail page: the header, the timeline, the binary indicator, the metadata chips, the
/// time-travel panel and the tags on the timeline.
/// </summary>
public class StreamDetailTests
{
    private const string StreamId = "11111111-1111-1111-1111-111111111111";

    [Fact]
    public async Task Without_an_id_the_page_says_so_rather_than_reading_anything()
    {
        using StudioComponentContext context = await NewContextAsync();

        IRenderedComponent<StreamDetail> page = context.Render<StreamDetail>();

        page.Find(".ms-empty-title").TextContent.Should().Be("No stream asked for");
        context.EventData.StreamStates.Should().BeEmpty();
    }

    [Fact]
    public async Task The_header_carries_the_id_the_type_the_version_and_the_archived_banner()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream(archived: true, tenantId: "acme");

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Markup.Should().Contain(StreamId);
        page.TextOfAll(".ms-event-chip").Should().Contain("Order");
        page.TextOfAll(".ms-event-flag").Should().Contain("version 3");
        page.TextOfAll(".ms-event-flag").Should().Contain("tenant acme");
        page.FindAll(".ms-event-flag").Where(static x => !x.ClassList.Contains("ms-event-flag-archived")).Should().OnlyContain(static x => ChipTones.Of(x).Length == 0, "a version or a tenant flag has no tone");
        page.Find(".ms-alert-warning").TextContent.Should().Contain("This stream is archived.");
    }

    /// <summary>
    /// The binary payload is reported and never read: the column is not even in the select list, so what
    /// the card can say is how many bytes there are.
    /// </summary>
    [Fact]
    public async Task An_event_with_a_binary_payload_shows_the_indicator_and_no_body()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage(
            [FakeEventDataService.Event(1, json: null, hasBinary: true, binaryLength: 4096)], 1, false));

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find(".ms-event-binary").TextContent.Should().Contain("binary payload, 4,096 bytes");
        page.Markup.Should().Contain("payload is binary");
    }

    [Fact]
    public async Task A_payload_whose_size_the_database_could_not_report_says_so_rather_than_zero()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage(
            [FakeEventDataService.Event(1, json: null, hasBinary: true, binaryLength: null)], 1, false));

        Render(context).Find(".ms-event-binary").TextContent.Should().Contain("size unknown");
    }

    /// <summary>One chip per optional column the store actually has - discovered, not assumed.</summary>
    [Fact]
    public async Task Every_optional_column_the_store_has_becomes_a_metadata_chip()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage(
            [
                FakeEventDataService.Event(1, metadata: new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["correlation_id"] = "corr-7",
                    ["user_name"] = "ops",
                    ["headers"] = null,
                }),
            ],
            1,
            false));

        IRenderedComponent<StreamDetail> page = Render(context);

        page.TextOfAll(".ms-event-meta-key").Should().Contain("correlation_id").And.Contain("user_name");
        page.TextOfAll(".ms-event-meta-value").Should().Contain("corr-7").And.Contain("ops");

        // A column that exists but is null on this row is not a chip: an empty chip reads as a value.
        page.TextOfAll(".ms-event-meta-key").Should().NotContain("headers");
    }

    /// <summary>
    /// Selecting a version is a selection, not a request for the viewer's controls. The timeline
    /// repeated the whole JSON toolbar on every version, and auto-opening the selected card's would only
    /// move it around: the toolbar is per card and arrives when "Event actions" is pressed on that card.
    /// </summary>
    [Fact]
    public async Task Selecting_a_card_does_not_open_its_viewer_toolbar()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage(
            [FakeEventDataService.Event(1, version: 1), FakeEventDataService.Event(2, version: 2)], 2, false));

        IRenderedComponent<StreamDetail> page = Render(context);

        page.FindAll(".ms-event-card").Should().HaveCount(2);
        page.FindAll(".ms-json-toolbar").Should().BeEmpty();

        await page.FindAll(".ms-event-card")[0].ClickAsync(new());

        page.FindAll(".ms-timeline-item-selected").Should().ContainSingle();
        page.FindAll(".ms-json-toolbar").Should().BeEmpty("selecting a version is not asking for Raw and Download");

        await page.FindAll(".ms-event-card-more")[0].ClickAsync(new());

        page.FindAll(".ms-json-toolbar").Should().ContainSingle();
    }

    /// <summary>
    /// The card's own buttons are not the card: in a timeline the card is the version selector, so
    /// copying a body or opening its controls must not move the selection.
    /// </summary>
    [Fact]
    public async Task A_cards_own_buttons_do_not_select_the_version_under_them()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage(
            [FakeEventDataService.Event(1, version: 1), FakeEventDataService.Event(2, version: 2)], 2, false));

        IRenderedComponent<StreamDetail> page = Render(context);

        await page.FindAll(".ms-event-card-copy")[0].ClickAsync(new());
        await page.FindAll(".ms-event-card-more")[0].ClickAsync(new());

        page.FindAll(".ms-timeline-item-selected").Should().BeEmpty();
        context.CurrentUri.Should().NotContain("&v=", "nothing was selected, so nothing went into the URL");
    }

    /// <summary>A stream's own timeline says nothing about the stream on every card in it.</summary>
    [Fact]
    public async Task A_timeline_card_does_not_repeat_the_stream_id()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage(
            [FakeEventDataService.Event(1, version: 1)], 1, false));

        IRenderedComponent<StreamDetail> page = Render(context);

        page.FindAll(".ms-event-card .ms-event-card-stream").Should().BeEmpty();
        page.FindAll(".ms-event-card .ms-event-card-header").Should().ContainSingle();
    }

    [Fact]
    public async Task A_skipped_event_wears_the_flag()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage(
            [FakeEventDataService.Event(1, isSkipped: true)], 1, false));

        var skipped = Render(context).FindAll(".ms-event-flag-skipped");
        skipped.Should().NotBeEmpty();
        skipped.Should().OnlyContain(static x => ChipTones.Of(x) == "danger", "a skipped event is drawn in the danger tone");
    }

    /// <summary>
    /// The picker falls back to the store's document types when no single-stream projection matches, and
    /// says which is which - including that the fallback is a guess. Nothing says a document type can
    /// aggregate this stream, and Marten throws when it cannot, so the option that promises nothing has
    /// to say so.
    /// </summary>
    [Fact]
    public async Task The_time_travel_picker_falls_back_to_the_stores_document_types()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.Candidates.Add(
            new AggregateTypeCandidate(typeof(TimeTravelNote), "TimeTravelNote", "X.TimeTravelNote", AggregateCandidateSource.DocumentType));

        IRenderedComponent<StreamDetail> page = Render(context);

        page.TextOfAll("#ms-time-travel-type option").Should()
            .Equal("Pick an aggregate type", "TimeTravelNote (try any type - may fail)");
    }

    [Fact]
    public async Task A_projection_candidate_says_that_it_came_from_a_projection()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.Candidates.Add(new AggregateTypeCandidate(
            typeof(TimeTravelOrder), "TimeTravelOrder", "X.TimeTravelOrder", AggregateCandidateSource.SingleStreamProjection));

        Render(context).TextOfAll("#ms-time-travel-type option").Should()
            .Contain("TimeTravelOrder (single-stream projection)");
    }

    [Fact]
    public async Task With_no_candidate_at_all_the_panel_says_there_is_nothing_to_replay_into()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();

        Render(context).Find(".ms-time-travel").TextContent.Should()
            .Contain("nothing to replay this stream");
    }

    [Fact]
    public async Task Replaying_renders_the_aggregate_with_the_json_viewer()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.Candidates.Add(new AggregateTypeCandidate(
            typeof(TimeTravelOrder), "TimeTravelOrder", "X.TimeTravelOrder", AggregateCandidateSource.SingleStreamProjection));
        context.EventData.Snapshot = new AggregateSnapshot("TimeTravelOrder", 2, "{\"total\":42}", true);

        IRenderedComponent<StreamDetail> page = Render(context, "&agg=X.TimeTravelOrder&v=2");

        await page.Find(".ms-time-travel button.ms-btn-primary").ClickAsync(new());

        page.Find(".ms-time-travel-json").TextContent.Should().Contain("total");
    }

    /// <summary>A replay that produced nothing is a fact, not an empty viewer.</summary>
    [Fact]
    public async Task A_replay_that_produced_nothing_says_so()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.Candidates.Add(new AggregateTypeCandidate(
            typeof(TimeTravelOrder), "TimeTravelOrder", "X.TimeTravelOrder", AggregateCandidateSource.SingleStreamProjection));
        context.EventData.Snapshot = AggregateSnapshot.NotFound("TimeTravelOrder", 2);

        IRenderedComponent<StreamDetail> page = Render(context, "&agg=X.TimeTravelOrder&v=2");

        await page.Find(".ms-time-travel button.ms-btn-primary").ClickAsync(new());

        page.Find(".ms-time-travel").TextContent.Should().Contain("produced nothing");
    }

    /// <summary>
    /// Marten answers <see langword="null" /> for four different facts, and rendering all four as
    /// "produced nothing" is how somebody spends twenty minutes looking for a bug in their aggregate. An
    /// archived stream and a version past the end are things the visitor did, not things the aggregate
    /// did, and each one names what to do about it.
    /// </summary>
    [Theory]
    [InlineData(AggregateMissingReason.StreamArchived, "archived")]
    [InlineData(AggregateMissingReason.VersionPastEnd, "ends at version 3")]
    [InlineData(AggregateMissingReason.StreamMissing, "no such stream")]
    [InlineData(AggregateMissingReason.TenantRequired, "Pick a tenant")]
    [InlineData(AggregateMissingReason.NoAggregate, "produced nothing")]
    internal async Task A_replay_that_produced_nothing_says_which_kind_of_nothing(
        AggregateMissingReason reason,
        string expected)
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.Candidates.Add(new AggregateTypeCandidate(
            typeof(TimeTravelOrder), "TimeTravelOrder", "X.TimeTravelOrder", AggregateCandidateSource.SingleStreamProjection));
        context.EventData.Snapshot = AggregateSnapshot.NotFound("TimeTravelOrder", 5, reason, streamVersion: 3);

        IRenderedComponent<StreamDetail> page = Render(context, "&agg=X.TimeTravelOrder&v=2");

        await page.Find(".ms-time-travel button.ms-btn-primary").ClickAsync(new());

        page.Find(".ms-time-travel-empty").TextContent.Should().Contain(expected);
    }

    // ------------------------------------------------------------------------------------------------
    // UX3-DETAIL-STORE (D55): the detail shape
    // ------------------------------------------------------------------------------------------------

    /// <summary>The title is the stream's identity: the breadcrumb back to the list, and the id with its copy button. The h1 stays for a screen reader.</summary>
    [Fact]
    public async Task The_title_is_the_streams_identity_with_a_way_back_to_the_list()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream(tenantId: "acme");

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find("h1").TextContent.Should().Be("Stream " + StreamId, "a visitor moving by headings hears which stream it is: the name, a space, then the id");
        page.Find("h1 .ms-detail-id").TextContent.Should().Be(StreamId);
        page.FindAll("h1 button").Should().BeEmpty("the copy button is beside the title, not in the heading");
        page.Find(".ms-page-head-title > .ms-copy-button").GetAttribute("aria-label").Should().Be("Copy stream id");
        page.FindAll(".ms-copy-badge").Should().BeEmpty("the id is said once, in the heading");
        page.Find(".ms-detail-crumb a").TextContent.Should().Be("Streams");
        page.Find(".ms-detail-crumb a").GetAttribute("href").Should().Contain("/events/streams");
    }

    /// <summary>What the page says about the stream is one line under the title, and none of it is said twice.</summary>
    [Fact]
    public async Task The_identity_line_says_the_type_the_version_the_tenant_and_when_once()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream(tenantId: "acme");

        IRenderedComponent<StreamDetail> page = Render(context);

        string line = page.Find(".ms-page-identity").TextContent;
        line.Should().Contain("Order").And.Contain("version 3").And.Contain("tenant acme").And.Contain("created").And.Contain("last event");
        page.FindAll(".ms-kv").Should().BeEmpty("the created and last-event rows are the identity line's now");
    }

    /// <summary>The page reads a stream and changes nothing, whatever a host turned on: no menu, no dialog, no danger button and no refusal of a write.</summary>
    [Fact]
    public async Task The_page_offers_no_write_with_every_capability_on()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.WithAllCapabilities();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage([FakeEventDataService.Event(1)], 1, false));

        IRenderedComponent<StreamDetail> page = Render(context);

        page.FindAll(".ms-event-card").Should().ContainSingle("the premise: the stream is on screen");
        page.FindAll("dialog, .ms-btn-danger, .ms-write-refusal, .ms-capability-disabled").Should().BeEmpty();
        page.FindAll(".ms-page-head .ms-menu").Should().BeEmpty("the only menu on the page is the JSON viewer's, in an event's card");
        page.FindAll(".ms-page-head-actions .ms-btn").Select(static x => x.TextContent.Trim()).Should().Equal("Open in feed");
    }

    /// <summary>The timeline is the main content, and the time-travel panel stays at its side.</summary>
    [Fact]
    public async Task The_timeline_is_the_main_content_and_the_time_travel_panel_stays_beside_it()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();

        IRenderedComponent<StreamDetail> page = Render(context);

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-stream-timeline-pane");
        page.Find("[data-ms-main] .ms-section-title").TextContent.Should().Be("Timeline");
        page.Find(".ms-stream-panes .ms-time-travel").Should().NotBeNull();
    }

    /// <summary>An archived stream says so in one alert under the identity line.</summary>
    [Fact]
    public async Task An_archived_stream_is_one_alert()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream(archived: true);

        IRenderedComponent<StreamDetail> page = Render(context);

        page.FindAll(".ms-alert").Should().ContainSingle().Which.ClassList.Should().Contain("ms-stream-archived");
        page.Find(".ms-stream-archived").TextContent.Should().Contain("This stream is archived.").And.Contain(MartenStoreText.Instance.ArchivedStreamNote);
    }

    // ------------------------------------------------------------------------------------------------
    // Tags on the timeline
    // ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_timeline_event_shows_its_tags_each_linking_to_the_feed_filtered_by_it()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage(
            [FakeEventDataService.Event(1) with { Tags = [new EventTag("customer", "acme-1")] }], 1, false)
        {
            TagLoad = EventTagLoad.Loaded,
        });

        IRenderedComponent<StreamDetail> page = Render(context);

        IElement chip = page.Find(".ms-event-tag-chip");
        chip.QuerySelector(".ms-event-meta-key")!.TextContent.Should().Be("customer");
        chip.QuerySelector("a")!.GetAttribute("href").Should().Contain("marten/events/feed").And.Contain("tag=customer%3Dacme-1");
        page.FindAll(".ms-event-tags-note").Should().BeEmpty();
    }

    [Fact]
    public async Task Deferred_tags_are_offered_and_loaded_on_request()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[StreamId] = Stream();
        context.EventData.StreamWindows.Enqueue(new EventPage([FakeEventDataService.Event(1)], 1, false)
        {
            TagLoad = EventTagLoad.Deferred(EventTagText.Deferred("mt_event_tag_customer", 10_000)),
        });
        context.EventData.TagRead = new EventTagRead([new EventTagRow(1, null, new EventTag("customer", "acme-1"))]);

        IRenderedComponent<StreamDetail> page = Render(context);

        page.Find(".ms-event-tags-note").TextContent.Should().Contain("mt_event_tag_customer");
        page.FindAll(".ms-event-tag-chip").Should().BeEmpty("nothing is read until the visitor asks");

        await page.Find(".ms-event-tags-load").ClickAsync(new());

        page.WaitForAssertion(() => page.FindAll(".ms-event-tag-chip").Should().ContainSingle());
        context.EventData.TagReads.Should().ContainSingle().Which.Should().Equal(1L);
        page.FindAll(".ms-event-tags-note").Should().BeEmpty();
    }

    private static StreamState Stream(bool archived = false, string? tenantId = null) =>
        new(
            StreamId,
            Exists: true,
            "Order",
            3,
            new DateTimeOffset(2026, 9, 1, 8, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 9, 14, 9, 0, 0, TimeSpan.Zero),
            archived,
            tenantId);

    private static IRenderedComponent<StreamDetail> Render(StudioComponentContext context, string extra = "")
    {
        context.Navigate("studio/marten/events/streams/s?id=" + StreamId + extra);
        return context.Render<StreamDetail>();
    }

    private static async Task<StudioComponentContext> NewContextAsync()
    {
        var context = new StudioComponentContext();
        await context.ReadyAsync();
        return context;
    }
}
