using Bunit;

using DataStudio.Marten.Tests.Components;

using Page = DataStudio.StoreKit.Components.Pages.Projections.Projections;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// What the projections screen says from the DB-0-fix review: when nothing has advanced is worth an alert. (Its other
/// half, how far a progression correction reaches, went with the correction in 3.2.0.)
/// </summary>
public class ProjectionsPageReachAndBannerTests
{
    // ------------------------------------------------------------------------------------------------
    // Item 8: the amber banner on a store that has never appended an event
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// A store with no events yet has projections that have never advanced because there has been nothing
    /// to project. A <c>role="alert"</c> saying nothing appears to be running them - or that the external
    /// system "has not processed anything yet" - is an alarm about a fresh install.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_store_with_no_events_yet_raises_no_banner_whoever_runs_its_projections(bool externallyManaged)
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.HighWaterMark = 0;
        _ = externallyManaged ? context.ProjectionData.WithExternallyManagedDaemon() : context.ProjectionData.WithNoDaemonHere();
        context.ProjectionData.WithProjection("DailySales", sequence: 0, hasProgressRow: false);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.FindAll(".ms-no-daemon-banner").Should().BeEmpty("there has been nothing to advance over");
        page.FindAll("[role='alert']").Should().BeEmpty();
    }

    /// <summary>
    /// The anti-vacuity half: the same page, once there is an event to have advanced over, does raise it -
    /// so the test above is about the high-water mark and not about a banner that no longer renders.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_same_store_with_events_nothing_has_advanced_over_does_raise_it(bool externallyManaged)
    {
        await using var context = new StudioComponentContext();
        context.ProjectionData.HighWaterMark = 1;
        _ = externallyManaged ? context.ProjectionData.WithExternallyManagedDaemon() : context.ProjectionData.WithNoDaemonHere();
        context.ProjectionData.WithProjection("DailySales", sequence: 0, hasProgressRow: false);
        await context.ReadyAsync();

        var page = context.Render<Page>();

        page.FindAll(".ms-no-daemon-banner").Should().ContainSingle();
    }

    [Fact]
    public void NoDaemonAnywhere_needs_something_to_have_advanced_over()
    {
        var daemon = new DaemonStatus(DaemonHostingState.NotHostedInThisProcess, false, "Disabled", [], false, null, "none");
        ProjectionInfo projection = new("DailySales", JasperFx.Events.Projections.ProjectionLifecycle.Async, "Projection", 1, "DailySalesProjection", ["DailySales:All"]);

        new ProjectionsView([projection], [], daemon, HighWaterMark: 0, DateTimeOffset.UnixEpoch).NoDaemonAnywhere.Should().BeFalse();
        new ProjectionsView([projection], [], daemon, HighWaterMark: 1, DateTimeOffset.UnixEpoch).NoDaemonAnywhere.Should().BeTrue();
    }
}
