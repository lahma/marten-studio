using Microsoft.Playwright;

namespace DataStudio.Fisher.Tests.Browser;

/// <summary>
/// The store kit's event pages over Fisher's tables: the streams and a stream's detail with its time travel and stepper, the feed, the event types, the event flow, the dead letters the
/// daemon parked, the projections and the Schema page's check and preview (never an apply).
/// </summary>
[Collection(FisherBrowserSuite.Name)]
public sealed class FisherEventsBrowserTests(BrowserSuiteFixture fixture) : FisherBrowserTests(fixture)
{
    private const string StreamId = "00000033-0001-0001-0000-000000000001";

    private static readonly string[] Projections = ["Booking", "DailySales", "OrderSummary", "ShipmentTracker"];

    [BrowserFact]
    public async Task The_streams_list_shows_the_streams_of_both_tenants()
    {
        await AdminAsync("fisher-streams", async studio =>
        {
            await OpenAsync(studio, "events/streams");
            ILocator rows = studio.Page.Locator("table.ms-table tbody tr.ms-table-row");
            await VisibleAsync(rows);
            await ShowsAsync(Content(studio), StreamId);
            await ShowsAsync(Content(studio), "Booking");
            await ShowsAsync(Content(studio), "acme");
            await ShowsAsync(Content(studio), "globex");
        });
    }

    [BrowserFact]
    public async Task A_stream_replays_into_its_aggregate_and_steps_one_event_at_a_time()
    {
        await AdminAsync("fisher-stream-stepper", async studio =>
        {
            // The store is tenanted per event, so a replay runs as one tenant: the stream's own.
            await OpenAsync(studio, "events/streams/s?id=" + StreamId + "&tenant=acme");
            await ShowsAsync(Content(studio), "order_placed");
            await ShowsAsync(Content(studio), "order_shipped");
            await ShowsAsync(Content(studio), "That is the whole stream.");

            await studio.Page.Locator("#ms-time-travel-type").SelectOptionAsync(new SelectOptionValue { Label = "OrderSummary (single-stream projection)" });
            await studio.Page.Locator(".ms-time-travel-actions .ms-button-primary").ClickAsync();
            await ShowsAsync(studio.Page.Locator(".ms-time-travel-json"), "itemCount");
            await ShowsAsync(studio.Page.Locator(".ms-time-travel-json"), "Customer 2");

            await studio.Page.Locator("a.ms-time-travel-step").ClickAsync();
            await ShowsAsync(studio.Page.Locator(".ms-stepper-position"), "version 4 of 4");

            await studio.Page.Locator(".ms-stepper-nav button", new PageLocatorOptions { HasTextString = "Previous" }).ClickAsync();
            await ShowsAsync(studio.Page.Locator(".ms-stepper-position"), "version 3 of 4");

            await studio.Page.Locator(".ms-stepper-nav button", new PageLocatorOptions { HasTextString = "First" }).ClickAsync();
            await ShowsAsync(studio.Page.Locator(".ms-stepper-position"), "version 1 of 4");
        });
    }

    [BrowserFact]
    public async Task The_feed_lists_the_events_the_types_and_the_flow_say_what_reads_them()
    {
        await AdminAsync("fisher-feed-types-flow", async studio =>
        {
            await OpenAsync(studio, "events/feed");
            await ShowsAsync(Content(studio), "Event feed");
            await ShowsAsync(Content(studio), "booking_paid");
            await ShowsAsync(Content(studio), "order_placed");

            await OpenAsync(studio, "events/types");
            await ShowsAsync(Content(studio), "item_added");
            await ShowsAsync(Content(studio), "DataStudio.Sample.Fisher.Domain.Events.ItemAdded");
            await ShowsAsync(Content(studio), "fi_event_tag_customer");

            await OpenAsync(studio, "events/flow");
            await ShowsAsync(Content(studio), "Event flow");
            await VisibleAsync(studio.Page.Locator("tr[data-source='ShipmentTracker']"));
            await ShowsAsync(studio.Page.Locator("tr[data-source='ShipmentTracker']"), "order_shipped");
        });
    }

    [BrowserFact]
    public async Task The_dead_letter_the_daemon_parked_for_the_poison_event_is_listed()
    {
        await AdminAsync("fisher-dead-letters", async studio =>
        {
            // The daemon parks it some seconds after the host starts: wait on the condition.
            await OpenAsync(studio, "events/dead-letters");
            ILocator rows = studio.Page.Locator("table.ms-table tbody tr.ms-table-row:not(.ms-dead-letter-detail)");

            await Assertions.Expect(rows.Filter(new LocatorFilterOptions { HasText = "ShipmentTracker" }).First)
                .ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = Timeout });
            await ShowsAsync(rows.First, "InvalidOperationException");

            await rows.First.Locator("button, a", new LocatorLocatorOptions { HasTextString = "Details" }).First.ClickAsync();
            await ShowsAsync(studio.Page.Locator(".ms-dead-letter-detail"), "POISON");
        });
    }

    [BrowserFact]
    public async Task Projections_lists_the_five_projections_and_one_opens_in_its_flow()
    {
        await AdminAsync("fisher-projections", async studio =>
        {
            await OpenAsync(studio, "projections");
            await ShowsAsync(Content(studio), "Hosted and running");
            await ShowsAsync(Content(studio), "Mode: Solo");

            foreach (string name in Projections)
            {
                await ShowsAsync(Content(studio), name);
            }

            await ShowsAsync(studio.Page.Locator("tr.ms-shard-row", new PageLocatorOptions { HasTextString = "ShipmentTracker" }), "Running");

            await studio.Page.Locator("a", new PageLocatorOptions { HasTextString = "Show its flow" }).Nth(1).ClickAsync();
            await studio.Page.WaitForURLAsync(x => x.Contains("events/flow", StringComparison.Ordinal), new PageWaitForURLOptions { Timeout = Timeout });
            await ShowsAsync(Content(studio), "Event flow");
        });
    }

    [BrowserFact]
    public async Task Schema_checks_and_previews_the_file_and_never_applies()
    {
        await AdminAsync("fisher-schema", async studio =>
        {
            await OpenAsync(studio, "schema");
            await ShowsAsync(Content(studio), "Not checked yet");

            await studio.Page.Locator("button", new PageLocatorOptions { HasTextString = "Check schema" }).ClickAsync();
            await ShowsNotAsync(Content(studio), "Not checked yet");

            await studio.Page.Locator("button", new PageLocatorOptions { HasTextString = "Preview migration" }).ClickAsync();
            await ShowsAsync(Content(studio), "More actions");
            (await Content(studio).InnerTextAsync()).Should().NotContain("applied", "the suite never applies a migration");
        });
    }
}
