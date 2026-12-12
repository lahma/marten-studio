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
using DataStudio.StoreKit.Services;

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
            page.Markup.Should().Contain("This store keeps no data per tenant");
        }

        await using FisherStoreFile tenanted = await FisherStoreFile.TenantedAsync();
        await using FisherComponentContext conjoined = await ContextAsync(tenanted, tenanted: true);

        IRenderedComponent<Tenants> list = Page<Tenants>(conjoined, "studio/fisher/tenants");

        list.WaitForAssertion(() => list.Markup.Should().Contain(FisherStoreFile.Acme).And.Contain(FisherStoreFile.Globex));
        list.FindAll(".ms-tenants-none").Should().BeEmpty();
    }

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
        page.Markup.Should().Contain("FisherOptions.Capabilities.ControlDaemon", "a control that is off names the property that turns it on");
    }

    /// <summary>
    /// UI-610 defect 9: Fisher has no option that names a projection's lag thresholds, so the footnote says only what is true of it - the shard's own progression row may carry thresholds - and never sets an English
    /// phrase in a code span as though it were a setting.
    /// </summary>
    [Fact]
    public async Task The_projections_footnote_names_no_option_Fisher_does_not_have()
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
        footnote.Should().Contain("unless its progression row carries thresholds of its own, which Fisher creates and does not write");
        footnote.Should().NotContain("the warning and critical thresholds a projection declares").And.NotContain("names the shard's projection");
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
