using AngleSharp.Dom;

using Bunit;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Components.Pages;
using DataStudio.StoreKit.Components.Pages.Documents;
using DataStudio.StoreKit.Components.Pages.Events;
using DataStudio.StoreKit.Components.Pages.Projections;
using DataStudio.Database.Services;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Tenants;

namespace DataStudio.Fisher.Tests.Pages;

/// <summary>
/// Every page of the store kit, rendered once over a real Fisher file as the circuit renders it (P402-7): the module's own services answer, the kit's pages draw what they say, and no page throws
/// for a service the module did not register. The module fills no slot, so the null-slot draws are asserted in <see cref="FisherKitWithoutSlotsTests" />.
/// </summary>
public sealed class FisherStoreKitPagesTests
{
    private static async Task<FisherComponentContext> ContextAsync(FisherStoreFile file, bool tenanted = false) =>
        await FisherKitPagesContext.Create(
            options => FisherStoreFile.Configure(options, file.FilePath, tenanted),
            options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true }).ReadyAsync();

    private static IRenderedComponent<T> Page<T>(FisherComponentContext context, string address, Action<ComponentParameterCollectionBuilder<T>>? parameters = null)
        where T : IComponent
    {
        context.Navigate(address);

        return parameters is null ? context.Render<T>() : context.Render(parameters);
    }

    [Fact]
    public async Task The_kit_is_served_at_Fishers_segment_over_the_sqlite_pages_segment()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        StoreRoutes.Root.Should().Be("fisher");
        StoreRoutes.PagesSegment.Should().Be("sqlite");
        StoreRoutes.ProjectionsRoute.Should().Be("fisher/projections");
        StoreRoutes.Page("config").Should().Be("fisher/config");
        context.Services.GetRequiredService<DataStudio.Services.Settings.StudioShellDescriptor>().PageAssemblies
            .Should().Contain(static x => x.Segment == "fisher" && x.CompileTimeRoot == "/store");
    }

    [Fact]
    public async Task The_overview_draws_the_stores_counts_and_its_latest_events()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        IRenderedComponent<Overview> page = Page<Overview>(context, "studio/fisher");

        page.WaitForAssertion(() => page.Markup.Should().Contain("Latest events").And.Contain("order_placed"));
        page.Find(".ms-page-title").TextContent.Should().Be("Overview");

        // The labels of the facts, not the page's markup: a link's address ("events/streams") would satisfy a search of the markup on its own.
        string[] labels = [.. page.FindAll(".ms-fact-label").Select(static x => x.TextContent.Trim())];
        labels.Should().Contain("high-water mark").And.Contain(static x => x == "stream" || x == "streams");
    }

    [Fact]
    public async Task The_stores_page_lists_the_one_store_and_its_database_file()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        IRenderedComponent<Stores> page = Page<Stores>(context, "studio/fisher/stores");

        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());
        page.Find("tr.ms-table-row").TextContent.Should().Contain("store.db");
        page.Markup.Should().Contain("SQLite").And.Contain("AsGuid stream ids");
    }

    [Fact]
    public async Task The_tenants_page_of_a_store_with_no_tenancy_says_so_and_a_conjoined_store_lists_its_tenants()
    {
        await using (FisherStoreFile plain = await FisherStoreFile.PlainAsync())
        await using (FisherComponentContext context = await ContextAsync(plain))
        {
            IRenderedComponent<Tenants> page = Page<Tenants>(context, "studio/fisher/tenants");

            page.WaitForAssertion(() => page.FindAll(".ms-tenants-none").Should().ContainSingle());
            page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-tenants-none");
            page.Markup.Should().Contain("This store keeps no data per tenant");
        }

        await using FisherStoreFile tenanted = await FisherStoreFile.TenantedAsync();
        await using FisherComponentContext conjoined = await ContextAsync(tenanted, tenanted: true);

        IRenderedComponent<Tenants> list = Page<Tenants>(conjoined, "studio/fisher/tenants");

        list.WaitForAssertion(() => list.Markup.Should().Contain(FisherStoreFile.Acme).And.Contain(FisherStoreFile.Globex));
        list.FindAll(".ms-tenants-none").Should().BeEmpty();
        list.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector("table.ms-tenants-table").Should().NotBeNull();
    }

    /// <summary>The overview a Tenants page test says the page is given.</summary>
    private sealed class FixedTenantOverview(TenantOverview overview) : ITenantOverviewService
    {
        public Task<TenantOverview> GetAsync(StudioScope scope, TenantOverviewRequest request, CancellationToken cancellationToken = default) => Task.FromResult(overview);
    }

    /// <summary>
    /// #215 and D55: an empty list says why in Fisher's words, one sentence, as a visible line - proved outside every fold, never by finding the text alone.
    /// </summary>
    [Theory]
    [InlineData("unavailable", "No table of this store holds rows per tenant yet: there is nothing to list.", "ms-tenants-unavailable")]
    [InlineData("nothing yet", "No tenant has a row yet in the tables of this store that keep rows per tenant: there is nothing to list.", "ms-tenants-nothing-yet")]
    [InlineData("failed", "The tenants of this file could not be read: none of them is listed, and none can be chosen until the read succeeds.", "ms-tenants-failed")]
    public async Task An_empty_list_says_one_of_three_sentences_in_Fishers_words_and_says_it_where_it_is_seen(string state, string sentence, string cssClass)
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        TenantOverview overview = new()
        {
            ListUnavailable = state == "unavailable",
            ListNothingYet = state == "nothing yet",
            ListFailed = state == "failed",
        };
        await using FisherComponentContext context = await FisherKitPagesContext.Create(
            options => FisherStoreFile.Configure(options, file.FilePath, tenanted: true),
            register: services => services.AddScoped<ITenantOverviewService>(_ => new FixedTenantOverview(overview))).ReadyAsync();

        IRenderedComponent<Tenants> page = Page<Tenants>(context, "studio/fisher/tenants");

        page.WaitForAssertion(() => page.FindAll("." + cssClass).Should().ContainSingle());
        IElement notice = page.Find("." + cssClass);
        notice.TextContent.Trim().Should().Be(sentence);
        notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull("a notice is a visible line, never in a fold");
        page.FindAll(".ms-tenants-unavailable, .ms-tenants-nothing-yet, .ms-tenants-failed").Should().ContainSingle("exactly one of the three");
        page.FindAll("[data-ms-main]").Should().ContainSingle("with no row the notice stands in for the content (D55)").Which.ClassList.Should().Contain(cssClass);
    }

    /// <summary>#215: the failure of the file on screen is said above the rows a listing does give, in Fisher's words, as a visible line.</summary>
    [Fact]
    public async Task A_failure_is_said_above_the_rows_and_does_not_replace_them()
    {
        await using FisherStoreFile file = await FisherStoreFile.TenantedAsync();
        TenantOverview overview = new() { ListFailed = true, Rows = [Row("acme")] };
        await using FisherComponentContext context = await FisherKitPagesContext.Create(
            options => FisherStoreFile.Configure(options, file.FilePath, tenanted: true),
            register: services => services.AddScoped<ITenantOverviewService>(_ => new FixedTenantOverview(overview))).ReadyAsync();

        IRenderedComponent<Tenants> page = Page<Tenants>(context, "studio/fisher/tenants");

        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());
        IElement notice = page.Find(".ms-tenants-failed");
        notice.TextContent.Trim().Should().Be("The tenants of this file could not be read: none of them is listed, and none can be chosen until the read succeeds.");
        notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
        notice.HasAttribute("data-ms-main").Should().BeFalse("above rows the failure is a notice");
        page.FindAll("[data-ms-main]").Should().ContainSingle("the table is the one main content").Which.QuerySelector("table.ms-tenants-table").Should().NotBeNull();
        (notice.CompareDocumentPosition(page.Find("table.ms-tenants-table")) & DocumentPositions.Following).Should().Be(DocumentPositions.Following, "the notice is above the table");
    }

    private static TenantRow Row(string tenant) =>
        new("store.db", tenant, TenantPlacement.SharedTables, "Shared tables", new TenantCell("1"), new TenantCell("2"), new TenantCell("3"), new TenantCell("#4"), null, null);

    [Fact]
    public async Task The_configuration_page_reads_the_options_back_in_Fishers_words()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        IRenderedComponent<DataStudio.StoreKit.Components.Pages.Configuration.Configuration> page =
            Page<DataStudio.StoreKit.Components.Pages.Configuration.Configuration>(context, "studio/fisher/config");

        page.WaitForAssertion(() => page.Markup.Should().Contain("StoreOptions.DatabaseSchemaName").And.Contain("Everything below is what this application told Fisher"));
        page.Markup.Should().Contain("Single").And.Contain("One database, no tenants");
    }

    [Fact]
    public async Task The_documents_pages_list_the_collections_a_collection_and_one_document()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        IRenderedComponent<Documents> root = Page<Documents>(context, "studio/fisher/documents");

        root.WaitForAssertion(() => root.Markup.Should().Contain("Pick a collection").And.Contain("customer"));

        IRenderedComponent<Documents> list = Page<Documents>(context, "studio/fisher/documents/customer", parameters => parameters.Add(x => x.Alias, "customer"));

        list.WaitForAssertion(() => list.Markup.Should().Contain("2 documents"));

        IRenderedComponent<DocumentDetail> detail = Page<DocumentDetail>(
            context,
            "studio/fisher/documents/customer/doc?id=" + file.CustomerId,
            parameters => parameters.Add(x => x.Alias, "customer"));

        detail.WaitForAssertion(() => detail.Markup.Should().Contain("Turku").And.Contain("fi_doc_customer"));
    }

    /// <summary>P402-J: a Fisher page speaks SQLite and Fisher's LINQ, and offers no Postgres expression, no containment filter and no Marten path.</summary>
    [Fact]
    public async Task The_document_viewer_offers_SQLite_expressions_and_Fishers_LINQ_path_and_nothing_of_Postgres_or_Marten()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        IRenderedComponent<DocumentDetail> detail = Page<DocumentDetail>(
            context,
            "studio/fisher/documents/customer/doc?id=" + file.CustomerId,
            parameters => parameters.Add(x => x.Alias, "customer"));

        detail.WaitForAssertion(() => detail.FindAll(".ms-json-key").Should().HaveCountGreaterThan(1));
        detail.FindAll(".ms-json-key")[1].Click();

        detail.WaitForAssertion(() => detail.Find(".ms-copy-menu-path").TextContent.Should().Be("id"));
        string[] labels = [.. detail.FindAll(".ms-copy-menu .ms-menu-item-label").Select(static x => x.TextContent)];

        labels.Should().Equal("Copy value", "Copy JSONPath", "Copy SQLite json_extract", "Copy SQLite ->> path", "Copy Fisher LINQ path");
        labels.Should().NotContain(static x => x.Contains("Postgres", StringComparison.Ordinal) || x.Contains("Marten", StringComparison.Ordinal) || x.Contains("containment", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_event_pages_draw_streams_one_stream_the_feed_the_types_the_flow_and_the_dead_letters()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        IRenderedComponent<Streams> streams = Page<Streams>(context, "studio/fisher/events/streams");
        streams.WaitForAssertion(() => streams.FindAll("tbody tr").Count.Should().BeGreaterThanOrEqualTo(2));
        streams.Markup.Should().Contain(file.StreamId.ToString());

        IRenderedComponent<StreamDetail> stream = Page<StreamDetail>(context, "studio/fisher/events/streams/s?id=" + file.StreamId);
        stream.WaitForAssertion(() => stream.Markup.Should().Contain("Timeline").And.Contain("order_placed"));

        IRenderedComponent<Feed> feed = Page<Feed>(context, "studio/fisher/events/feed");
        feed.WaitForAssertion(() => feed.Markup.Should().Contain("Event feed").And.Contain("item_added"));

        IRenderedComponent<EventTypes> types = Page<EventTypes>(context, "studio/fisher/events/types");
        types.WaitForAssertion(() => types.Markup.Should().Contain("Every event type this store registers"));

        IRenderedComponent<EventFlow> flow = Page<EventFlow>(context, "studio/fisher/events/flow");
        flow.WaitForAssertion(() => flow.Markup.Should().Contain("Which projections and subscriptions read each event type"));

        IRenderedComponent<DeadLetters> dead = Page<DeadLetters>(context, "studio/fisher/events/dead-letters");
        dead.WaitForAssertion(() => dead.Markup.Should().Contain("No dead letters"));
        dead.Markup.Should().Contain("fi_parked_identities", "REVIEW-P404 finding 1: Fisher's default policy parks failures, which write no dead letter, and the page says why it is empty");
        dead.Markup.Should().Contain("Managing dead letters is not available here.", "Fisher offers no dead-letter management: the page says so without naming a capability to set");
    }

    /// <summary>The expanded row's line names the option that turns the capability on, and Fisher has no such option: the line above the table is the only one that speaks of managing dead letters.</summary>
    [Fact]
    public async Task An_expanded_dead_letter_names_no_option_because_the_module_does_not_offer_the_capability()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();

        await using (SqliteConnectionScope writer = new(file.ConnectionString))
        {
            writer.Execute("insert into fi_dead_letters (id, projection_name, shard_name, event_sequence, tenant_id, exception_type, exception_message, timestamp) values ('0b0d1f6e-0000-4000-8000-000000000001', 'Orders', 'All', 99998, '*DEFAULT*', 'X.Boom', 'Failed order 17', '2026-12-05T10:00:02.000Z')");
        }

        await using FisherComponentContext context = await ContextAsync(file);
        IRenderedComponent<DeadLetters> page = Page<DeadLetters>(context, "studio/fisher/events/dead-letters");
        page.WaitForAssertion(() => page.FindAll("tbody tr td.ms-table-cell-actions button").Should().ContainSingle());

        await page.Find("tbody tr td.ms-table-cell-actions button").ClickAsync(new());

        page.WaitForAssertion(() => page.Find(".ms-dead-letter-exception").TextContent.Should().Contain("Failed order 17"));
        page.FindAll(".ms-capability-disabled").Should().ContainSingle().Which.TextContent.Trim().Should().Be("Managing dead letters is not available here.");
        page.Markup.Should().NotContain("ManageDeadLetters", "FisherOptions.Capabilities has no such property").And.NotContain("Discard and Skip need");
        page.FindAll(".ms-dead-letter-actions button").Should().BeEmpty();
    }

    [Fact]
    public async Task The_stepper_asks_which_aggregate_to_fold_a_stream_into()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        IRenderedComponent<StreamStepper> page = Page<StreamStepper>(context, "studio/fisher/events/streams/step?id=" + file.StreamId);

        page.WaitForAssertion(() => page.Markup.Should().Contain("Step through a stream").And.Contain("Pick the aggregate type"));
    }

    [Fact]
    public async Task The_projections_page_reads_the_file_and_says_where_the_daemon_runs()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        IRenderedComponent<Projections> page = Page<Projections>(context, "studio/fisher/projections");

        page.WaitForAssertion(() => page.Markup.Should().Contain("Not hosted in this process").And.Contain("No projection coordinator is registered"));
        page.Markup.Should().NotContain("FisherOptions.Capabilities.", "3.2.0: the page has no control, so there is no capability to name");
    }

    /// <summary>The classes the controls that 3.2.0 removed were drawn with: the daemon card's, a shard's, an orphan's and the row's menu.</summary>
    private static readonly string[] RemovedControls =
    [
        ".ms-daemon-pause",
        ".ms-daemon-resume",
        ".ms-daemon-restart-high-water",
        ".ms-daemon-advance-high-water",
        ".ms-daemon-correct-progression",
        ".ms-shard-start",
        ".ms-shard-stop",
        ".ms-orphan-remove",
        ".ms-menu-item",
    ];

    /// <summary>
    /// 3.2.0: the page shows the daemon and leaves operating it to the application. With every capability on, Fisher's own coordinator
    /// running in this process and an orphaned progression row, there is no control to pause, resume, restart, advance, correct, start,
    /// stop, rebuild or remove, and no notice names a capability that once turned one on.
    /// </summary>
    [Fact]
    public async Task With_every_capability_and_the_daemon_hosted_here_the_projections_page_draws_no_daemon_control()
    {
        using FisherProjectionFile file = await FisherProjectionFile.CreateAsync();
        await file.InsertProgressionAsync("Retired:All", 1);
        await using FisherComponentContext context = await FisherKitPagesContext.Create(
            options => FisherProjectionFile.Configure(options, file.FilePath),
            options => options.Capabilities = FisherCapabilities.All(),
            daemon: true).ReadyAsync();
        await using RunningDaemon running = await RunningDaemon.StartAsync(context.Services, Xunit.TestContext.Current.CancellationToken);

        IRenderedComponent<Projections> page = Page<Projections>(context, "studio/fisher/projections");

        page.WaitForAssertion(() => page.Find(".ms-daemon-headline").TextContent.Trim().Should().Be("Hosted and running"));
        page.Find("[data-shard='" + FisherProjectionFile.Shard + "']").Should().NotBeNull();
        page.Find("[data-orphaned-row='Retired:All']").Should().NotBeNull();

        foreach (string control in RemovedControls)
        {
            page.FindAll(control).Should().BeEmpty("{0} operated the daemon, and the page no longer does", control);
        }

        page.FindAll(".ms-operations, [data-operation], .ms-confirm-dialog").Should().BeEmpty();
        page.FindAll(".ms-capability-disabled, .ms-write-refusal").Should().BeEmpty();
        page.FindAll(".ms-daemon-card button, .ms-projections-table button, .ms-orphaned-progression button").Should().BeEmpty();
        page.Markup.Should().NotContainAny("ControlDaemon", "RebuildProjections", "CorrectProgression", "RebuildShardTimeout");
    }

    /// <summary>The footnote says how lag is measured and coloured, and names nothing to set.</summary>
    [Fact]
    public async Task The_projections_footnote_says_the_two_figures_and_names_no_setting()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await file.StopStoreAsync();
        await using FisherComponentContext context = await FisherKitPagesContext.Create(
            options =>
            {
                FisherStoreFile.Configure(options, file.FilePath, tenanted: false);
                options.Projections.Add(new DataStudio.Fisher.Tests.Modules.ArchiveTotalsProjection(), JasperFx.Events.Projections.ProjectionLifecycle.Async);
            },
            options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true }).ReadyAsync();

        IRenderedComponent<Projections> page = Page<Projections>(context, "studio/fisher/projections");

        page.WaitForAssertion(() => page.FindAll(".ms-projections-footnote").Should().NotBeEmpty());
        string footnote = System.Text.RegularExpressions.Regex.Replace(page.Find(".ms-projections-footnote").TextContent, @"\s+", " ");
        footnote.Trim().Should().Be("Lag is the high water mark minus the shard's own sequence. Amber above 1,000 events, red above 100,000.");
        page.FindAll(".ms-projections-footnote code").Should().BeEmpty("nothing in the sentence is a setting to type");
    }

    /// <summary>The kit's pages say nothing of another store module: no sentence a page draws names a product or a table this host does not have.</summary>
    [Fact]
    public async Task No_page_names_the_other_store_modules_tables_or_options()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(file);

        IRenderedComponent<Overview> overview = Page<Overview>(context, "studio/fisher");
        overview.WaitForAssertion(() => overview.Markup.Should().Contain("Latest events"));

        IRenderedComponent<Projections> projections = Page<Projections>(context, "studio/fisher/projections");
        projections.WaitForAssertion(() => projections.Markup.Should().Contain("High water mark"));

        IRenderedComponent<DeadLetters> dead = Page<DeadLetters>(context, "studio/fisher/events/dead-letters");
        dead.WaitForAssertion(() => dead.Markup.Should().Contain("No dead letters"));

        foreach (IElement text in new[] { overview.Find(".ms-overview"), projections.Find(".ms-page"), dead.Find(".ms-page") })
        {
            text.TextContent.Should().NotContain("mt_").And.NotContain("Marten").And.NotContain("Postgres").And.NotContain("MartenOptions");
        }
    }
}
