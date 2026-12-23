using AngleSharp.Dom;

using Bunit;

using JasperFx.Events;
using JasperFx.Events.Projections;

using Microsoft.AspNetCore.Components;

using DataStudio.Fisher.Tests.Sql;
using DataStudio.Fisher.Tests.Support;
using DataStudio.StoreKit.Components.Pages;
using DataStudio.StoreKit.Components.Pages.Events;
using DataStudio.StoreKit.Components.Pages.Projections;

using Fisher;

namespace DataStudio.Fisher.Tests.Pages;

/// <summary>
/// What the pages of a Fisher store say: one name for one thing across them, no generic arity shown to a person, no number that was not read, and nothing about a capability Fisher has no operation for.
/// </summary>
public sealed class FisherPageWordingTests
{
    private static Task<FisherComponentContext> ContextAsync(Action<StoreOptions> store) =>
        FisherKitPagesContext.Create(store, options => options.Capabilities = new FisherCapabilities { BrowseDatabase = true }).ReadyAsync();

    private static IRenderedComponent<T> Page<T>(FisherComponentContext context, string address)
        where T : IComponent
    {
        context.Navigate(address);

        return context.Render<T>();
    }

    /// <summary>Two closed <c>Compacted&lt;T&gt;</c> are two registrations of one stored name, <c>compacted`1</c>: one event type, shown as <c>compacted</c>.</summary>
    [Fact]
    public async Task Two_compacted_types_are_one_event_type_on_every_page_and_no_page_shows_the_arity()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(options =>
        {
            FisherStoreFile.Configure(options, file.FilePath, tenanted: false);
            options.Events.AddEventType(typeof(Compacted<Order>));
            options.Events.AddEventType(typeof(Compacted<Customer>));
        });

        IRenderedComponent<EventTypes> types = Page<EventTypes>(context, "studio/fisher/events/types");
        types.WaitForAssertion(() => types.FindAll("tbody tr").Should().NotBeEmpty());
        int listed = types.FindAll("tbody tr").Count;
        types.FindAll("tbody tr").Select(static x => x.TextContent).Should().ContainSingle(static x => x.Contains("compacted", StringComparison.Ordinal));
        types.Find("table").TextContent.Should().NotContain("`");

        IRenderedComponent<Overview> overview = Page<Overview>(context, "studio/fisher");
        overview.WaitForAssertion(() => FactValue(overview, "event types").Should().Be(listed.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        overview.Find(".ms-page").TextContent.Should().NotContain("`");

        IRenderedComponent<DataStudio.StoreKit.Components.Pages.Configuration.Configuration> configuration =
            Page<DataStudio.StoreKit.Components.Pages.Configuration.Configuration>(context, "studio/fisher/config");
        configuration.WaitForAssertion(() => configuration.FindAll(".ms-config-card").Should().NotBeEmpty());
        configuration.FindAll(".ms-config-row").Where(static x => x.QuerySelector(".ms-config-name")?.TextContent.Trim() == "Event types")
            .Select(static x => x.QuerySelector(".ms-config-value")!.ChildNodes[0].TextContent.Trim())
            .Should().NotBeEmpty().And.OnlyContain(x => x == listed.ToString(System.Globalization.CultureInfo.InvariantCulture));

        IRenderedComponent<EventFlow> flow = Page<EventFlow>(context, "studio/fisher/events/flow");
        flow.WaitForAssertion(() => flow.FindAll("#ms-flow-type option").Should().NotBeEmpty());
        flow.FindAll("#ms-flow-type option").Select(static x => x.TextContent).Should().Contain("compacted").And.NotContain(static x => x.Contains('`', StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_flow_page_labels_each_of_its_selects()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(options =>
        {
            FisherStoreFile.Configure(options, file.FilePath, tenanted: false);
            options.Events.StreamIdentity = StreamIdentity.AsString;
            options.Projections.Snapshot<Booking>(SnapshotLifecycle.Async);
        });

        IRenderedComponent<EventFlow> flow = Page<EventFlow>(context, "studio/fisher/events/flow");

        flow.WaitForAssertion(() => flow.FindAll(".ms-flow-filters select").Should().HaveCount(2));
        flow.FindAll(".ms-flow-filters label.ms-header-control-label").Select(static x => (x.GetAttribute("for"), x.TextContent))
            .Should().Equal(("ms-flow-projection", "Projection"), ("ms-flow-type", "Event type"));
    }

    [Fact]
    public async Task A_stream_with_no_aggregate_type_is_called_that_on_the_overview_and_on_the_streams_page()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using (IDocumentSession session = file.Store.LightweightSession())
        {
            session.Events.StartStream(Guid.NewGuid(), new OrderPlaced("untold"));
            await session.SaveChangesAsync(Xunit.TestContext.Current.CancellationToken);
        }

        await using FisherComponentContext context = await ContextAsync(options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false));

        IRenderedComponent<Streams> streams = Page<Streams>(context, "studio/fisher/events/streams");
        streams.WaitForAssertion(() => streams.Find("tbody").TextContent.Should().Contain("no aggregate type"));
        streams.Markup.Should().NotContain("untyped");

        IRenderedComponent<Overview> overview = Page<Overview>(context, "studio/fisher");
        overview.WaitForAssertion(() => overview.Markup.Should().Contain("no aggregate type"));
        overview.Markup.Should().NotContain("untyped");
    }

    /// <summary>The header's picker calls the store by its registration's name; Fisher's own name for it, "Main" unless a host sets one, is labelled as Fisher's.</summary>
    [Fact]
    public async Task The_configuration_page_names_the_store_as_the_header_does_and_labels_Fishers_own_name()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(options => FisherStoreFile.Configure(options, file.FilePath, tenanted: false));

        IRenderedComponent<DataStudio.StoreKit.Components.Pages.Configuration.Configuration> page =
            Page<DataStudio.StoreKit.Components.Pages.Configuration.Configuration>(context, "studio/fisher/config");

        page.WaitForAssertion(() => page.FindAll(".ms-config-card-subtitle").Should().NotBeEmpty());
        page.Find(".ms-config-card-subtitle").TextContent.Should().Be("Default");
        page.FindAll(".ms-config-name").Select(static x => x.TextContent.Trim()).Should().Contain("Fisher's store name").And.NotContain("Store name");
    }

