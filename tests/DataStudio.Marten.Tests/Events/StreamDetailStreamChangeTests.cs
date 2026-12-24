using Bunit;

using DataStudio.StoreKit.Components.Pages.Events;
using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Components;

using StreamState = DataStudio.StoreKit.Services.Events.StreamState;

namespace DataStudio.Marten.Tests.Events;

/// <summary>
/// SEC1 M1 and L2 on Stream detail: nothing drawn for one stream, or under one scope, survives into the next.
/// </summary>
/// <remarks>
/// <para>
/// <b>M1.</b> The page kept the previous stream's state while the next id loaded, so its header, its Archive
/// button and its time-travel panel stayed drawn - and every handler on them acts on <c>Id</c>, which was already
/// the new one. A version step dispatched in that window replayed the new id under the old stream's panel. The
/// service now proves a stream is the scope's before it replays it, which is the enforcement; the page
/// draws nothing of the old stream once the id has moved, which is what keeps the window from existing at all.
/// </para>
/// </remarks>
public class StreamDetailStreamChangeTests
{
    private const string First = "11111111-aaaa-4111-8111-111111111111";
    private const string Second = "22222222-bbbb-4222-8222-222222222222";

    [Fact]
    public async Task Changing_the_id_clears_the_time_travel_panel_before_the_next_stream_is_read()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[First] = Stream(First);
        context.EventData.StreamStates[Second] = Stream(Second);
        context.EventData.Candidates.Add(new AggregateTypeCandidate(
            typeof(TimeTravelOrder), "TimeTravelOrder", "X.TimeTravelOrder", AggregateCandidateSource.SingleStreamProjection));

        context.Navigate(Url(First));
        IRenderedComponent<StreamDetail> page = context.Render<StreamDetail>();

        page.FindAll(".ms-time-travel").Should().ContainSingle("the premise: the first stream's panel is drawn");
        page.Markup.Should().Contain(First);

        // The next stream's read is held, so the page is caught exactly between the id moving and the answer.
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        context.EventData.StreamGates[Second] = held;

        // A link to another stream: the address moves, and the router hands the same page its new query parameters.
        context.Navigate(Url(Second));
        page.Render();

        page.Instance.Id.Should().Be(Second, "the premise: the page has the next id");
        page.WaitForAssertion(() => page.FindAll(".ms-loading-spinner").Should().NotBeEmpty("the page waits for the next stream"));
        page.FindAll(".ms-time-travel").Should().BeEmpty(
            "the first stream's panel would replay the second id - nothing drawn for the old stream may carry the new id's handlers");
        page.FindAll("h1 .ms-detail-id").Should().BeEmpty("nor its identity");
        page.Markup.Should().NotContain(First, "nothing of the first stream is on screen while the second loads");

        held.SetResult();

