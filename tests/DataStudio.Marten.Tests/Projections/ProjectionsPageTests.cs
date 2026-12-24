using AngleSharp.Dom;

using Bunit;

using JasperFx.Events.Projections;

using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Components;
using DataStudio.StoreKit.Components.Pages.Projections;

using Page = DataStudio.StoreKit.Components.Pages.Projections.Projections;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// The projections screen: the daemon card's three states, the lag colours, the orphaned rows, and - since 3.2.0 - no
/// control that operates the daemon, whatever the capabilities.
/// </summary>
public class ProjectionsPageTests
{
    [Fact]
    public async Task A_hosted_running_daemon_is_said_so()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-daemon-headline").TextContent.Trim().Should().Be("Hosted and running");
        page.Find(".ms-daemon-card").ClassList.Should().Contain("ms-daemon-success");
    }

    [Fact]
    public async Task A_daemon_hosted_here_but_stopped_is_drawn_differently_from_one_that_is_running()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithStoppedDaemon().WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-daemon-headline").TextContent.Trim().Should().Be("Hosted, stopped");
        page.Find(".ms-daemon-card").ClassList.Should().Contain("ms-daemon-error");
    }

    /// <summary>
    /// A daemon somewhere else is a supported deployment, not a fault: the progress still renders, and the card says
    /// why in plain words (AGENTS.md hard rule 11).
    /// </summary>
    [Fact]
    public async Task A_daemon_hosted_elsewhere_still_renders_progress_and_says_where_it_is_not()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithNoDaemonHere().WithProjection("DailySales", sequence: 900);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-daemon-headline").TextContent.Trim().Should().Be("Not hosted in this process");
        page.Find(".ms-daemon-explanation").TextContent.Should().Contain("AddAsyncDaemon");

        // The row is still there, with its numbers.
        page.Find("[data-shard='DailySales:All'] .ms-shard-lag").TextContent.Trim().Should().Be("100");
    }

    /// <summary>
    /// Async projections, no daemon here, and nothing has ever advanced: that combination, and only that
    /// combination, is worth a banner.
    /// </summary>
    [Fact]
    public async Task Nothing_running_the_projections_anywhere_raises_the_amber_banner()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithNoDaemonHere().WithProjection("DailySales", sequence: 0, hasProgressRow: false);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.FindAll(".ms-no-daemon-banner").Should().ContainSingle();
    }

    /// <summary>
    /// A database with no event tables is why everything below reads "never started", and it is not the
    /// same problem as a daemon nobody is hosting — so it is said in its own words and the daemon banner
    /// stands down. Marten creates those tables on the first append; the studio never does (hard rule 14).
    /// </summary>
    [Fact]
    public async Task A_database_with_no_event_store_says_so_instead_of_blaming_the_daemon()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.HasEventStore = false;
        context.ProjectionData.WithNoDaemonHere().WithProjection("DailySales", sequence: 0, hasProgressRow: false);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-empty-title").TextContent.Should().Contain("No event store in this database");
        page.FindAll(".ms-no-daemon-banner").Should().BeEmpty(
            "the daemon is not the reason, and pointing an operator at it would send them the wrong way");
    }

    [Fact]
    public async Task A_daemon_that_has_advanced_somewhere_else_raises_no_banner()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithNoDaemonHere().WithProjection("DailySales", sequence: 900);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.FindAll(".ms-no-daemon-banner").Should().BeEmpty();
    }

    [Theory]
    [InlineData(1_000, "ms-lag-ok")]
    [InlineData(2_500, "ms-lag-warning")]
    [InlineData(200_000, "ms-lag-critical")]
    public async Task Lag_wears_the_colour_of_its_severity(long highWaterMark, string expectedClass)
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.HighWaterMark = highWaterMark;
        context.ProjectionData.WithProjection("DailySales", sequence: 1_000);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find("[data-shard='DailySales:All'] .ms-shard-lag").ClassList.Should().Contain(expectedClass);
    }

    [Fact]
    public async Task An_inline_projection_has_a_row_and_no_shard_progress()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithProjection("OrderSummary", ProjectionLifecycle.Inline);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find("[data-projection='OrderSummary'] .ms-lifecycle").TextContent.Trim().Should().Be("Inline");
        page.Find("[data-projection='OrderSummary'] .ms-projection-note").TextContent
            .Should().Contain("does not run this");
        page.FindAll(".ms-shard-row").Should().BeEmpty();
    }

    /// <summary>
    /// A shard that has never started is not a shard sitting at zero, and the page must not draw them the
    /// same way (plan section 4.8).
    /// </summary>
    [Fact]
    public async Task A_shard_that_has_never_started_says_so_rather_than_showing_a_zero()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithProjection("DailySales", sequence: 0, hasProgressRow: false, agentStatus: null);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find("[data-shard='DailySales:All']").TextContent.Should().Contain("never started");
    }

    [Fact]
    public async Task A_paused_shard_shows_its_reason_and_a_skipped_count()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithProjection(
            "ShipmentTracker", agentStatus: "Paused", pauseReason: "Too many errors", skipped: 3);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find("[data-shard='ShipmentTracker:All'] .ms-shard-pause").TextContent.Should().Contain("Too many errors");
        page.Find("[data-shard='ShipmentTracker:All'] .ms-shard-skipped").TextContent.Should().Contain("3");
    }

    // --------------------------------------------------------------------------------------------
    // No control (3.2.0)
    // --------------------------------------------------------------------------------------------

    /// <summary>The classes the controls that 3.2.0 removed were drawn with: the daemon card's, a shard's, an orphan's and the row's menu.</summary>
    internal static readonly string[] RemovedControls =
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
    /// 3.2.0: the page shows the daemon and leaves operating it to the application. With every capability on, the daemon
    /// hosted here and running an agent, a paused shard and an orphaned row whose removal call is shown, there is still no
    /// control to pause, resume, restart, advance, correct, start, stop, rebuild or remove, no running-operation list and
    /// no notice about a capability that once turned one on.
    /// </summary>
    [Fact]
    public async Task With_every_capability_and_the_daemon_hosted_here_no_daemon_control_is_drawn()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData
            .WithProjection("DailySales")
            .WithProjection("ShipmentTracker", agentStatus: "Paused", pauseReason: "Too many errors")
            .WithAgentHere("DailySales:All")
            .WithOrphan("RetiredProjection:All", sequence: 17);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        // The facts are all there: the daemon is hosted here, the rows and the orphan with Marten's own call.
        page.Find(".ms-daemon-headline").TextContent.Trim().Should().Be("Hosted and running");
        page.Find("[data-shard='DailySales:All']").Should().NotBeNull();
        page.Find("[data-shard='ShipmentTracker:All'] .ms-shard-pause").TextContent.Should().Contain("Too many errors");
        page.Find(".ms-orphaned-progression-calls").TextContent.Should().Contain("DeleteProjectionProgressByShardNameAsync");

        foreach (string control in RemovedControls)
        {
            page.FindAll(control).Should().BeEmpty("{0} operated the daemon, and the page no longer does", control);
        }

        page.FindAll(".ms-operations, [data-operation], .ms-confirm-dialog").Should().BeEmpty();
        page.FindAll(".ms-capability-disabled, .ms-write-refusal").Should().BeEmpty();
        page.FindAll(".ms-daemon-card button, .ms-projections-table button, .ms-orphaned-progression button").Should().BeEmpty();
        page.Markup.Should().NotContainAny("ControlDaemon", "RebuildProjections", "CorrectProgression", "RebuildShardTimeout");
    }

    /// <summary>
    /// 1.2-FINAL-FIX-4: Version and Shards are not columns of their own (a number each in a column as wide as its header ran Actions out
    /// of its region on ubuntu's fonts); they are the second line of the projection's name cell, each value visible and the version with
    /// its label for a screen reader.
    /// </summary>
    [Fact]
    public async Task The_version_and_the_shard_count_are_the_second_line_of_the_name_cell_and_not_columns()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.FindAll(".ms-projections-table thead th").Select(static x => x.TextContent.Trim())
            .Should().Equal("Projection / shard", "Type", "Progress", "Lag", "Status", "Last progress");

        var meta = page.Find(".ms-projection-row .ms-projection-meta");
        meta.ParentElement!.LocalName.Should().Be("th", "the line is in the name cell");
        meta.QuerySelector(".ms-projection-version")!.TextContent.Should().Be("v1");
        meta.QuerySelector(".ms-projection-shard-count")!.TextContent.Should().Be("1");
        meta.TextContent.Replace("\n", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries).Should().Contain(["Version", "v1", "1", "shard"]);
        meta.QuerySelector(".ms-sr-only")!.TextContent.Should().Be("Version ");

        // Every row of the table has the same six columns' worth of cells (3.2.0 removed Actions).
        page.Find(".ms-projection-row").Children.Sum(static x => int.Parse(x.GetAttribute("colspan") ?? "1", System.Globalization.CultureInfo.InvariantCulture)).Should().Be(6);
        page.Find(".ms-shard-row").Children.Sum(static x => int.Parse(x.GetAttribute("colspan") ?? "1", System.Globalization.CultureInfo.InvariantCulture)).Should().Be(6);
    }

    /// <summary>
    /// The Type cell is narrower than <c>SingleStreamProjection</c> on most screens, so a generic name may wrap before its type
    /// arguments - which tell one snapshot's row from another's - and the whole name is the cell's title.
    /// </summary>
    [Fact]
    public async Task A_generic_implementation_type_may_wrap_before_its_type_arguments_and_is_the_cells_title()
    {
        await using var context = new StudioComponentContext();

        IElement type = context.Render<ProjectionRow>(static parameters => parameters
                .Add(static x => x.Name, "Booking")
                .Add(static x => x.Lifecycle, "Inline")
                .Add(static x => x.ImplementationType, "SingleStreamProjection<Booking, Guid>"))
            .Find("td.ms-projection-type");

        type.TextContent.Should().Be("SingleStreamProjection<Booking, Guid>", "a break point adds no character");
        type.GetAttribute("title").Should().Be("SingleStreamProjection<Booking, Guid>");
        type.InnerHtml.Should().StartWith("SingleStreamProjection&lt;<wbr>Booking, Guid&gt;");
    }

    // --------------------------------------------------------------------------------------------
    // Orphaned progression rows (M4) - 0.5's "Unregistered shards"
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// F2 and M4: a progression row nothing registers advances gets its own section, with why, and the hand-over -
    /// what it is, and that removing it is the host's decision - rather than being invented into a projection row.
    /// </summary>
    [Fact]
    public async Task Orphaned_progression_rows_are_counted_named_and_handed_over_under_their_own_heading()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData
            .WithProjection("DailySales")
            .WithOrphan("RetiredProjection:All", sequence: 17);

        await context.ReadyAsync();

        var page = context.Render<Page>();

        var section = page.Find(".ms-orphaned-progression");
        section.QuerySelector("h2")!.TextContent.Should().Be("Orphaned progression rows");
        section.QuerySelector(".ms-orphaned-progression-count")!.TextContent.Should().Be("1 orphaned progression row");

        // D55: what the section says about its rows is the page's About, word for word, under the section's own heading.
        page.Find(".ms-about .ms-about-heading").TextContent.Should().Be("Orphaned progression rows");
        page.Find(".ms-about .ms-orphaned-progression-note").TextContent.Should().Be(MartenStoreText.Instance.OrphanHandOver);
        section.QuerySelectorAll(".ms-orphaned-progression-note").Should().BeEmpty("it moved to the About");

        var row = page.Find("[data-orphaned-row='RetiredProjection:All']");
        row.TextContent.Should().Contain("17");
        row.QuerySelector(".ms-orphaned-progression-reason")!.TextContent
            .Should().Be("No projection or subscription named RetiredProjection is registered: it was renamed or removed.");

        // Marten's own removal by name is the call for the host's own code, beside the advisor's heading over the equivalent
        // statement for its migrations: the studio runs neither (3.2.0 removed its Remove), so the section has no button.
        page.Find(".ms-orphaned-progression-sql summary").TextContent.Should().Be("For your own migrations - the studio never runs this");
        page.FindAll(".ms-orphaned-progression-sql .ms-orphaned-progression-calls").Should().BeEmpty("the call is the host's code, the SQL its migrations");
        page.Find(".ms-orphaned-progression-call p").TextContent.Should().Be(MartenStoreText.Instance.OrphanCallLead);
        page.Find(".ms-orphaned-progression-calls").TextContent
            .Should().Be("""await ((IEventDatabase) database).DeleteProjectionProgressByShardNameAsync("RetiredProjection:All");""");
        page.Find(".ms-orphaned-progression-sql-statements").TextContent
            .Should().Be("""DELETE FROM "events"."mt_event_progression" WHERE "name" = 'RetiredProjection:All';""");
        section.QuerySelectorAll("button").Should().BeEmpty();

        // And it is not smuggled into the projections table as a shard of something that is registered.
        page.FindAll("[data-shard='RetiredProjection:All']").Should().BeEmpty();
    }

    /// <summary>A visitor the store policy refuses the whole database is told how many, and why not which.</summary>
    [Fact]
    public async Task Orphans_are_counted_and_not_named_for_a_visitor_short_of_the_whole_database()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData
            .WithProjection("DailySales")
            .WithOrphan("RetiredProjection:All")
            .WithOrphan("OtherRetired:All")
            .WithOrphanNamesWithheld();

        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-orphaned-progression-count").TextContent.Should().Be("2 orphaned progression rows");
        page.Find(".ms-orphaned-progression-withheld").TextContent.Should().Be(OrphanWording.NamesWithheld);
        page.FindAll(".ms-orphaned-progression-row").Should().BeEmpty();
        page.FindAll(".ms-orphaned-progression-sql").Should().BeEmpty();
        page.Markup.Should().NotContain("RetiredProjection");
    }

    /// <summary>A row the daemon may still read is named, marked, and offered no statement.</summary>
    [Fact]
    public async Task A_prior_version_row_the_daemon_still_reads_is_offered_no_statement()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData
            .WithProjection("DailySales")
            .WithOrphan("DailySales:All", reason: OrphanReason.OtherVersion, readByDaemon: true);

        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find("[data-orphaned-row='DailySales:All'] .ms-orphan-read").TextContent.Should().Be("read by the daemon");
        page.FindAll(".ms-orphaned-progression-sql").Should().BeEmpty("the only row is one the daemon still reads");
    }

    [Fact]
    public async Task With_no_orphan_the_section_is_absent()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.FindAll(".ms-orphaned-progression").Should().BeEmpty();
    }

    // --------------------------------------------------------------------------------------------
    // Live state
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// The page takes a tracker lease when it opens and gives it back when it goes: a studio nobody has
    /// open observes nothing.
    /// </summary>
    [Fact]
    public async Task The_page_leases_the_tracker_while_it_is_open_and_releases_it_on_dispose()
    {
        var context = new StudioComponentContext();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        IRenderedComponent<Page> page = context.Render<Page>();
        page.Should().NotBeNull();

        context.ProjectionData.Subscriptions.Should().Be(1);
        context.ProjectionData.Releases.Should().Be(0);

        await context.DisposeAsync();

        context.ProjectionData.Releases.Should().Be(1);
    }

    [Fact]
    public async Task A_live_shard_is_marked_as_coming_from_the_tracker()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithProjection("DailySales", isLive: true);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find("[data-shard='DailySales:All'] .ms-shard-live").TextContent.Trim().Should().Be("live");
    }

    // --------------------------------------------------------------------------------------------
    // The width of it
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// Nine columns of shard progress measured 1120px inside a 1040px laptop column and 1024px inside a
    /// 334px phone one, and the columns past LAG were simply cut off.
    /// </summary>
    [Fact]
    public async Task The_table_is_in_a_scroll_region_rather_than_being_clipped()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        context.Render<Page>().ShouldPutEveryTableInALabelledScrollRegion();
    }

    /// <summary>1.2-UX-FIX-FU (U7): a projection's name and its shard's name may wrap after an underscore or a dot, and read as written.</summary>
    [Fact]
    public async Task A_long_projection_name_and_its_shard_name_break_after_an_underscore_and_read_as_written()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithProjection("daily_sales_by_customer_and_region");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        IElement name = page.Find("[data-projection='daily_sales_by_customer_and_region'] .ms-projection-name .ms-mono");
        name.InnerHtml.Should().Contain("daily_<wbr>sales_<wbr>by_<wbr>customer_<wbr>and_<wbr>region");
        name.TextContent.Should().Be("daily_sales_by_customer_and_region", "<wbr> adds no character");

        page.Find(".ms-shard-name").InnerHtml.Should().Contain("_<wbr>");
    }

    /// <summary>
    /// "the async daemon does not run this" is a note, not part of the projection's name. It sits in a
    /// <c>&lt;th&gt;</c>, and the header styling uppercased and letter-spaced it, so the row read
    /// <c>ORDERSUMMARY INLINE THE ASYNC DAEMON DOES NOT RUN THIS</c> as one shouted phrase. It is its own
    /// element so the stylesheet can put it on its own line in its own case; the lifecycle badge stays
    /// beside the name, because that one is a label.
    /// </summary>
    [Fact]
    public async Task The_lifecycle_note_is_its_own_element_beneath_the_name()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithProjection("OrderSummary", lifecycle: ProjectionLifecycle.Inline);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        IElement name = page.Find("[data-projection='OrderSummary'] .ms-projection-name");
        IElement note = name.QuerySelector(".ms-projection-note")!;

        note.Should().NotBeNull("the note has to be addressable for the stylesheet to un-shout it");
        note.TextContent.Trim().Should().Be("the async daemon does not run this");
        name.QuerySelector(".ms-lifecycle").Should().NotBeNull("the lifecycle badge stays beside the name");
    }

    // --------------------------------------------------------------------------------------------
    // Failure
    // --------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_read_that_fails_is_reported_on_the_page_with_a_retry()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.Failure = new InvalidOperationException("the database went away");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-error-alert").TextContent.Should().Contain("InvalidOperationException was thrown; event 9238 in the server log says why");
    }
}
