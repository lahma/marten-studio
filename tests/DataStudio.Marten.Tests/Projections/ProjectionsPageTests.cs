using DataStudio.Services;
using AngleSharp.Dom;

using Bunit;

using JasperFx.Events.Projections;

using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Components;

using Page = DataStudio.StoreKit.Components.Pages.Projections.Projections;
using DataStudio.Database.Services;
using Microsoft.AspNetCore.Components.Web;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// The projections screen: the daemon card's three states, the lag colours, the gating, and the rebuild
/// dialog that will not confirm until the projection's name has been typed.
/// </summary>
public class ProjectionsPageTests
{
    [Fact]
    public async Task A_hosted_running_daemon_is_said_so_and_its_controls_are_offered()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-daemon-headline").TextContent.Trim().Should().Be("Hosted and running");
        page.Find(".ms-daemon-card").ClassList.Should().Contain("ms-daemon-success");
        page.Find(".ms-daemon-pause").HasAttribute("disabled").Should().BeFalse();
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
    /// A daemon somewhere else is a supported deployment, not a fault: the progress still renders, the
    /// controls do not, and the card says why in plain words (AGENTS.md hard rule 11).
    /// </summary>
    [Fact]
    public async Task A_daemon_hosted_elsewhere_still_renders_progress_and_explains_the_missing_controls()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithNoDaemonHere().WithProjection("DailySales", sequence: 900);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-daemon-headline").TextContent.Trim().Should().Be("Not hosted in this process");
        page.Find(".ms-daemon-explanation").TextContent.Should().Contain("AddAsyncDaemon");
        page.Find(".ms-daemon-unavailable").TextContent.Should().Contain("read from the database");

        // The row is still there, with its numbers.
        page.Find("[data-shard='DailySales:All'] .ms-shard-lag").TextContent.Trim().Should().Be("100");

        // And every control that needs a daemon is disabled rather than missing.
        page.Find(".ms-daemon-pause").HasAttribute("disabled").Should().BeTrue();

        // The row's menu draws Rebuild with the reason (MenuButton has no disabled state: the item does nothing when chosen).
        page.Find(".ms-menu-item .ms-menu-item-detail").TextContent.Should().Contain("No async daemon is hosted");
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
    // Gating
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// Under <c>ReadOnly</c> the controls are not rendered at all: there is no capability a host could
    /// turn on to bring them back without turning the master switch off first.
    /// </summary>
    [Fact]
    public async Task ReadOnly_hides_every_control()
    {
        await using var context = new StudioComponentContext().WithReadOnly();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.FindAll(".ms-daemon-pause").Should().BeEmpty();
        page.FindAll(".ms-daemon-resume").Should().BeEmpty();
        page.FindAll(".ms-menu-item").Should().BeEmpty();
        page.FindAll(".ms-shard-start").Should().BeEmpty();
    }

    /// <summary>
    /// With the master switch off but the capability not granted, the control is rendered disabled and
    /// names the exact property a host would set (D4).
    /// </summary>
    [Fact]
    public async Task A_capability_that_is_off_disables_its_controls_and_names_the_option()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        IElement pause = page.Find(".ms-daemon-pause");
        pause.HasAttribute("disabled").Should().BeTrue();
        pause.GetAttribute("title").Should().Contain("MartenOptions.Capabilities.ControlDaemon");