        page.WaitForAssertion(() => page.FindAll(".ms-time-travel").Should().ContainSingle("the second stream's own panel, once it is read"));
        page.Find("h1 .ms-detail-id").TextContent.Should().Contain(Second);
    }

    /// <summary>
    /// SEC1-fix F3: a replay that answers after the page has moved to another stream is the previous stream's aggregate,
    /// and is not drawn under the next stream's header.
    /// </summary>
    [Fact]
    public async Task A_replay_that_answers_after_the_stream_changed_is_dropped()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[First] = Stream(First);
        context.EventData.StreamStates[Second] = Stream(Second);
        context.EventData.Candidates.Add(new AggregateTypeCandidate(
            typeof(TimeTravelOrder), "TimeTravelOrder", "X.TimeTravelOrder", AggregateCandidateSource.SingleStreamProjection));
        context.EventData.Snapshot = new AggregateSnapshot("TimeTravelOrder", 2, "{\"first\":1}", true);

        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        context.EventData.ReplayGate = held;

        context.Navigate(Url(First) + "&agg=X.TimeTravelOrder&v=2");
        IRenderedComponent<StreamDetail> page = context.Render<StreamDetail>();

        // Not awaited: the replay waits on the gate, and the click's task with it.
        Task replaying = page.Find(".ms-time-travel button.ms-btn-primary").ClickAsync(new());

        context.Navigate(Url(Second) + "&agg=X.TimeTravelOrder&v=2");
        page.Render();
        page.WaitForAssertion(() => page.Find("h1 .ms-detail-id").TextContent.Should().Contain(Second));

        held.SetResult();
        await replaying;

        page.WaitForAssertion(() => page.FindAll(".ms-time-travel button.ms-btn-primary").Should().NotBeEmpty());
        page.FindAll(".ms-time-travel-json").Should().BeEmpty("the first stream's aggregate is not drawn under the second stream's header");
    }

    /// <summary>
    /// SEC1-fix F3: Load more during a reload of the same stream. The flag that offered it was the previous load's, so the
    /// first window was fetched twice and two rows shared one <c>@key</c>, which ends the circuit. The reload offers no
    /// Load more until its own first window says there is more.
    /// </summary>
    [Fact]
    public async Task Load_more_is_not_offered_while_the_same_stream_reloads()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[First] = Stream(First);

        EventPage window = new([FakeEventDataService.Event(1, version: 1), FakeEventDataService.Event(2, version: 2)], 2, true);
        context.EventData.StreamWindows.Enqueue(window);

        IRenderedComponent<StreamDetail> page = Render(context, First);

        // The second window is lost with its connection: the first stays on screen, and Retry reads the stream again.
        context.EventData.StreamWindowFailure = new InvalidOperationException("the connection was lost");
        await page.Find(".ms-timeline-more button").ClickAsync(new());
        page.Find(".ms-error-alert").TextContent.Should().Contain("InvalidOperationException was thrown; event 9238 in the server log says why");
        page.FindAll(".ms-timeline-more button").Should().ContainSingle("the premise: the first window said there is more");

        // The reload's read of the stream is held, so the page is caught mid-reload.
        context.EventData.StreamWindowFailure = null;
        context.EventData.StreamWindows.Enqueue(window);
        context.EventData.StreamWindows.Enqueue(window);
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        context.EventData.StreamGates[First] = held;

        // Not awaited: the retry waits on the gate, and the click's task with it.
        Task reloading = page.Find(".ms-error-alert button").ClickAsync(new());

        page.WaitForAssertion(() => page.FindAll(".ms-event-card").Should().BeEmpty("the reload cleared the timeline"));
        page.FindAll(".ms-timeline-more button").Should().BeEmpty("nothing is known yet about this load's windows");

        held.SetResult();
        await reloading;

        page.WaitForAssertion(() => page.FindAll(".ms-event-card").Should().HaveCount(2, "the first window once, not twice"));
    }

    /// <summary>
    /// SEC1-fix2: under per-tenant event sequences, "All tenants" can list two tenants' events with one <c>seq_id</c>.
    /// Keyed by sequence alone the two rows were siblings under one <c>@key</c>, which ends the circuit; they are keyed
    /// by tenant and sequence, on Stream detail and on the feed, and render twice as two cards, re-render included.
    /// </summary>
    [Fact]
    public async Task Two_tenants_events_with_one_sequence_are_two_rows_on_the_timeline_and_the_feed()
    {
        using StudioComponentContext context = await NewContextAsync();
        context.EventData.StreamStates[First] = Stream(First);

        EventRow acme = FakeEventDataService.Event(5, version: 1, streamId: First) with { TenantId = "acme" };
        EventRow globex = FakeEventDataService.Event(5, version: 1, streamId: First) with { TenantId = "globex" };
        context.EventData.StreamWindows.Enqueue(new EventPage([acme, globex], 5, false));
        context.EventData.Feed = new EventPage([acme, globex], 5, false);

        IRenderedComponent<StreamDetail> page = Render(context, First);
        page.FindAll(".ms-event-card").Should().HaveCount(2);
        page.Invoking(static x => x.Render()).Should().NotThrow("a second render diffs the keys, which is where a duplicate throws");

        IRenderedComponent<Feed> feed = context.Render<Feed>();
        feed.FindAll(".ms-event-card").Should().HaveCount(2);
        feed.Invoking(static x => x.Render()).Should().NotThrow();
    }

    private static StreamState Stream(string id) =>
        new(
            id,
            Exists: true,
            "Order",
            3,
            new DateTimeOffset(2026, 9, 1, 8, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 9, 14, 9, 0, 0, TimeSpan.Zero),
            IsArchived: false,
            TenantId: null);

    private static string Url(string id) => "studio/marten/events/streams/s?id=" + id;

    private static IRenderedComponent<StreamDetail> Render(StudioComponentContext context, string id)
    {
        context.Navigate(Url(id));
        return context.Render<StreamDetail>();
    }

    private static async Task<StudioComponentContext> NewContextAsync()
    {
        var context = new StudioComponentContext();
        await context.ReadyAsync();
        return context;
    }
}