    /// <summary>The kind of a projection is part of what it is, so it stands with its name; the columns after Type are the shards'.</summary>
    [Fact]
    public async Task A_projections_kind_stands_under_its_name_and_never_started_under_progress()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(options =>
        {
            FisherStoreFile.Configure(options, file.FilePath, tenanted: false);
            options.Events.StreamIdentity = StreamIdentity.AsString;
            options.Projections.Snapshot<Booking>(SnapshotLifecycle.Async);
        });

        IRenderedComponent<Projections> page = Page<Projections>(context, "studio/fisher/projections");

        page.WaitForAssertion(() => page.FindAll(".ms-projection-row").Should().ContainSingle());
        IElement row = page.Find(".ms-projection-row");
        row.QuerySelector(".ms-projection-name .ms-projection-subscription")!.TextContent.Should().Be("SingleStreamProjection");
        row.QuerySelectorAll("td").Select(static x => x.TextContent.Trim()).Should().NotContain("SingleStreamProjection", "the kind is not a column's value");
        page.Find(".ms-shard-progress-cell").TextContent.Should().Contain("never started");
        page.Find("thead th.ms-projection-type").TextContent.Should().Be("Type");
        page.FindAll(".ms-shard-row td.ms-projection-type").Should().OnlyContain(static x => x.TextContent.Trim().Length == 0, "a narrow screen leaves the column out, so it holds nothing a visitor needs");
    }

    /// <summary>A file that is not there answers no count: the overview says "unknown" for every number that was not read, never 0.</summary>
    [Fact]
    public async Task The_overview_of_a_file_that_is_not_there_says_unknown_and_never_zero()
    {
        await using FisherStoreFile file = await FisherStoreFile.PlainAsync();
        await using FisherComponentContext context = await ContextAsync(options => FisherStoreFile.Configure(options, Path.Combine(file.Folder, "absent.db"), tenanted: false));

        IRenderedComponent<Overview> page = Page<Overview>(context, "studio/fisher");

        page.WaitForAssertion(() => FactValue(page, "streams").Should().Be("unknown"));
        page.WaitForAssertion(() => FactValue(page, "high-water mark").Should().Be("unknown"));
        StatValue(page, "Dead letters").Should().Be("unknown");
        StatValue(page, "Max projection lag").Should().Be("unknown");
        StatValue(page, "Daemon").Should().Be("unknown", "nothing was read, so nothing says where the daemon runs");
        File.Exists(Path.Combine(file.Folder, "absent.db")).Should().BeFalse("a read makes no file (D54)");
    }

    private static string FactValue<T>(IRenderedComponent<T> page, string label)
        where T : IComponent =>
        page.FindAll(".ms-fact")
            .Single(x => x.QuerySelector(".ms-fact-label")?.TextContent.Trim() == label)
            .QuerySelector(".ms-fact-value")!.TextContent.Trim();

    private static string StatValue<T>(IRenderedComponent<T> page, string label)
        where T : IComponent =>
        page.FindAll(".ms-stat-tile")
            .Single(x => x.QuerySelector(".ms-stat-tile-label")?.TextContent.Trim().StartsWith(label, StringComparison.Ordinal) == true)
            .QuerySelector(".ms-stat-tile-value")!.TextContent.Trim();
}