        page.Markup.Should().Contain("MartenOptions.Capabilities.ControlDaemon");
        page.FindAll(".ms-capability-disabled").Should().HaveCount(2, "ControlDaemon and CorrectProgression are both off");
    }

    /// <summary>
    /// With the capabilities granted the notices go, and the per-agent controls come back - but only
    /// once the coordinator has been paused, because with it running they would undo themselves.
    /// </summary>
    [Fact]
    public async Task Granting_the_capabilities_removes_the_disabled_notices()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales").WithStudioPause();
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.FindAll(".ms-capability-disabled").Should().BeEmpty();
        page.Find(".ms-daemon-pause").HasAttribute("disabled").Should().BeFalse();
        page.Find(".ms-shard-start").HasAttribute("disabled").Should().BeFalse();
    }

    // --------------------------------------------------------------------------------------------
    // Actions
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// With the coordinator paused the per-agent controls act on the daemon, and they name the shard.
    /// </summary>
    [Fact]
    public async Task Starting_and_stopping_a_shard_reaches_the_service_by_shard_name()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales").WithStudioPause();
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-shard-stop").Click();
        page.WaitForAssertion(() => context.ProjectionData.Calls.Should().Equal("StopAgent:DailySales:All"));

        page.Find(".ms-shard-start").Click();

        page.WaitForAssertion(() => context.ProjectionData.Calls
            .Should().Equal("StopAgent:DailySales:All", "StartAgent:DailySales:All"));
    }

    /// <summary>A service refusal is what the visitor sees, not what the log sees.</summary>
    [Fact]
    public async Task A_refused_action_is_reported_on_the_page()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        context.ProjectionData.ActionFailure =
            Support.MartenSpine.Denied(StudioCapability.ControlDaemon, CapabilityDenialReason.Disabled);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-daemon-restart-high-water").Click();

        page.WaitForAssertion(() =>
        {
            context.Toasts.Messages.Should().ContainSingle();
            context.Toasts.Messages[0].Message.Should().Contain("MartenOptions.Capabilities.ControlDaemon");
        });
    }

    [Fact]
    public async Task A_running_operation_is_shown_with_its_handle()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales").WithRunningOperation("abc123", "DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find("[data-operation='abc123']").TextContent.Should().Contain("Rebuild DailySales");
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
            .Should().Equal("Projection / shard", "Type", "Progress", "Lag", "Status", "Last progress", "Actions");

        var meta = page.Find(".ms-projection-row .ms-projection-meta");
        meta.ParentElement!.LocalName.Should().Be("th", "the line is in the name cell");
        meta.QuerySelector(".ms-projection-version")!.TextContent.Should().Be("v1");
        meta.QuerySelector(".ms-projection-shard-count")!.TextContent.Should().Be("1");
        meta.TextContent.Replace("\n", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries).Should().Contain(["Version", "v1", "1", "shard"]);
        meta.QuerySelector(".ms-sr-only")!.TextContent.Should().Be("Version ");

        // Every row of the table has the same seven columns' worth of cells.
        page.Find(".ms-projection-row").Children.Sum(static x => int.Parse(x.GetAttribute("colspan") ?? "1", System.Globalization.CultureInfo.InvariantCulture)).Should().Be(7);
        page.Find(".ms-shard-row").Children.Sum(static x => int.Parse(x.GetAttribute("colspan") ?? "1", System.Globalization.CultureInfo.InvariantCulture)).Should().Be(7);
    }

    /// <summary>
    /// 1.2-FINAL-FIX-3 (G2): an operation the page showed as running and no longer lists has its last word read from the tracker and shown
    /// as a toast - the rebuild's result line, however it ended.
    /// </summary>
    [Theory]
    [InlineData(nameof(StudioOperationState.Succeeded), "Completed. Handed DailySales:All back to the coordinator, which starts it again.", "Success")]
    [InlineData(nameof(StudioOperationState.Failed), "the replay timed out. Nothing was handed back to the coordinator: the shards of DailySales are as the rebuild left them.", "Error")]
    [InlineData(nameof(StudioOperationState.Cancelled), "Cancelled. Nothing was handed back to the coordinator: the shards of DailySales are as the rebuild left them.", "Info")]
    public async Task A_finished_operation_the_page_showed_as_running_is_reported_as_a_toast(string stateName, string message, string level)
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales").WithRunningOperation("abc123", "DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();
        page.Find("[data-operation='abc123']").Should().NotBeNull();
        context.Toasts.Messages.Should().BeEmpty("nothing has finished yet");

        context.ProjectionData.FinishOperation("abc123", Enum.Parse<StudioOperationState>(stateName), message);
        page.Find(".ms-projections-refresh").Click();

        page.WaitForAssertion(() => context.Toasts.Messages.Should().ContainSingle(x => x.Message == "Rebuild of DailySales: " + message));
        context.Toasts.Messages.Single().Level.ToString().Should().Be(level);
        page.FindAll("[data-operation='abc123']").Should().BeEmpty();

        // And only once: the next poll finds nothing new.
        await page.Find(".ms-projections-refresh").ClickAsync(new MouseEventArgs());
        context.Toasts.Messages.Should().ContainSingle();
    }

    // --------------------------------------------------------------------------------------------
    // The rebuild dialog
    // --------------------------------------------------------------------------------------------

    /// <summary>The confirm button of whichever dialog is open. There is never more than one.</summary>
    private const string ConfirmButton = ".ms-confirm-actions .ms-button-danger";

    /// <summary>Its Cancel button.</summary>
    private const string CancelButton = ".ms-confirm-actions .ms-button:not(.ms-button-danger)";

    /// <summary>
    /// Why every click below is followed by a <c>WaitFor…</c> rather than a <c>Find</c>.
    /// </summary>
    /// <remarks>
    /// Opening the rebuild dialog awaits <c>DescribeRebuildAsync</c> before <c>rebuild</c> is set, and a
    /// bUnit <c>Click()</c> returns as soon as the handler yields - so the dialog is not in the markup
    /// yet on the next line. In Debug on a warm machine the continuation usually runs first and the bare
    /// <c>Find</c> passed; on GitHub Actions in Release it did not, and
    /// <c>The_rebuild_dialog_states_the_scope_and_will_not_confirm_until_the_name_is_typed</c> failed
    /// with <c>No elements were found that matches the selector '.ms-confirm-dialog'</c>. The rule for
    /// this file: after any action whose handler awaits anything, wait on the assertion.
    /// </remarks>
    private const string ConfirmDialog = ".ms-confirm-dialog";

    [Fact]
    public async Task The_rebuild_dialog_states_the_scope_and_will_not_confirm_until_the_name_is_typed()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.HighWaterMark = 4_321;
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-menu-item").Click();

        IElement dialog = page.WaitForElement(ConfirmDialog);
        dialog.TextContent.Should().Contain("4,321");
        dialog.TextContent.Should().Contain("mt_doc_dailysales");

        // Nothing typed: the button is there and refuses.
        page.Find(ConfirmButton).IsBlocked().Should().BeTrue();

        await page.Find(ConfirmButton).ClickAsync(new MouseEventArgs());
        context.ProjectionData.Calls.Should().NotContain("Rebuild:DailySales");

        // The wrong name does not do either.
        page.Find(".ms-confirm-input").Input("dailysales");
        page.WaitForAssertion(() => page.Find(ConfirmButton).IsBlocked().Should().BeTrue());

        // The right one does.
        page.Find(".ms-confirm-input").Input("DailySales");
        page.WaitForAssertion(() => page.Find(ConfirmButton).IsBlocked().Should().BeFalse());

        page.Find(ConfirmButton).Click();

        page.WaitForAssertion(() => context.ProjectionData.Calls.Should().Contain("Rebuild:DailySales"));
    }

    /// <summary>
    /// B1: Marten tears the projection's tables down before the per-shard timeout starts applying to the
    /// replay, so the budget is part of what a person is consenting to and the dialog has to say it.
    /// </summary>
    [Fact]
    public async Task The_rebuild_dialog_states_the_per_shard_timeout_and_that_the_tables_are_emptied_first()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.ShardTimeout = TimeSpan.FromHours(2);
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-menu-item").Click();

        page.WaitForElement(".ms-rebuild-timeout").TextContent.Should().Contain("2 h");

        string note = page.Find(".ms-rebuild-timeout-note").TextContent;
        note.Should().Contain("emptied first");
        note.Should().Contain("MartenOptions.RebuildShardTimeout");
    }

    /// <summary>
    /// F7: the typed confirmation is the shared dialog's, so there is one implementation of the rule
    /// rather than one per screen that needs it.
    /// </summary>
    [Fact]
    public async Task The_rebuild_dialog_uses_the_shared_confirm_dialog()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-menu-item").Click();

        page.WaitForAssertion(() => page.FindAll(ConfirmDialog).Should().ContainSingle());
        page.FindAll(".ms-confirm-input").Should().ContainSingle();
        page.FindAll(".ms-rebuild-input").Should().BeEmpty("the private type-to-confirm box is gone");
        page.Find(".ms-rebuild-scope").TextContent.Should().Contain("DailySales:All");
    }

    [Fact]
    public async Task Cancelling_the_rebuild_dialog_starts_nothing()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-menu-item").Click();
        page.WaitForElement(ConfirmDialog);

        page.Find(CancelButton).Click();

        page.WaitForAssertion(() => page.FindAll(ConfirmDialog).Should().BeEmpty());
        context.ProjectionData.Calls.Should().NotContain("Rebuild:DailySales");
    }

    // --------------------------------------------------------------------------------------------
    // One rebuild per projection, and stopping one
    // --------------------------------------------------------------------------------------------

    /// <summary>
    /// B3: two rebuilds of one projection would race over the same tables, so the button goes away while
    /// one is running - on every circuit, because the tracker the page reads is the singleton.
    /// </summary>
    [Fact]
    public async Task A_projection_that_is_already_being_rebuilt_cannot_be_rebuilt_again()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData
            .WithProjection("DailySales")
            .WithProjection("ShipmentTracker")
            .WithRunningOperation("abc123", "DailySales");

        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find("[data-projection='DailySales'] .ms-menu-item .ms-menu-item-detail").TextContent.Should().Contain("already running");

        page.FindAll("[data-projection='ShipmentTracker'] .ms-menu-item .ms-menu-item-detail")
            .Should().BeEmpty("only the projection being rebuilt is held back");
    }

    /// <summary>
    /// The service answers a second rebuild with the running one rather than starting anything, and the
    /// page says so rather than claiming it started something.
    /// </summary>
    [Fact]
    public async Task A_rebuild_that_was_already_running_is_reported_as_such()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales");
        context.ProjectionData.RebuildStarts = false;
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-menu-item").Click();
        page.WaitForElement(ConfirmDialog);

        page.Find(".ms-confirm-input").Input("DailySales");
        page.WaitForAssertion(() => page.Find(ConfirmButton).IsBlocked().Should().BeFalse());

        page.Find(ConfirmButton).Click();

        page.WaitForAssertion(() => context.Toasts.Messages.Select(x => x.Message)
            .Should().Contain(x => x.Contains("already being rebuilt", StringComparison.Ordinal)));
    }

    /// <summary>
    /// F8: cancelling a replay leaves a partial projection, so it is offered behind the same capability
    /// that started it and behind a confirmation that says what it costs.
    /// </summary>
    [Fact]
    public async Task Cancelling_a_running_operation_asks_first_and_then_reaches_the_service()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithProjection("DailySales").WithRunningOperation("abc123", "DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find("[data-operation='abc123'] .ms-operation-cancel").Click();

        page.WaitForElement(ConfirmDialog).TextContent.Should().Contain("leaves the projection partial");
        context.ProjectionData.Calls.Should().NotContain("CancelOperation:abc123");

        page.Find(ConfirmButton).Click();

        page.WaitForAssertion(() => context.ProjectionData.Calls.Should().Contain("CancelOperation:abc123"));
    }

    [Fact]
    public async Task Without_the_rebuild_capability_a_running_operation_offers_no_cancel()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithProjection("DailySales").WithRunningOperation("abc123", "DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.FindAll("[data-operation='abc123'] .ms-operation-cancel").Should().BeEmpty();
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

        // Marten's own removal by name is the call the studio's Remove runs (1.2-PROJ), so it is not under the advisor's heading, which
        // says the studio never runs what is under it: that heading is over the equivalent statement alone. Remove is the only
        // button here and is off without CorrectProgression.
        page.Find(".ms-orphaned-progression-sql summary").TextContent.Should().Be("For your own migrations - the studio never runs this");
        page.FindAll(".ms-orphaned-progression-sql .ms-orphaned-progression-calls").Should().BeEmpty("the Remove button runs that call");
        page.Find(".ms-orphaned-progression-call p").TextContent.Should().Be(MartenStoreText.Instance.OrphanCallLead)
            .And.Contain("the call the Remove button runs");
        page.Find(".ms-orphaned-progression-calls").TextContent
            .Should().Be("""await ((IEventDatabase) database).DeleteProjectionProgressByShardNameAsync("RetiredProjection:All");""");
        page.Find(".ms-orphaned-progression-sql-statements").TextContent
            .Should().Be("""DELETE FROM "events"."mt_event_progression" WHERE "name" = 'RetiredProjection:All';""");
        section.QuerySelectorAll("button").Should().ContainSingle().Which.ClassList.Should().Contain("ms-orphan-remove");
        page.Find(".ms-orphan-remove").HasAttribute("disabled").Should().BeTrue("CorrectProgression is off");
        page.Find(".ms-orphan-remove").GetAttribute("title").Should().Contain("Capabilities.CorrectProgression");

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

        page.Find(".ms-error-alert").TextContent.Should().Contain("the database went away");
    }
}
