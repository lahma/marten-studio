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
            await studio.Page.Locator(".ms-time-travel-actions .ms-btn-primary").ClickAsync();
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

            // Booking is a Snapshot<T>(), a closed generic: its type arguments wrap onto a line of their own, inside the clipped cell.
            ILocator type = studio.Page.Locator("tr[data-projection='Booking'] td.ms-projection-type");
            (await type.InnerTextAsync()).Should().StartWith("SingleStreamProjection<").And.Contain("Booking,").And.NotContain("`");
            (await type.EvaluateAsync<bool>(
                """
                cell => {
                    const range = document.createRange();
                    range.selectNodeContents([...cell.childNodes].filter(n => n.nodeType === 3 && n.data.trim()).at(-1));
                    const text = range.getBoundingClientRect();
                    return text.width > 0 && text.right <= cell.getBoundingClientRect().right - parseFloat(getComputedStyle(cell).paddingRight);
                }
                """)).Should().BeTrue("the type arguments are drawn whole, not cut off with the end of the line");

            await studio.Page.Locator("a", new PageLocatorOptions { HasTextString = "Show its flow" }).Nth(1).ClickAsync();
            await studio.Page.WaitForURLAsync(x => x.Contains("events/flow", StringComparison.Ordinal), new PageWaitForURLOptions { Timeout = Timeout });
            await ShowsAsync(Content(studio), "Event flow");
        });
    }

    /// <summary>
    /// UX3-STORE-REPORTS (D55): the Schema page's body, which holds the checks, is its one main content and starts within 300 px of the top of the window at 1440x900, and the document
    /// does not scroll sideways at 390 px. The number is written to the browser measurements file.
    /// </summary>
    [BrowserFact]
    public async Task The_schema_page_leads_with_its_checks_within_300_px_and_does_not_scroll_sideways_at_390()
    {
        await AdminAsync("fisher-schema-anatomy", async studio =>
        {
            await studio.Page.SetViewportSizeAsync(1440, 900);
            await OpenAsync(studio, "schema");
            await ShowsAsync(Content(studio), "Not checked yet");

            System.Text.Json.JsonElement m = await studio.Page.EvaluateAsync<System.Text.Json.JsonElement>(
                """
                () => {
                    const mains = [...document.querySelectorAll('[data-ms-main]')].filter(e => e.checkVisibility());
                    return { mainTop: mains[0].getBoundingClientRect().top, documentHeight: document.documentElement.scrollHeight, visibleMains: mains.length };
                }
                """);
            double top = m.GetProperty("mainTop").GetDouble();
            string directory = Path.Combine(AppContext.BaseDirectory, "browser-measurements");
            Directory.CreateDirectory(directory);
            await File.AppendAllTextAsync(Path.Combine(directory, "page-anatomy.txt"),
                $"fisher schema (fisher/schema, 1440x900): main content top {top:0.#} px, document height {m.GetProperty("documentHeight").GetDouble():0.#} px, visible mains {m.GetProperty("visibleMains").GetInt32()}{Environment.NewLine}");

            m.GetProperty("visibleMains").GetInt32().Should().Be(1, "one visible main content");
            top.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(300, "the checks start on the first screen");

            await studio.Page.SetViewportSizeAsync(390, 800);
            await studio.Page.WaitForFunctionAsync("() => document.documentElement.clientWidth <= 390", null, new PageWaitForFunctionOptions { Timeout = Timeout });
            (await studio.Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth"))
                .Should().BeTrue("the document does not scroll sideways at 390 px");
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

            // Apply stands after the preview it reads, as a neutral button. The sample's file matches its options, so the preview is empty and the button is refused with its line; that it is
            // enabled once a preview has SQL is asserted by the component test on an outdated file (the suite never presses it).
            ILocator apply = studio.Page.Locator("button.ms-schema-apply");
            await ShowsAsync(apply, "Apply");
            (await apply.GetAttributeAsync("class")).Should().NotContain("ms-btn-danger");
            (await apply.IsDisabledAsync()).Should().BeTrue("there is nothing to apply to a file that matches its options");
            await ShowsAsync(Content(studio), "there is nothing to apply until there is");
            await ShowsAsync(Content(studio), "Nothing to apply");
            (await Content(studio).InnerTextAsync()).Should().NotContain("applied", "the suite never applies a migration");
        });
    }
}
