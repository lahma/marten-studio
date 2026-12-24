using System.Globalization;

using Bunit;

using JasperFx.Events;

using DataStudio.StoreKit.Components.Pages;
using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Events;
using DataStudio.Marten.Tests.Support;
using DataStudio.Database.Services;
using DataStudio.Services;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// The Overview page: real facts about the stores this application registered, and a region that breaks
/// on its own when one of them cannot be reached.
/// </summary>
public class OverviewTests
{
    [Fact]
    public void The_fact_line_carries_the_facts_the_service_reported()
    {
        using var context = new StudioComponentContext();
        context.StoreInfo.WithStore(documentTypes: 7, postgresVersion: "17.2");

        var page = context.Render<Overview>();

        page.FactValue("database").Should().Be("1");
        page.FactValue("document types").Should().Be("7");
        page.FactValue("event types").Should().Be("4");
        page.FactValue("PostgreSQL").Should().Be("17.2");
        page.FactHref("PostgreSQL").Should().BeEmpty("a number with no list to go to is not a link");
    }

    /// <summary>1.1-NP3: one line about how the store connects, from the Connection page's own service, linking to the page.</summary>
    [Fact]
    public async Task The_overview_draws_one_line_about_how_the_store_connects_and_links_to_the_connection_page()
    {
        await using StudioComponentContext context = new();
        context.StoreInfo.WithStore();
        await context.ReadyAsync();
        context.Connection.View = new DataStudio.Postgres.Services.Connection.ConnectionPageView
        {
            Tls = new(DataStudio.Postgres.Services.Connection.ConnectionTlsState.Verified, "verified (VerifyFull)", "TLSv1.3"),
            PoolMax = 100,
            Cards =
            [
                new("conn-card-a", DataStudio.Postgres.Services.Connection.ConnectionCardKind.Hint, "One", "text", ["A"], [], []),
                new("conn-card-b", DataStudio.Postgres.Services.Connection.ConnectionCardKind.Hint, "Two", "text", ["B"], [], []),
            ],
        };

        var page = context.Render<Overview>();

        page.WaitForAssertion(() => page.FindAll(".ms-overview-connection").Should().ContainSingle());
        string.Join(' ', page.Find(".ms-overview-connection").TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries))
            .Should().Be("Connection: TLS verified (VerifyFull) · pool 100 · 2 things worth a look");
        page.Find(".ms-overview-connection a").GetAttribute("href").Should().Contain("postgres/database/connection");
    }

    [Fact]
    public async Task The_overview_draws_no_connection_line_for_a_visitor_the_page_refuses()
    {
        await using StudioComponentContext context = new();
        context.StoreInfo.WithStore();
        await context.ReadyAsync();

        var page = context.Render<Overview>();

        page.WaitForAssertion(() => context.Connection.GlanceRequests.Should().NotBeEmpty());
        page.FindAll(".ms-overview-connection").Should().BeEmpty();
    }

    /// <summary>D55: what the store was configured with is the Configuration page's, so the Overview has one line of links to it and not a block of settings.</summary>
    [Fact]
    public void The_event_store_configuration_is_one_line_of_links_and_not_a_block_of_settings()
    {
        using var context = new StudioComponentContext();
        context.StoreInfo.WithStore();

        var page = context.Render<Overview>();

        page.FindAll(".ms-overview-store .ms-ovw-links").Should().ContainSingle();
        page.Find(".ms-overview-store .ms-ovw-links a").GetAttribute("href").Should().StartWith("marten/config");
        page.FindAll(".ms-kv-key").Select(static x => x.TextContent.Trim()).Should().NotContain(["Tenancy", "Stream identity", "Append mode", "Event tenancy", "Event schema"]);
    }

    [Fact]
    public void Each_database_is_named_by_Martens_identity_and_never_by_a_connection_string()
    {
        using var context = new StudioComponentContext();
        context.StoreInfo.WithStore(databaseIdentity: "localhost.marten");

        var page = context.Render<Overview>();

        page.Find(".ms-database-title").TextContent.Trim().Should().Be("localhost.marten");
        page.KeyValue("Database").Should().Be("marten");
        page.KeyValue("Server").Should().Be("localhost");
        page.KeyValue("Schemas").Should().Be("studio_sample, studio_sample_events");
        page.Markup.Should().NotContain("Password", "no connection string is ever rendered");
    }

    /// <summary>W5-VERS: a server below the supported floor (15) is said to be, beside the store's facts; a supported one is not.</summary>
    [Theory]
    [InlineData("13.23", "13.23, below the supported floor (15)")]
    [InlineData("12.22", "12.22, below the supported floor (15)")]
    [InlineData("14.24", "14.24, below the supported floor (15)")]
    [InlineData("15.19", null)]
    [InlineData("17.2", null)]
    [InlineData(null, null)]
    public void A_server_below_the_supported_floor_says_so(string? version, string? line)
    {
        using var context = new StudioComponentContext();
        context.StoreInfo.WithStore(postgresVersion: version);

        var page = context.Render<Overview>();

        if (line is null)
        {
            page.FindAll(".ms-overview-floor").Should().BeEmpty();
        }
        else
        {
            page.Find(".ms-overview-floor").TextContent.Trim().Should().Be("PostgreSQL " + line);
        }
    }

    /// <summary>
    /// A version nobody could read is drawn differently from one that is zero or missing: "cannot report"
    /// is a value (plan section 4.8).
    /// </summary>
    [Fact]
    public void A_Postgres_version_that_could_not_be_read_says_unknown()
    {
        using var context = new StudioComponentContext();
        context.StoreInfo.WithStore(postgresVersion: null);

        var page = context.Render<Overview>();

        page.FactValue("PostgreSQL").Should().Be("unknown");
    }

    /// <summary>A database that cannot be reached breaks its own region and nothing else.</summary>
    [Fact]
    public void A_database_that_cannot_be_reached_shows_an_alert_in_its_own_region()
    {
        using var context = new StudioComponentContext();
        context.StoreInfo
            .WithStore(key: "default", displayName: "Default")
            .WithStore(key: "IInvoicingStore", displayName: "Invoicing Store", databaseError: "28P01: password authentication failed");

        var page = context.Render<Overview>();

        page.Find(".ms-error-alert").TextContent.Should().Contain("28P01");
        page.FindAll("section").Should().HaveCount(2, "the healthy store is still drawn");
        page.FactValue("database").Should().Be("1");
    }

    [Fact]
    public void A_store_that_will_not_build_is_an_alert_rather_than_a_missing_section()
    {
        using var context = new StudioComponentContext();
        context.StoreInfo.WithUnavailableStore("IInvoicingStore", "Invoicing Store", "no connection string was configured");

        var page = context.Render<Overview>();

        page.Find("h2").TextContent.Should().Contain("Invoicing Store");
        page.Find(".ms-error-alert").TextContent.Should().Contain("no connection string was configured");
    }

    /// <summary>The Overview's own load error is the host-failure words, never Postgres' own (1.2-SCOPE-1-FIX).</summary>
    [Fact]
    public void A_postgres_failure_to_load_is_said_without_postgres_own_words()
    {
        using var context = new StudioComponentContext();
        context.StoreInfo.Failure = new Npgsql.PostgresException("relation secret_schema.salaries does not exist", "ERROR", "ERROR", "42P01");

        var page = context.Render<Overview>();

        string alert = page.Find(".ms-error-alert").TextContent;
        alert.Should().Contain("Postgres refused a read (42P01)").And.NotContain("secret_schema");
    }

    [Fact]
    public void A_failure_to_load_is_shown_with_a_retry_that_asks_again()
    {
        using var context = new StudioComponentContext();
        context.StoreInfo.Failure = new InvalidOperationException("the store could not be reached");

        var page = context.Render<Overview>();

        page.Find(".ms-error-alert").TextContent.Should().Contain("InvalidOperationException was thrown").And.NotContain("the store could not be reached");
        context.StoreInfo.Loads.Should().Be(1);

        context.StoreInfo.Failure = null;
        context.StoreInfo.WithStore();
        page.Find(".ms-error-alert button").Click();

        // bUnit's Click dispatches through the renderer's dispatcher and discards the task, so the retry's
        // reload has not necessarily started - let alone finished - when this line runs. Asserting on the
        // next line is what failed the Release run of cbf5112 with "expected 2, found 1".
        page.WaitForAssertion(() =>
        {
            context.StoreInfo.Loads.Should().Be(2);
            page.FindAll(".ms-error-alert").Should().BeEmpty();
            page.FactValue("database").Should().Be("1");
        });
    }

    /// <summary>
    /// No store, or none the visitor may see, is an empty state that names what a host would do about it
    /// - not a blank page.
    /// </summary>
    [Fact]
    public void No_store_at_all_is_an_empty_state_that_says_what_to_do()
    {
        using var context = new StudioComponentContext();

        var page = context.Render<Overview>();

        page.Find(".ms-empty-title").TextContent.Should().Be("No Marten store to show");
        page.Find(".ms-empty-description").TextContent.Should().Contain("AddMarten");
        page.Find(".ms-empty-description").TextContent.Should().Contain("StoreAuthorizationPolicy");
    }

    [Fact]
    public void The_registration_key_is_shown_beside_the_display_name()
    {
        using var context = new StudioComponentContext();
        context.StoreInfo.WithStore(key: "IInvoicingStore", displayName: "Invoicing Store");

        var page = context.Render<Overview>();

        page.Find(".ms-section-key").TextContent.Trim().Should().Be("IInvoicingStore");
    }

    /// <summary>UI-5 N3: a remark of a database is drawn after its name on its card, and a database with none draws none.</summary>
    [Fact]
    public void A_remark_of_a_database_is_drawn_after_its_name_on_its_card()
    {
        using var context = new StudioComponentContext();
        context.StoreInfo.WithStore(key: "default", displayName: "Default", databaseIdentity: "later");
        context.StoreInfo.Stores[0] = context.StoreInfo.Stores[0] with
        {
            Databases = [.. context.StoreInfo.Stores[0].Databases.Select(static x => x with { Remark = "No file yet." })],
        };

        var page = context.Render<Overview>();

        page.Find(".ms-database-card .ms-database-remark").TextContent.Trim().Should().Be("No file yet.");

        context.StoreInfo.Stores[0] = context.StoreInfo.Stores[0] with { Databases = [.. context.StoreInfo.Stores[0].Databases.Select(static x => x with { Remark = null })] };
        context.Render<Overview>().FindAll(".ms-database-remark").Should().BeEmpty();
    }

    /// <summary>UI-4 D5: a store called "Default" under the key "default" is named once, and a database on a server still shows the server.</summary>
    [Fact]
    public void A_key_that_reads_as_the_display_name_is_not_drawn_twice_and_a_server_still_is()
    {
        using var context = new StudioComponentContext();
        context.StoreInfo.WithStore(key: "default", displayName: "Default");

        var page = context.Render<Overview>();

        page.Find(".ms-overview-store .ms-section-title").TextContent.Trim().Should().Be("Default");
        page.FindAll(".ms-overview-store .ms-section-key").Should().BeEmpty();
        page.Find(".ms-overview-store").GetAttribute("data-store").Should().Be("default");
        page.Find(".ms-database-card").TextContent.Should().Contain("Server");
    }

    // -----------------------------------------------------------------------------------------------
    // The scope's own tiles: the six numbers about the database the selector is pointed at.
    // -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_tiles_report_the_streams_the_events_the_high_water_mark_and_the_dead_letters()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.DeadLetterCount = 3;
        context.ProjectionData.WithProjection("OrderSummary", sequence: 400);

        var page = context.Render<Overview>();

        // D8's tilde: these are reltuples estimates, and a dashboard that ran count(*) per tile per
        // refresh would be a denial of service against the database it is meant to explain.
        page.FactValue("streams").Should().Be("~1,200");
        page.FactValue("events").Should().Be("~9,400");
        page.FactValue("high-water mark").Should().Be("#1,000");
        page.StatLinkValue("Max projection lag").Should().Be("600");
        page.StatLinkValue("Dead letters").Should().Be("3");
        page.StatLinkTone("Dead letters").Should().Be("danger");
    }

    /// <summary>REVIEW-3E finding 5: the tile and the region are two instances of the health slot, and between them they read the report once.</summary>
    [Fact]
    public async Task The_health_tile_and_the_health_region_share_one_read()
    {
        using StudioComponentContext context = await ScopedAsync();

        var page = context.Render<Overview>();

        page.WaitForAssertion(() => page.FindAll("section.ms-overview-health").Should().ContainSingle());
        page.WaitForAssertion(() => context.Health.Requests.Should().NotBeEmpty());
        page.StatLinkLabels().Where(static x => x == "Health").Should().ContainSingle();
        context.Health.Requests.Should().ContainSingle("the tile and the region ask once between them");
    }

    /// <summary>REVIEW-3E finding 3: the visitor's Refresh reads the health report again at once, as before the slot - not only once the health interval has passed.</summary>
    [Fact]
    public async Task Refresh_reads_the_health_report_again_at_once_for_the_tile_and_the_region_together()
    {
        using StudioComponentContext context = await ScopedAsync();

        var page = context.Render<Overview>();
        page.WaitForAssertion(() => context.Health.Requests.Should().ContainSingle());

        page.Find(".ms-overview-refresh").Click();

        page.WaitForAssertion(() => context.Health.Requests.Should().HaveCount(2, "Refresh asks the advisor again however recently it was read"));

        page.Find(".ms-overview-refresh").Click();

        page.WaitForAssertion(() => context.Health.Requests.Should().HaveCount(3));
    }

    [Fact]
    public async Task Every_tile_and_every_linked_fact_leads_to_the_page_that_explains_it()
    {
        using StudioComponentContext context = await ScopedAsync();

        var page = context.Render<Overview>();

        List<string> hrefs = [.. page.FindAll(".ms-stat-tiles a, .ms-fact-line a").Select(x => x.GetAttribute("href") ?? string.Empty)];

        hrefs.Should().HaveCount(7);
        hrefs.Should().Contain(x => x.StartsWith("postgres/health?", StringComparison.Ordinal), "the Health tile opens the Health page");
        hrefs.Should().Contain(x => x.StartsWith("marten/events/streams?", StringComparison.Ordinal));
        hrefs.Should().Contain(x => x.StartsWith("marten/events/feed?", StringComparison.Ordinal));
        hrefs.Should().Contain(x => x.StartsWith("marten/events/dead-letters?", StringComparison.Ordinal));
        hrefs.Should().Contain(x => x.StartsWith("marten/projections?", StringComparison.Ordinal));

        // The scope rides on every one of them, so a pasted link opens the same database (D9).
        hrefs.Should().OnlyContain(x => x.Contains("store=default", StringComparison.Ordinal));
    }

    /// <summary>
    /// A daemon running somewhere else is a supported deployment (hard rule 11), so the tile says so as a
    /// value rather than colouring it as a fault.
    /// </summary>
    [Fact]
    public async Task A_daemon_that_is_not_hosted_here_is_a_value_and_not_an_alarm()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.ProjectionData.WithNoDaemonHere();

        var page = context.Render<Overview>();

        page.FactValue("daemon").Should().Be("not hosted in this process");
        page.StatLinkLabels().Should().NotContain("Daemon", "the daemon is a tile only while it needs looking at");
    }

    [Fact]
    public async Task A_paused_shard_is_named_on_the_daemon_tile()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.ProjectionData.WithProjection("OrderSummary", pauseReason: "it threw");

        var page = context.Render<Overview>();

        page.StatLinkValue("Daemon").Should().Be("paused (1)");
        page.StatLinkTone("Daemon").Should().Be("warning");
        page.FactLabels().Should().NotContain("daemon", "it is a tile now, and nothing is shown twice");
    }

    /// <summary>
    /// A projection read that failed takes its own three tiles to "unknown" and leaves the event counts,
    /// the dead-letter count and the store sections alone (plan section 4.8).
    /// </summary>
    [Fact]
    public async Task A_region_that_could_not_be_read_says_unknown_and_blanks_only_itself()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.ProjectionData.Failure = new InvalidOperationException("the progression table is gone");
        context.EventData.DeadLetterCount = 0;

        var page = context.Render<Overview>();

        page.FactValue("high-water mark").Should().Be("unknown");
        page.StatLinkValue("Max projection lag, warning").Should().Be("unknown");
        page.StatLinkValue("Daemon").Should().Be("unknown");

        page.FactValue("streams").Should().Be("~1,200");
        page.StatLinkValue("Dead letters").Should().Be("0");
        page.StatLinkTone("Dead letters").Should().BeEmpty("a count that is fine has no tone");
        page.FactValue("database").Should().Be("1", "the store sections load on their own");

        page.Find(".ms-overview-projections .ms-error-alert").TextContent.Should().Contain("progression table is gone");
    }

    /// <summary>
    /// The counts gate everything below them, so their failure is the one that has to be legible: the
    /// tiles say "unknown" and an alert says why, and the store sections below still draw.
    /// </summary>
    [Fact]
    public async Task An_unreadable_event_table_says_why_and_leaves_the_store_sections_alone()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.Counts = EventStoreCounts.Failed(
            new EventDataError("relation \"mt_events\" does not exist", "42P01", false));

        var page = context.Render<Overview>();

        page.FactValue("streams").Should().Be("unknown");
        page.FactValue("events").Should().Be("unknown");
        page.Find(".ms-overview .ms-error-alert").TextContent.Should().Contain("[42P01]");
        page.FactValue("database").Should().Be("1");
    }

    [Fact]
    public async Task A_dead_letter_count_that_could_not_be_read_is_unknown_rather_than_zero()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.DeadLetterCount = null;

        var page = context.Render<Overview>();

        page.StatLinkValue("Dead letters").Should().Be("unknown");
        page.StatLinkTone("Dead letters").Should().Be("warning");
    }

    /// <summary>
    /// CL1 item 4: a host that hides <c>DeadLetterEvent</c> - or whose delegate throws for it - has no dead-letter tile at
    /// all, rather than an amber "unknown" calling its own configuration a problem, and the count is not asked for.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_hidden_dead_letter_type_has_no_tile_and_is_not_counted(bool throws)
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.DeadLetterCount = 3;
        context.Options.IsDocumentTypeVisible = throws
            ? static type => type == typeof(JasperFx.Events.Daemon.DeadLetterEvent) ? throw new InvalidOperationException("broken") : true
            : static type => type != typeof(JasperFx.Events.Daemon.DeadLetterEvent);

        var page = context.Render<Overview>();

        page.WaitForAssertion(() => page.FactValue("streams").Should().Be("~1,200"), TimeSpan.FromSeconds(5));
        page.StatLinkLabels().Should().NotContain("Dead letters");
        context.EventData.DeadLetterCountReads.Should().Be(0, "a hidden type's count is not asked for");
    }

    // -----------------------------------------------------------------------------------------------
    // Projection health
    // -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_health_table_is_sorted_by_lag_and_coloured_by_it()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.ProjectionData.HighWaterMark = 2_000;
        context.ProjectionData
            .WithProjection("Quiet", sequence: 1_999)
            .WithProjection("Behind", sequence: 1_500)
            .WithProjection("Stuck", sequence: 0);

        var page = context.Render<Overview>();

        page.TextOfAll(".ms-overview-health tbody tr td:first-child")
            .Should().Equal("Stuck:All", "Behind:All", "Quiet:All");

        // Amber above a thousand events behind, which is the threshold ProjectionLagThresholds names and
        // the projections screen colours by - the Overview must not invent a second one.
        page.FindAll(".ms-overview-health tbody tr")[0].ClassList.Should().Contain("ms-row-warning");
        page.FindAll(".ms-overview-health tbody tr")[2].ClassList.Should().NotContain("ms-row-warning");
    }

    /// <summary>
    /// The health table is four columns of shard names and numbers, and on a phone it was clipped at the
    /// second with nothing to say so.
    /// </summary>
    [Fact]
    public async Task The_health_table_is_in_a_scroll_region_rather_than_being_clipped()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.ProjectionData.WithProjection("DailySales");

        context.Render<Overview>().ShouldPutEveryTableInALabelledScrollRegion();
    }

    [Fact]
    public async Task A_store_with_no_async_projection_says_so_rather_than_drawing_an_empty_table()
    {
        using StudioComponentContext context = await ScopedAsync();

        var page = context.Render<Overview>();

        page.Find(".ms-overview-projections .ms-empty-description").TextContent
            .Should().Contain("registers no async projection");
    }

    // -----------------------------------------------------------------------------------------------
    // Recent activity
    // -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_latest_events_are_listed_newest_first_with_links_to_the_stream_and_the_type()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.Feed = new EventPage(
            [FakeEventDataService.Event(9, streamId: "order-9"), FakeEventDataService.Event(8, streamId: "order-8")],
            8,
            false);

        var page = context.Render<Overview>();

        page.TextOfAll(".ms-overview-events .ms-overview-list-seq").Should().Equal("#9", "#8");

        page.FindAll(".ms-overview-events a").Select(x => x.GetAttribute("href")).Should()
            .Contain(x => x!.StartsWith("marten/events/streams/s?id=order-9", StringComparison.Ordinal))
            .And.Contain(x => x!.StartsWith("marten/events/feed?types=OrderPlaced", StringComparison.Ordinal));

        // Fifteen, the way the plan asks - and the request says so rather than the page trimming later.
        context.EventData.FeedRequests[^1].PageSize.Should().Be(15);
    }

    /// <summary>
    /// SEC1-fix4: on a store that numbers events per tenant, "All tenants" has no latest events, which is the host's
    /// configuration rather than a fault - a muted note, not a red alert with a Retry that would ask the same question.
    /// Rows are keyed by tenant and sequence, as the feed's are.
    /// </summary>
    [Fact]
    public async Task Latest_events_under_per_tenant_sequences_is_a_note_and_a_failure_that_cannot_be_retried_offers_no_retry()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.Feed = EventPage.Failed(new EventDataError(EventScopeRules.ReadNeedsTenant("the feed"), null, false) { NeedsTenant = true });

        var page = context.Render<Overview>();

        page.Find(".ms-overview-events .ms-overview-events-tenant").TextContent.Should().Be(EventScopeRules.ReadNeedsTenant("the feed"));
        page.FindAll(".ms-overview-events .ms-error-alert").Should().BeEmpty();

        context.EventData.Feed = EventPage.Failed(new EventDataError("permission denied for table mt_events", "42501", false));
        var refused = context.Render<Overview>();

        refused.Find(".ms-overview-events .ms-error-alert").TextContent.Should().Contain("permission denied");
        refused.FindAll(".ms-overview-events .ms-error-alert button").Should().BeEmpty("a failure that is not retryable offers no Retry");
    }

    [Fact]
    public async Task Two_tenants_latest_events_with_one_sequence_are_two_rows()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.Feed = new EventPage(
            [FakeEventDataService.Event(5) with { TenantId = "acme" }, FakeEventDataService.Event(5) with { TenantId = "globex" }],
            5,
            false);

        var page = context.Render<Overview>();

        page.FindAll(".ms-overview-events .ms-overview-list-item").Should().HaveCount(2);
        page.Invoking(static x => x.Render()).Should().NotThrow("a re-render diffs the keys, which is where a duplicate throws");
    }

    [Fact]
    public async Task The_audit_ring_is_shown_beside_the_events_and_is_filtered_the_way_Activity_filters_it()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.ActionLog.Record("Archive stream", "order-1", StudioActionOutcome.Succeeded);
        context.ActionLog.Record("Discard dead letter", "letter-1", StudioActionOutcome.Failed, "it was gone");

        var page = context.Render<Overview>();

        page.TextOfAll(".ms-overview-activity .ms-overview-list-name")
            .Should().Equal("Discard dead letter", "Archive stream");

        page.FindAll(".ms-overview-activity .ms-state-error").Should().ContainSingle();
    }

    // -----------------------------------------------------------------------------------------------
    // The streams panel, named from the store's append mode.
    // -----------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>mt_streams.timestamp</c> keeps its <c>default now()</c> from stream creation under
    /// <c>EventAppendMode.Rich</c> - the version bump never touches it - so a panel ordered by that column
    /// is "newest", not "busiest". Calling it "recently active" over a Rich store would tell an operator
    /// that a quiet stream is busy.
    /// </summary>
    [Fact]
    public async Task A_Rich_store_calls_the_panel_newest_streams()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.Recent = new RecentStreams(
            [FakeEventDataService.Stream("order-1")], EventAppendMode.Rich, null);

        var page = context.Render<Overview>();

        page.Find(".ms-overview-streams .ms-section-title").TextContent.Trim().Should().Be("Newest streams");
        page.Find("#ms-overview-streams-order-note").TextContent.Should().Contain("never updates that column");
    }

    [Fact]
    public async Task A_Quick_store_calls_the_same_panel_recently_active()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.Recent = new RecentStreams(
            [FakeEventDataService.Stream("order-1")], EventAppendMode.Quick, null);

        var page = context.Render<Overview>();

        page.Find(".ms-overview-streams .ms-section-title").TextContent.Trim().Should().Be("Recently active streams");
        page.Find("#ms-overview-streams-order-note").TextContent.Should().Contain("updates on every append");
    }

    // -----------------------------------------------------------------------------------------------
    // Hard rule 14: the landing page must not be able to create an event store by being opened.
    // -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Every Marten call that answers for projection progress or the high-water mark opens with
    /// <c>EnsureStorageExistsAsync(typeof(IEvent))</c>, which applies the event store's migration under
    /// the database's own <c>AutoCreate</c>. So the Overview asks the cheap <c>information_schema</c>
    /// question first and only goes on when there is already something to read.
    /// </summary>
    [Fact]
    public async Task A_database_with_no_event_tables_is_never_asked_about_projections()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.EventData.Counts = EventStoreCounts.NoEventStorage;

        var page = context.Render<Overview>();

        context.ProjectionData.Reads.Should().Be(0);
        context.EventData.FeedRequests.Should().BeEmpty();

        page.Find(".ms-overview-no-events .ms-empty-title").TextContent
            .Should().Be("This database has no event storage yet");

        page.FindAll(".ms-overview-projections").Should().BeEmpty();
    }

    // -----------------------------------------------------------------------------------------------
    // The audit ring: five hundred entries, fifteen rows.
    // -----------------------------------------------------------------------------------------------

    /// <summary>
    /// The ring is filtered only as far as the panel draws.
    /// </summary>
    /// <remarks>
    /// <c>GetLatest()</c> hands back the whole ring, and the per-store policy decides entry by entry - one
    /// <c>IAuthorizationService.AuthorizeAsync</c> per scope an entry is about. Filtering all of it to render
    /// fifteen rows would be up to five hundred policy evaluations per refresh interval per circuit. The ring
    /// is newest first, so the fifteenth entry the visitor may see is the last one worth asking about. Each
    /// entry here is about a scope of its own - a tenant each - because entries about one scope share one
    /// answer for the sweep (POLISH P5, <c>ActivityTests</c>), and the bound is what this test is about.
    /// </remarks>
    [Fact]
    public async Task The_activity_ring_is_only_authorized_as_far_as_the_fifteen_rows_it_draws()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.WithPolicy("default");

        for (int index = 0; index < 40; index++)
        {
            string number = index.ToString(CultureInfo.InvariantCulture);
            context.ActionLog.Record(
                "Archive stream", "order-" + number, StudioActionOutcome.Succeeded, message: null, capability: null,
                scope: new StudioScope("default", "localhost.marten", "tenant-" + number));
        }

        // Writing the ring reads the visitor too - the audit entry records who did it - so the panel's
        // own reads are the ones after this point.
        int beforeRender = context.AuthenticationState.Reads;

        var page = context.Render<Overview>();

        page.TextOfAll(".ms-overview-activity .ms-overview-list-name").Should().HaveCount(15);
        context.AuthorizationService.Calls.Should().HaveCount(15, "the sweep stops at the fifteenth row it can draw");

        // ... and the principal is read once for the sweep rather than once per entry. The per-entry
        // overload calls GetAuthenticationStateAsync every time, which on a host whose provider rebuilds
        // the principal is fifteen of those per refresh interval per circuit for one panel.
        (context.AuthenticationState.Reads - beforeRender).Should().Be(1,
            "StudioAuthorization.FilterAsync fetches the visitor once and then asks the policy per entry");
    }

    /// <summary>
    /// With no per-store policy configured the ring costs nothing at all.
    /// </summary>
    /// <remarks>
    /// The fast path <see cref="DataStudio.Database.Services.StudioAuthorization.FilterAsync{T}" /> takes, and
    /// the reason an application that never set the option pays nothing for this panel.
    /// </remarks>
    [Fact]
    public async Task Without_a_store_policy_the_ring_asks_nothing()
    {
        using StudioComponentContext context = await ScopedAsync();

        for (int index = 0; index < 40; index++)
        {
            context.ActionLog.Record("Archive stream", "order-" + index.ToString(CultureInfo.InvariantCulture), StudioActionOutcome.Succeeded);
        }

        var page = context.Render<Overview>();

        page.TextOfAll(".ms-overview-activity .ms-overview-list-name").Should().HaveCount(15);
        context.AuthorizationService.Calls.Should().BeEmpty();
    }

    /// <summary>
    /// An entry aimed at a store the visitor may not see is not drawn, and the sweep still stops at
    /// fifteen rows rather than at fifteen entries.
    /// </summary>
    [Fact]
    public async Task Entries_for_a_store_the_visitor_may_not_see_are_skipped_and_not_counted()
    {
        using StudioComponentContext context = await ScopedAsync();
        context.WithPolicy("default");

        // The ring is newest first, so this records oldest first: ten that are never reached, then the
        // fifteen the panel draws, then twenty the policy refuses and the sweep has to read past.
        for (int index = 0; index < 10; index++)
        {
            context.ActionLog.Record("Archive stream", "older-" + index.ToString(CultureInfo.InvariantCulture), StudioActionOutcome.Succeeded);
        }

        // A tenant each, so that every entry is a question of its own: entries about one scope share one
        // answer for the sweep (POLISH P5), and the bound is what this test counts.
        for (int index = 0; index < 15; index++)
        {
            string number = index.ToString(CultureInfo.InvariantCulture);
            context.ActionLog.Record(
                "Archive stream", "mine-" + number, StudioActionOutcome.Succeeded, message: null, capability: null,
                scope: new StudioScope("default", "localhost.marten", "tenant-" + number));
        }

        for (int index = 0; index < 20; index++)
        {
            context.ActionLog.Record(
                "Archive stream",
                "theirs-" + index.ToString(CultureInfo.InvariantCulture),
                StudioActionOutcome.Succeeded,
                message: null,
                capability: null,
                scope: new StudioScope("IInvoicingStore", "localhost.invoicing", "tenant-" + index.ToString(CultureInfo.InvariantCulture)));
        }

        var page = context.Render<Overview>();

        List<string> targets = [.. page.TextOfAll(".ms-overview-activity .ms-overview-list-stream")];

        targets.Should().HaveCount(15);
        targets.Should().NotContain(x => x.Contains("theirs", StringComparison.Ordinal), "the policy refused them");
        targets.Should().NotContain(x => x.Contains("older", StringComparison.Ordinal), "the newest fifteen filled the panel");
        context.AuthorizationService.Calls.Should().HaveCount(35,
            "twenty refusals, then the fifteen it could draw, and then it stopped");
    }

    // -----------------------------------------------------------------------------------------------
    // The scope race: two runs of LoadScopeRegionsAsync, and the one that finishes last is not the one
    // that was asked last.
    // -----------------------------------------------------------------------------------------------

    /// <summary>
    /// A read that was in flight when the selector moved does not land.
    /// </summary>
    /// <remarks>
    /// <c>LoadScopeRegionsAsync</c> is started by the poll, by the refresh button and by the scope-changed
    /// handler, and none of them waits for the others. Without a stamp the slower run wins, which is how a
    /// page ends up showing one database's numbers under another database's name - and on a
    /// multi-tenant store, one tenant's numbers under another tenant's. The gate here decides which run
    /// finishes last so that the test is about the rule rather than about the scheduler.
    /// </remarks>
    [Fact]
    public async Task A_read_that_was_in_flight_when_the_scope_moved_does_not_land()
    {
        using StudioComponentContext context = await TwoStoreContextAsync();

        // No poll tick while the test runs: a tick is a third run, and on a loaded machine the default interval passes before the
        // test is done (the feed count below is of the two runs the test makes).
        context.ShellOptions.RefreshInterval = TimeSpan.FromMinutes(5);

        var page = context.Render<Overview>();
        page.FactValue("streams").Should().Be("~1,200");

        // The other store's counts read is held open, and the test waits until that read has been asked. Which of two overlapping
        // runs reaches the service first is the scheduler's, and a gate that "the next read" takes could be taken by the run for
        // the scope the visitor comes back to - which this test then waited on for ever (1.2-HANG).
        TaskCompletionSource held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        context.EventData.CountsGates["other"] = held;

        try
        {
            Task movedAway = context.State.SetScopeAsync("other", null, null, Xunit.TestContext.Current.CancellationToken);

            await context.EventData.CountsReadStarted("other").Bounded();
            movedAway.IsCompleted.Should().BeFalse("the other store's counts read is being held open");

            // What the store the visitor came back to reports, which is a different number.
            context.EventData.Counts = new EventStoreCounts(
                EventStoreCount.Estimate(77), EventStoreCount.Estimate(88), TablesExist: true, Error: null);

            await context.State.SetScopeAsync("default", null, null, Xunit.TestContext.Current.CancellationToken).Bounded();

            page.FactValue("streams").Should().Be("~77", "the run for the scope the selector is on landed");

            // Now the abandoned run finishes, holding the first store's numbers.
            held.SetResult();
            await movedAway.Bounded();

            page.FactValue("streams").Should().Be("~77", "the abandoned run must not put the old scope's numbers back");
            context.EventData.FeedRequests.Should().HaveCount(2,
                "the abandoned run stopped where it noticed rather than reading five more regions");
        }
        finally
        {
            // A failed assertion above must not leave the held read waiting.
            held.TrySetResult();
        }
    }

    /// <summary>A context with a settled scope and a store for the sections below the tiles.</summary>
    private static async Task<StudioComponentContext> ScopedAsync()
    {
        var context = new StudioComponentContext();
        context.StoreInfo.WithStore();
        await context.ReadyAsync();
        return context;
    }

    /// <summary>
    /// A context whose selector has somewhere else to go, settled on the first store.
    /// </summary>
    /// <remarks>
    /// The catalog is filled by hand rather than through <c>ReadyAsync</c>, which would add the default
    /// store a second time: <c>SetScopeAsync</c> validates against the listing the circuit was given, so
    /// both stores have to be in it before the state is initialized.
    /// </remarks>
    private static async Task<StudioComponentContext> TwoStoreContextAsync()
    {
        var context = new StudioComponentContext();
        context.StoreInfo.WithStore();
        context.Catalog.WithStore("default", "Default", databaseIdentities: "localhost.marten");
        context.Catalog.WithStore("other", "Other", databaseIdentities: "localhost.other");
        await context.State.EnsureInitializedAsync(Xunit.TestContext.Current.CancellationToken);
        return context;
    }
}
