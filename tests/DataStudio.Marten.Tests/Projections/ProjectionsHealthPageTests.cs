using AngleSharp.Dom;
using DataStudio.Database.Services.Health;

using Bunit;
using JasperFx.Descriptors;

using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Components;
using DataStudio.Marten.Tests.Health;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

using Page = DataStudio.StoreKit.Components.Pages.Projections.Projections;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Tests.Projections;

/// <summary>
/// The projections screen's H2 half (F2): the D01/D02 banners from the advisor's cache, the Explain, the liveness
/// column, the per-row thresholds, the trend arrow and ETA, "already rebuilding" as a state, the rebuild estimate and
/// the drain wording - and, criterion 5, that the 5 s poll never asks for a sweep.
/// </summary>
/// <remarks>
/// Every click whose handler awaits anything is followed by a wait on the assertion (ProjectionsPageTests' rule).
/// </remarks>
public class ProjectionsHealthPageTests
{
    private const string ConfirmButton = ".ms-confirm-actions .ms-btn-danger";

    private static readonly DateTimeOffset MeasuredAt = new(2026, 10, 15, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A health service whose cache-only read answers what a test says and counts every call - so a test can prove the
    /// page read the cache and never asked for a report, which is what sweeps.
    /// </summary>
    private sealed class CachedHealth : IHealthService
    {
        public IReadOnlyList<HealthReportFinding> Cached { get; set; } = [];

        public int CachedReads { get; private set; }

        /// <summary>When set, the cache-only read waits for it: the answer that has not arrived yet.</summary>
        public TaskCompletionSource? Hold { get; set; }

        public int ReportRequests { get; private set; }

        public Task<HealthReport> GetReportAsync(StudioScope scope, HealthReportRequest request, CancellationToken cancellationToken = default)
        {
            ReportRequests++;
            return Task.FromResult(new HealthReport());
        }

        public Task<HealthGlance?> GlanceAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
            Task.FromResult<HealthGlance?>(null);

        public Task<HealthGlance?> CheckAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
            Task.FromResult<HealthGlance?>(null);

        public async Task<IReadOnlyList<HealthReportFinding>> CachedFindingsAsync(
            StudioScope scope,
            IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken = default)
        {
            CachedReads++;

            if (Hold is { } hold)
            {
                await hold.Task.Bounded();
            }

            return [.. Cached.Where(x => codes.Contains(x.Code))];
        }
    }

    private static HealthReportFinding Shown(string code, HealthSeverity severity, string title, string? subject = null) =>
        new(
            FakeHealthService.Finding(code, severity, title, HealthArea.Daemon, subject) with { MeasuredAt = MeasuredAt },
            [],
            "default|localhost.marten|" + code,
            "https://example.invalid/docs/health/daemon.md#" + code.ToLowerInvariant(),
            RemedyAvailable: true,
            HostRuns: null);

    /// <summary>
    /// A ready context with <paramref name="health" /> as its health service - registered before the container is first
    /// used, which bUnit requires - one projection unless <paramref name="data" /> says otherwise, and the advisor's history
    /// when a test hands one over.
    /// </summary>
    private static async Task<StudioComponentContext> ReadyAsync(
        CachedHealth health,
        Action<FakeProjectionDataService>? data = null,
        HealthHistory? history = null,
        bool dailySales = true)
    {
        StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.Services.AddSingleton<IHealthService>(health);

        if (history is not null)
        {
            context.Services.AddSingleton(history);
        }

        if (dailySales)
        {
            context.ProjectionData.WithProjection("DailySales", sequence: 900);
        }

        data?.Invoke(context.ProjectionData);

        await context.ReadyAsync();
        return context;
    }

    // ---- Criterion 5: the poll reads the cache, never a sweep -----------------------------------------------------

    [Fact]
    public async Task Every_poll_reads_the_advisors_cache_and_never_asks_for_a_report()
    {
        CachedHealth health = new();
        await using StudioComponentContext context = await ReadyAsync(health);

        IRenderedComponent<Page> page = context.Render<Page>();

        for (int i = 0; i < 3; i++)
        {
            int before = health.CachedReads;
            page.Find(".ms-projections-refresh").Click();
            page.WaitForAssertion(() => health.CachedReads.Should().BeGreaterThan(before));
        }

        health.ReportRequests.Should().Be(0, "a report is what sweeps, and the projections poll never asks for one");
        context.ProjectionData.Explains.Should().Be(0, "Explain is asked only when somebody presses it");
    }

    /// <summary>
    /// The backstop for criterion 5 that does not depend on a fake: the screen's own code and the projections service never
    /// name the calls that sweep or read the lock table, and neither does the banner slot that reads D01 and D02 for it
    /// (the page hosts it; since the kit's seams it is the slot, not the page, that reads), which does name the cache-only read (so the scan is reading the right files, and would notice the read being
    /// renamed away - the page's own D08 read does not stand in for it).
    /// </summary>
    [Fact]
    public void The_projections_screen_and_service_never_name_a_sweep_or_a_lock_table_read()
    {
        string page = File.ReadAllText(Conventions.RepositoryRoot.Combine("src/DataStudio.JasperFx/Components/Pages/Projections/Projections.razor"));
        string banner = File.ReadAllText(Conventions.RepositoryRoot.Combine("src/DataStudio.Marten/Components/Slots/HealthBanner.razor"));
        string[] service = [.. Directory.GetFiles(Conventions.RepositoryRoot.Combine("src/DataStudio.Marten/Services/Projections"), "*.cs").Select(File.ReadAllText)];

        foreach (string source in (string[]) [page, banner, .. service])
        {
            source.Should().NotContain("GetReportAsync").And.NotContain("HealthSweepCache").And.NotContain("HealthSweeper.SweepAsync")
                .And.NotContain("HealthDaemonQueries.DaemonLocks");
        }

        banner.Should().Contain("CachedFindingsAsync", "the banners are read from the advisor's cache");
        banner.Should().NotContain("Sweep", "the slot never starts a sweep on the poll");
    }

    // ---- The banners --------------------------------------------------------------------------------------------

    [Fact]
    public async Task D01_and_D02_from_the_cache_are_banners_and_D02_stands_the_old_banner_down()
    {
        CachedHealth health = new()
        {
            Cached =
            [
                Shown("D01", HealthSeverity.Warning, "The high-water mark has been held behind a gap for 2 min"),
                Shown("D02", HealthSeverity.Critical, "Async projections are 1,000 events behind and nothing appears to be running the daemon"),
                Shown("T03", HealthSeverity.Critical, "Not this screen's"),
            ],
        };

        // Nothing has ever advanced and no daemon is here: the shape that raises the old banner on its own.
        await using StudioComponentContext context = await ReadyAsync(
            health,
            static data => data.WithNoDaemonHere().WithProjection("ShipmentTracker", sequence: 0, hasProgressRow: false),
            dailySales: false);

        IRenderedComponent<Page> page = context.Render<Page>();

        page.WaitForElement(".ms-health-banner-d01").TextContent.Should().Contain("held behind a gap");
        page.Find(".ms-health-banner-d02").GetAttribute("role").Should().Be("alert", "a Critical banner is an alert");
        page.Find(".ms-health-banner-d01").GetAttribute("role").Should().Be("status");
        page.FindAll(".ms-health-banner").Should().HaveCount(2, "only D01 and D02 are this screen's");
        page.FindAll(".ms-no-daemon-banner").Should().BeEmpty("D02 says it, better, and once is enough");
        page.Find(".ms-health-banner-d01 .ms-health-banner-link").GetAttribute("href").Should().Contain("postgres/health");
    }

    /// <summary>No recent sweep: nothing is drawn, and nothing claims the store is healthy either.</summary>
    [Fact]
    public async Task With_nothing_in_the_cache_there_is_no_banner_and_no_claim_of_health()
    {
        await using StudioComponentContext context = await ReadyAsync(new CachedHealth());

        IRenderedComponent<Page> page = context.Render<Page>();

        page.FindAll(".ms-health-banner").Should().BeEmpty();
        page.Markup.Should().NotContain("healthy");
    }

    /// <summary>
    /// REVIEW-3C finding 1: the page's own no-daemon alert stands down for D02, so it waits for the banner slot's first answer - drawn before it, it would flash in and out
    /// and a screen reader would announce it, and then D02, as two alerts.
    /// </summary>
    [Fact]
    public async Task The_own_no_daemon_alert_is_held_back_until_the_banner_slot_has_answered()
    {
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CachedHealth health = new() { Hold = hold };
        await using StudioComponentContext context = await ReadyAsync(
            health,
            static data => data.WithNoDaemonHere().WithProjection("ShipmentTracker", sequence: 0, hasProgressRow: false),
            dailySales: false);

        IRenderedComponent<Page> page = context.Render<Page>();

        page.FindAll(".ms-no-daemon-banner").Should().BeEmpty("the advisor's answer, which may be D02, has not arrived");

        hold.SetResult();

        page.WaitForAssertion(() => page.FindAll(".ms-no-daemon-banner").Should().ContainSingle("the advisor said nothing of D02, so the page says it itself"));
    }

    /// <summary>The same wait, with D02 in the answer: the alert never shows at all.</summary>
    [Fact]
    public async Task The_own_no_daemon_alert_never_shows_when_the_answer_is_D02()
    {
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CachedHealth health = new()
        {
            Hold = hold,
            Cached = [Shown("D02", HealthSeverity.Critical, "Nothing appears to be running the daemon")],
        };
        await using StudioComponentContext context = await ReadyAsync(
            health,
            static data => data.WithNoDaemonHere().WithProjection("ShipmentTracker", sequence: 0, hasProgressRow: false),
            dailySales: false);

        IRenderedComponent<Page> page = context.Render<Page>();

        hold.SetResult();

        page.WaitForElement(".ms-health-banner-d02");
        page.FindAll(".ms-no-daemon-banner").Should().BeEmpty();
    }

    /// <summary>
    /// REVIEW-3E finding 2: a poll can render the new scope, and the banner slot answer for it, before the page's own scope-change handler runs (the handlers are awaited one after another). The answer
    /// is kept with its scope, so the page's own no-daemon alert is not left held back for the new scope.
    /// </summary>
    [Fact]
    public async Task An_answer_that_arrives_before_the_page_hears_of_the_scope_change_still_settles_the_new_scope()
    {
        CachedHealth health = new();
        await using StudioComponentContext context = new StudioComponentContext().WithAllCapabilities();
        context.Services.AddSingleton<IHealthService>(health);
        context.ProjectionData.WithNoDaemonHere().WithProjection("ShipmentTracker", sequence: 0, hasProgressRow: false);
        await context.ReadyAsync();
        context.Catalog.WithStore("default", "Default", DatabaseCardinality.StaticMultiple, "localhost.marten", "db-b");
        await context.State.RefreshAsync(Xunit.TestContext.Current.CancellationToken);

        // The first handler of the scope change, which holds the page's own behind it.
        TaskCompletionSource open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool armed = false;
        context.State.ScopeChanged += () => armed ? open.Task : Task.CompletedTask;

        IRenderedComponent<Page> page = context.Render<Page>();
        page.WaitForAssertion(() => page.FindAll(".ms-no-daemon-banner").Should().ContainSingle("the premise: the first scope settled"));

        armed = true;
        Task move = page.InvokeAsync(() => context.State.SetScopeAsync("default", "db-b", null, Xunit.TestContext.Current.CancellationToken));
        context.State.ActiveScope!.DatabaseId.Should().Be("db-b", "the premise: the scope moved while the page's handler waits");

        int before = health.CachedReads;
        page.Find(".ms-projections-refresh").Click();
        page.WaitForAssertion(() => health.CachedReads.Should().BeGreaterThan(before));

        open.SetResult();
        await move.Bounded();

        page.WaitForAssertion(() => page.FindAll(".ms-no-daemon-banner").Should().ContainSingle("the answer for the new scope was kept, not reset behind it"));
    }

    [Fact]
    public async Task Explain_asks_once_on_the_click_and_withholds_the_sessions_without_the_activity_gate()
    {
        CachedHealth health = new() { Cached = [Shown("D01", HealthSeverity.Critical, "The high-water mark has been held behind a gap for 12 min")] };
        await using StudioComponentContext context = await ReadyAsync(health, static data => data.Explanation = new HighWaterExplanation
        {
            IsPinned = true,
            Mark = 100,
            OpenTransactions = 1,
            DetailsShown = false,
            DetailsWithheldReason = "Naming sessions needs MartenOptions.Capabilities.ViewDatabaseActivity.",
        });

        IRenderedComponent<Page> page = context.Render<Page>();
        page.WaitForElement(".ms-high-water-explain").Click();

        page.WaitForElement(".ms-high-water-explanation-summary").TextContent.Should().Contain("1 transaction open since before the pin");
        context.ProjectionData.Explains.Should().Be(1);
        page.FindAll(".ms-high-water-sessions").Should().BeEmpty("the sessions are withheld");
        page.Find(".ms-high-water-withheld").TextContent.Should().Contain("ViewDatabaseActivity");
    }

    [Fact]
    public async Task Explain_names_the_sessions_through_the_activity_gate_in_a_scroll_region()
    {
        CachedHealth health = new() { Cached = [Shown("D01", HealthSeverity.Critical, "pinned")] };
        await using StudioComponentContext context = await ReadyAsync(health, static data => data.Explanation = new HighWaterExplanation
        {
            IsPinned = true,
            Mark = 100,
            OpenTransactions = 1,
            DetailsShown = true,
            Sessions = [new HighWaterSuspect(4242, "app", "billing-api", "10.0.0.5", MeasuredAt, "idle in transaction", MeasuredAt, null, "select 1", false, false, null)],
        });

        IRenderedComponent<Page> page = context.Render<Page>();
        page.WaitForElement(".ms-high-water-explain").Click();

        IElement sessions = page.WaitForElement(".ms-high-water-sessions");
        sessions.TextContent.Should().Contain("4242").And.Contain("billing-api");
        sessions.Closest("[role='region']").Should().NotBeNull("D25: every table sits in a labelled scroll region");
    }

    // ---- The table ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_liveness_column_says_how_long_ago_the_shard_last_progressed()
    {
        await using StudioComponentContext context = await ReadyAsync(new CachedHealth(), static data => data.WithLastProgress("DailySales:All", TimeSpan.FromSeconds(12)));

        IRenderedComponent<Page> page = context.Render<Page>();

        page.Find("[data-shard='DailySales:All'] .ms-shard-last-advanced").TextContent.Trim().Should().StartWith("12 s ago");
    }

    [Fact]
    public async Task A_rows_own_threshold_colours_the_lag_and_says_so()
    {
        await using StudioComponentContext context = await ReadyAsync(new CachedHealth(), static data => data.WithThresholds("DailySales:All", 50, 90));

        IRenderedComponent<Page> page = context.Render<Page>();

        IElement lag = page.Find("[data-shard='DailySales:All'] .ms-shard-lag");
        lag.ClassList.Should().Contain("ms-lag-critical", "a lag of 100 is past this shard's own 90");
        lag.GetAttribute("title").Should().Contain("this shard's own thresholds");
    }

    [Fact]
    public async Task With_the_advisors_samples_the_lag_carries_a_trend_arrow_and_its_eta()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        HealthHistoryView history = new([Sample(now - TimeSpan.FromMinutes(2), position: 400, highest: 1_000), Sample(now, position: 900, highest: 1_000)]);

        await using StudioComponentContext context = await ReadyAsync(new CachedHealth(), data =>
            data.Trends["DailySales:All"] = ProjectionTrend.For(history, "DailySales:All"));

        IRenderedComponent<Page> page = context.Render<Page>();

        page.Find("[data-shard='DailySales:All'] .ms-shard-trend").ClassList.Should().Contain("ms-shard-trend-draining");
        page.Find("[data-shard='DailySales:All'] .ms-shard-eta").TextContent.Should().StartWith("~");
    }

