using Bunit;

using DataStudio.StoreKit.Components.Pages;
using DataStudio.Marten.Services.Projections;
using DataStudio.Marten.Tests.Components;

using Page = DataStudio.StoreKit.Components.Pages.Projections.Projections;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// A store whose async projections an external system runs, as the projections screen and the Overview
/// draw it: "External", a sentence saying whose controls these are, and no controls - since 3.2.0 the
/// page has none for any store, and this one names who runs its projections instead.
/// </summary>
public class ExternallyManagedDaemonPageTests
{
    [Fact]
    public async Task The_card_says_External_and_explains_whose_controls_these_are()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithExternallyManagedDaemon().WithProjection("DailySales", sequence: 900);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-daemon-headline").TextContent.Trim().Should().StartWith("External");
        page.Find(".ms-daemon-status .ms-fact").TextContent.Trim().Should().Be("Hosting External", "the first fact of the status line");
        page.Find(".ms-daemon-card").ClassList.Should().Contain("ms-daemon-info", "it is a value, not an error");
        page.Find(".ms-daemon-mode").TextContent.Should().Contain("ExternallyManaged");
        page.Find(".ms-daemon-explanation").TextContent.Trim().Should().Be(DaemonAccessor.ExternallyManagedExplanation);

        // The progress is still the page: read from the database either way.
        page.Find("[data-shard='DailySales:All'] .ms-shard-lag").TextContent.Trim().Should().Be("100");
    }

    [Fact]
    public async Task No_daemon_control_is_offered()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithExternallyManagedDaemon().WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        foreach (string selector in ProjectionsPageTests.RemovedControls)
        {
            page.FindAll(selector).Should().BeEmpty($"'{selector}' is not on the page, and the daemon is the external system's");
        }
    }

    /// <summary>
    /// No capability is advertised for a control that is not on the page: since 3.2.0 there is none to advertise, and for a
    /// store whose daemon is somebody else's it would have been advice that does nothing.
    /// </summary>
    [Fact]
    public async Task No_capability_notice_is_shown_for_controls_that_are_not_offered()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithExternallyManagedDaemon().WithProjection("DailySales");
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.FindAll(".ms-capability-disabled").Should().BeEmpty();
        page.Markup.Should().NotContain("Pausing and resuming the projection daemon")
            .And.NotContain("Advancing the high water mark and correcting progression");
    }

    [Fact]
    public async Task Nothing_advanced_under_an_external_system_is_said_without_blaming_this_process()
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.WithExternallyManagedDaemon().WithProjection("DailySales", sequence: 0, hasProgressRow: false);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        string banner = page.Find(".ms-no-daemon-banner").TextContent;
        banner.Should().Contain("run by an external system");
        banner.Should().NotContain("no daemon is hosted in this process");
    }

    [Fact]
    public async Task The_Overview_daemon_tile_says_external_as_a_value_and_not_an_alarm()
    {
        await using var context = new StudioComponentContext();
        context.StoreInfo.WithStore();
        context.ProjectionData.WithExternallyManagedDaemon();
        await context.ReadyAsync();

        var page = context.Render<Overview>();

        page.FactValue("daemon").Should().Be("external");
        page.StatLinkLabels().Should().NotContain("Daemon", "externally managed is a value and not an alarm");
    }

    /// <summary>
    /// The not-hosted card, for a store with nothing to run, states that and nothing else.
    /// </summary>
    [Fact]
    public async Task A_store_with_no_async_projections_is_told_so_rather_than_how_to_host_a_daemon()
    {
        await using var context = new StudioComponentContext().WithAllCapabilities();
        context.ProjectionData.WithNoDaemonHere(DaemonAccessor.NoAsyncProjectionsExplanation);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.Find(".ms-daemon-headline").TextContent.Trim().Should().Be("Not hosted in this process");
        page.Find(".ms-daemon-explanation").TextContent.Trim()
            .Should().Be("This store has no asynchronous projections, so there is no daemon to host.");
    }
}