    /// <summary>
    /// The H2 review's follow-up for the arrow: a trend withheld (a pause, a rebuild, a shard or mark that did not move)
    /// draws no arrow, and the lag's hover says why instead.
    /// </summary>
    [Fact]
    public async Task A_withheld_trend_draws_no_arrow_and_says_why()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        HealthHistoryView history = new([Sample(now - TimeSpan.FromMinutes(2), position: 400, highest: 1_000), Sample(now, position: 400, highest: 5_000)]);
        ShardTrend growing = ProjectionTrend.For(history, "DailySales:All");

        await using StudioComponentContext context = await ReadyAsync(new CachedHealth(), data =>
            data.Trends["DailySales:All"] = ProjectionTrend.Judged(MartenStoreText.Instance, growing, rebuilding: false, agentStatusHere: "Stopped"));

        IRenderedComponent<Page> page = context.Render<Page>();

        page.FindAll("[data-shard='DailySales:All'] .ms-shard-trend").Should().BeEmpty();
        page.Find("[data-shard='DailySales:All'] .ms-shard-lag").GetAttribute("title").Should().Contain("Not judged: its agent here is Stopped");
    }

    /// <summary>The same rule is the service's, judged where the daemon's state is: an agent that is not running withholds a growing lag.</summary>
    [Fact]
    public void The_judgement_withholds_growth_for_each_explained_state_and_keeps_a_real_one()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        ShardTrend growing = ProjectionTrend.For(
            new HealthHistoryView(
            [
                Sample(now - TimeSpan.FromMinutes(4), position: 300, highest: 500, mark: 500),
                Sample(now - TimeSpan.FromMinutes(2), position: 400, highest: 1_000, mark: 1_000),
                Sample(now, position: 600, highest: 5_000, mark: 5_000),
            ]),
            "DailySales:All");

        growing.Direction.Should().Be(LagDirection.Growing);
        ProjectionTrend.Judged(MartenStoreText.Instance, growing, false, "Running").WithheldBecause.Should().BeNull("it moved, the mark moved, nothing explains it");
        ProjectionTrend.Judged(MartenStoreText.Instance, growing, true, null).WithheldBecause.Should().Contain("rebuilt");
        ProjectionTrend.Judged(MartenStoreText.Instance, growing, false, "Stopped").WithheldBecause.Should().Contain("Stopped (D05)");
        ProjectionTrend.Judged(MartenStoreText.Instance, growing, false, "Stopped").Arrow.Should().BeEmpty();
    }

    [Fact]
    public async Task Without_samples_there_is_no_arrow()
    {
        await using StudioComponentContext context = await ReadyAsync(new CachedHealth());

        context.Render<Page>().FindAll(".ms-shard-trend").Should().BeEmpty();
    }

    // ---- Rebuilds -----------------------------------------------------------------------------------------------

    /// <summary>"Already rebuilding" is a state the daemon reports: a badge on the projection and on its shards.</summary>
    [Fact]
    public async Task A_rebuild_the_daemon_runs_is_a_state_on_the_row()
    {
        await using StudioComponentContext context = await ReadyAsync(new CachedHealth(), static data => data.WithRebuildingHere("DailySales"));

        IRenderedComponent<Page> page = context.Render<Page>();

        page.Find("[data-projection='DailySales'] .ms-projection-rebuilding").TextContent.Should().Be("rebuilding");
        page.Find("[data-shard='DailySales:All'] .ms-shard-rebuilding").GetAttribute("title").Should().Be("on this daemon");
        page.FindAll(".ms-menu-item, .ms-shard-start, .ms-shard-stop").Should().BeEmpty("the page offers no control");
    }

    private static HealthSample Sample(DateTimeOffset at, double position, double highest, double? mark = null) => new(
        at,
        new Dictionary<string, double>
        {
            [DaemonSeries.ShardPosition("DailySales:All")] = position,
            [DaemonSeries.HighestSequence] = highest,
            [DaemonSeries.HighWaterMark] = mark ?? highest,
        });
}
