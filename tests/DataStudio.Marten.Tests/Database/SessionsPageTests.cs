using AngleSharp.Dom;
using Bunit;

using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Components.Pages.Database;
using DataStudio.Marten.Services;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Database;
using DataStudio.Marten.Tests.Components;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataStudio.Marten.Tests.Database;

/// <summary>
/// Database › Sessions in bUnit, over a fake service (acceptance 3, the page's half): counts for everybody the
/// store policy passes, details only behind the open gate and never asked for otherwise, the disabled state
/// naming the option, no cancel or terminate button, nothing read in a prerender, and the pool lease given back
/// with the page.
/// </summary>
public class SessionsPageTests
{
    /// <summary>A context with the fake service and an observer of a meter of this test's own.</summary>
    private sealed class Fixture : IAsyncDisposable
    {
        public required StudioComponentContext Context { get; init; }

        public required FakeSessionActivityService Sessions { get; init; }

        public required SessionPoolObserver Pools { get; init; }

        public async ValueTask DisposeAsync()
        {
            // A read a test held and the page never cancelled ends here, so a failing test leaves nothing waiting behind it.
            Sessions.ReleaseHeld();
            await Context.DisposeAsync();
            Pools.Dispose();
        }
    }

    private static async Task<Fixture> ReadyAsync(SessionDetailsAccess access, CapturingLoggerProvider? logs = null)
    {
        FakeSessionActivityService sessions = new() { Summary = FakeSessionActivityService.SummaryWith(access) };
        SessionPoolObserver pools = new("DataStudio.Marten.Tests.SessionsPage." + Guid.NewGuid().ToString("N"));

        StudioComponentContext context = new(services =>
        {
            services.AddSingleton<ISessionActivityService>(sessions);
            services.AddSingleton(pools);

            if (logs is not null)
            {
                services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
            }
        });

        await context.ReadyAsync();
        return new Fixture { Context = context, Sessions = sessions, Pools = pools };
    }

    private static readonly SessionDetailsAccess Closed =
        new(false, false, null, DatabaseRefusal.CapabilityOff, DataStudio.Marten.Services.MartenText.Instance.SessionsCapabilityDenial);

    private static readonly SessionDetailsAccess Open = new(true, false, true, DatabaseRefusal.None, null);

    [Fact]
    public async Task Nothing_is_read_while_prerendered_and_the_circuit_reads_once()
    {
        await using Fixture fixture = await ReadyAsync(Open);
        StudioComponentContext context = fixture.Context;
        FakeSessionActivityService sessions = fixture.Sessions;
        SessionPoolObserver pools = fixture.Pools;

        string html = await DatabasePagePrerenderTests.StaticAsync<Sessions>(context);

        html.Should().Contain("ms-loading-spinner");
        sessions.SummaryRequests.Should().BeEmpty("a static render reads - and audits - nothing");
        sessions.DetailsRequests.Should().BeEmpty();
        pools.IsListening.Should().BeFalse("a prerender takes no lease on the pool observer");

        var page = context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());

        sessions.SummaryRequests.Should().ContainSingle();
        sessions.DetailsRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task Without_the_capability_the_page_shows_counts_names_the_option_and_never_asks_for_details()
    {
        await using Fixture fixture = await ReadyAsync(Closed);
        StudioComponentContext context = fixture.Context;
        FakeSessionActivityService sessions = fixture.Sessions;

        var page = context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());

        page.Find(".ms-capability-disabled").TextContent.Should().Contain("MartenOptions.Capabilities.ViewDatabaseActivity");
        sessions.DetailsRequests.Should().BeEmpty("a page whose gate is closed refuses - and audits - nothing");

        page.TextOfAll(".ms-sessions-table thead th").Should().NotContain("pid").And.NotContain("Statement");
        page.Markup.Should().NotContain("4242").And.NotContain("app_user").And.NotContain("billing-api").And.NotContain("10.1.2.3")
            .And.NotContain("gid-orphan").And.NotContain("legacy.employees");
        page.Markup.Should().Contain("idle in transaction").And.Contain("12 min");
    }

    /// <summary>Issue #8 G9: the database's row and the budget to everybody the summary admits; the applications by name only past the gate.</summary>
    [Fact]
    public async Task Connections_by_application_show_the_database_row_to_all_and_the_names_only_through_the_gate()
    {
        await using (Fixture closed = await ReadyAsync(Closed))
        {
            var page = closed.Context.Render<Sessions>();
            page.WaitForAssertion(() => page.FindAll(".ms-sessions-apps-table").Should().ContainSingle());

            page.FindAll(".ms-sessions-apps-table tbody tr").Should().ContainSingle()
                .Which.TextContent.Should().Contain("This database").And.Contain("12 min");
            page.Find(".ms-sessions-budget").TextContent.Should().Contain("7 client sessions").And.Contain("100");
            page.Find(".ms-sessions-apps-note").TextContent.Should().Contain("1 application connected");
            page.Find(".ms-sessions-apps").TextContent.Should().Contain("State not visible").And.Contain("pg_read_all_stats");
            page.Markup.Should().NotContain("billing-api");
        }

        await using Fixture open = await ReadyAsync(Open);
        open.Sessions.Details = FakeSessionActivityService.DetailsFor();

        var named = open.Context.Render<Sessions>();
        named.WaitForAssertion(() => named.FindAll(".ms-sessions-apps-table tbody tr").Should().HaveCount(2));

        NumberHeadings.ShouldStandOverTheNumbers(
            named.Find(".ms-sessions-apps-table"), "Sessions", "Active", "Idle", "Idle in transaction", "Waiting on a lock", "State not visible");
        named.FindAll(".ms-sessions-apps-table tbody tr")[0].TextContent.Should().Contain("billing-api");
        named.FindAll(".ms-sessions-apps-note").Should().BeEmpty();
    }

    [Fact]
    public async Task Through_the_gate_the_page_names_the_sessions_and_shows_their_statements()
    {
        await using Fixture fixture = await ReadyAsync(Open);
        StudioComponentContext context = fixture.Context;
        FakeSessionActivityService sessions = fixture.Sessions;
        sessions.Details = FakeSessionActivityService.DetailsFor();

        var page = context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-sessions-statement code").Should().NotBeEmpty());

        page.TextOfAll(".ms-sessions-table thead th").Should().Contain("pid").And.Contain("Statement");
        page.Markup.Should().Contain("4242").And.Contain("billing-api").And.Contain("gid-orphan");
        IElement statement = page.Find(".ms-sessions-statement code");
        statement.TextContent.Should().Contain("‹withheld›.employees");
        statement.GetAttribute("tabindex").Should().Be("0", "a long statement scrolls in its cell, which a keyboard must reach");
        statement.GetAttribute("role").Should().Be("group");
        statement.GetAttribute("aria-label").Should().Be("Statement of pid 4242");
        page.FindAll(".ms-capability-disabled").Should().BeEmpty();
    }

    /// <summary>1.0-PG18: a backend's reads, writes and cache hits are three columns from 18 - and absent, not dashes, below it.</summary>
    [Fact]
    public async Task The_per_backend_io_columns_are_drawn_from_18_and_absent_below_it()
    {
        await using Fixture older = await ReadyAsync(Open);
        older.Sessions.Details = FakeSessionActivityService.DetailsFor();

        var below = older.Context.Render<Sessions>();
        below.WaitForAssertion(() => below.FindAll(".ms-sessions-statement code").Should().NotBeEmpty());
        below.TextOfAll(".ms-sessions-table thead th").Should().NotContain("Reads").And.NotContain("Writes").And.NotContain("Cache hits");
        below.FindAll(".ms-sessions-io").Should().BeEmpty();

        await using Fixture from18 = await ReadyAsync(Open);
        SessionActivityDetails details = FakeSessionActivityService.DetailsFor();
        from18.Sessions.Details = details with
        {
            BackendIoRead = true,
            Sessions =
            [
                details.Sessions[0] with { BackendIo = new SessionBackendIo(1_204, 9_863_168, 12.5, 3, 24_576, 0, 88_000, 4, 2) },
                details.Sessions[0] with { ProcessId = 4243, BackendIo = null },
            ],
        };

        var page = from18.Context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll("td.ms-sessions-io").Should().HaveCount(6));

        page.TextOfAll(".ms-sessions-table thead th").Should().Contain("Reads").And.Contain("Writes").And.Contain("Cache hits");
        NumberHeadings.ShouldStandOverTheNumbers(page.Find("table.ms-sessions-table"), "Reads", "Writes", "Cache hits");

        string[] cells = [.. page.FindAll("td.ms-sessions-io").Select(static x => x.TextContent.Trim())];
        cells[0].Should().StartWith("1,204 · ").And.Contain("MiB");
        cells[1].Should().StartWith("3 · ");
        cells[2].Should().Be("88,000");
        cells[3..].Should().OnlyContain(static x => x == "–", "a session the server told nothing about shows a dash, in its own row");
    }

    [Fact]
    public async Task A_write_policy_refusal_says_which_policy_and_asks_for_nothing_more()
    {
        await using Fixture fixture = await ReadyAsync(
            new SessionDetailsAccess(true, false, false, DatabaseRefusal.WritePolicy, DataStudio.Marten.Services.MartenText.Instance.SessionsWritePolicyDenial));
        StudioComponentContext context = fixture.Context;
        FakeSessionActivityService sessions = fixture.Sessions;

        var page = context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-sessions-gate").Should().NotBeEmpty());

        page.Markup.Should().Contain("WriteAuthorizationPolicy");
        sessions.DetailsRequests.Should().BeEmpty();
    }

    [Fact]
    public async Task There_is_no_button_that_ends_a_session()
    {
        await using Fixture fixture = await ReadyAsync(Open);
        StudioComponentContext context = fixture.Context;
        FakeSessionActivityService sessions = fixture.Sessions;
        sessions.Details = FakeSessionActivityService.DetailsFor();

        var page = context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-sessions-statement code").Should().NotBeEmpty());

        page.TextOfAll("button").Should().Equal(["Refresh", "About this page"], "the studio never cancels or terminates another session (plan §9): the header's two buttons are all there is");
        page.Markup.Should().NotContainEquivalentOf("pg_cancel_backend").And.NotContainEquivalentOf("pg_terminate_backend");
    }

    [Fact]
    public async Task The_page_holds_a_lease_on_the_pool_observer_while_it_is_open_and_gives_it_back()
    {
        await using Fixture fixture = await ReadyAsync(Closed);
        StudioComponentContext context = fixture.Context;
        SessionPoolObserver pools = fixture.Pools;

        var page = context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());

        pools.IsListening.Should().BeTrue("the page shows this process's own pool while it is open");

        await context.DisposeComponentsAsync();

        pools.IsListening.Should().BeFalse("the last lease takes the listener with it");
    }

    /// <summary>
    /// FLK2, made certain rather than left to the scheduler: the page is closed while the renderer's dispatcher still has
    /// work running - which the page's own polling loop and bUnit's <c>WaitForAssertion</c> both leave behind them - and
    /// the lease still goes back. bUnit 2.11.3's <c>DisposeComponentsAsync</c>, called from outside the dispatcher at
    /// that moment, disposed nothing and completed successfully (bUnit-dev/bUnit#1939);
    /// bUnit 2.12.5 fixed that, so the test now holds bUnit's own disposal to it.
    /// </summary>
    [Fact]
    public async Task The_lease_goes_back_even_when_the_renderer_is_busy_as_the_page_closes()
    {
        await using Fixture fixture = await ReadyAsync(Closed);
        StudioComponentContext context = fixture.Context;
        SessionPoolObserver pools = fixture.Pools;
        CancellationToken cancel = Xunit.TestContext.Current.CancellationToken;

        var page = context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());
        pools.IsListening.Should().BeTrue();

        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        Task busy = Task.Run(
            () => context.Renderer.Dispatcher.InvokeAsync(() =>
            {
                entered.Set();
                release.Wait(cancel);
            }),
            cancel);

        try
        {
            entered.Wait(TimeSpan.FromSeconds(10), cancel).Should().BeTrue("the renderer's dispatcher is held for the length of the call");

            Task disposing = context.DisposeComponentsAsync();
            release.Set();
            await disposing.WaitAsync(TimeSpan.FromSeconds(10), cancel);
        }
        finally
        {
            release.Set();
            await busy;
        }

        pools.IsListening.Should().BeFalse("the page was disposed, lease and all, though the renderer was busy when it was asked");
    }

    /// <summary>
    /// A poll still reading when the page closes is cancelled with the loop, and the lease goes back without waiting for
    /// it. The page disposes its loop - and waits for it - before it cancels its own token, so a poll that read under the
    /// page's token alone held the lease, and the pool listener with it, until the read finished by itself; this read
    /// never does. Closing the tab puts nothing in the log either.
    /// </summary>
    [Fact]
    public async Task A_poll_still_reading_when_the_page_closes_is_cancelled_and_the_lease_goes_back_without_waiting_for_it()
    {
        CapturingLoggerProvider logs = new();
        await using Fixture fixture = await ReadyAsync(Closed, logs);
        StudioComponentContext context = fixture.Context;
        SessionPoolObserver pools = fixture.Pools;
        CancellationToken cancel = Xunit.TestContext.Current.CancellationToken;

        context.ShellOptions.RefreshInterval = TimeSpan.FromMilliseconds(20);
        context.Options.HealthInterval = TimeSpan.FromMilliseconds(20);

        var page = context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());

        CancellationToken read = await fixture.Sessions.HoldNextSummaryAsync().WaitAsync(TimeSpan.FromSeconds(10), cancel);
        read.IsCancellationRequested.Should().BeFalse("the poll is still reading");
        pools.IsListening.Should().BeTrue();

        await context.DisposeComponentsAsync().WaitAsync(TimeSpan.FromSeconds(10), cancel);

        read.IsCancellationRequested.Should().BeTrue("closing the page cancels the read its poll was waiting for");
        pools.IsListening.Should().BeFalse("the lease goes back with the page, not when an abandoned read gets round to finishing");
        logs.Entries.Where(static x => x.Level >= LogLevel.Warning).Should().BeEmpty("a poll the page's own closing cancelled is not a failure");
        logs.Entries.Select(static x => x.Message).Should().NotContain(static x => x.Contains("live update failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refusal_of_the_summary_is_said_in_its_own_words()
    {
        await using Fixture fixture = await ReadyAsync(Closed);
        StudioComponentContext context = fixture.Context;
        FakeSessionActivityService sessions = fixture.Sessions;
        sessions.Summary = SessionActivitySummary.Refused(DatabaseRefusal.StorePolicy, DataStudio.Marten.Services.MartenText.Instance.SessionsStorePolicyDenial);

        var page = context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-sessions-refusal").Should().ContainSingle());

        page.Find(".ms-sessions-refusal").TextContent.Should().Contain("no tenant selected");
        page.FindAll(".ms-fact-line").Should().BeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------------------
    // UX3-PG-MONITORS-A: the page's anatomy (D55)
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_shells_header_leads_the_page_the_lead_is_its_About_and_the_sessions_come_first()
    {
        await using Fixture fixture = await ReadyAsync(Open);
        fixture.Sessions.Details = FakeSessionActivityService.DetailsFor();

        var page = fixture.Context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-sessions-statement code").Should().NotBeEmpty());

        page.FindAll(".ms-page-head").Should().ContainSingle();
        page.Find(".ms-page-head .ms-page-title").TextContent.Should().Be("Sessions");

        var about = page.Find(".ms-about");
        about.HasAttribute("hidden").Should().BeTrue("the About is closed until it is asked for");
        System.Text.RegularExpressions.Regex.Replace(about.TextContent, @"\s+", " ", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5)).Should()
            .Contain("Who is connected to this database right now, what they are waiting for and what is locked - read when this page opens")
            .And.Contain("there is no cancel and no terminate here.");
        page.Find("button.ms-about-toggle").GetAttribute("data-ms-toggle").Should().Be("about:postgres/sessions");
        page.FindAll(".ms-sessions-lead").Should().ContainSingle().Which.Closest(".ms-about").Should().NotBeNull("the lead lives only in the About");

        var main = page.FindAll("[data-ms-main]").Should().ContainSingle().Subject;
        main.QuerySelector("table.ms-sessions-table thead")!.TextContent.Should().Contain("pid");
        main.QuerySelector("#ms-sessions-list").Should().NotBeNull("the sessions are the main content");

        string markup = page.Markup;
        markup.IndexOf("id=\"ms-sessions-list\"", StringComparison.Ordinal).Should()
            .BeLessThan(markup.IndexOf("id=\"ms-sessions-locks\"", StringComparison.Ordinal)).And
            .BeLessThan(markup.IndexOf("id=\"ms-sessions-apps\"", StringComparison.Ordinal), "the by-application counts follow the sessions");
        markup.IndexOf("class=\"ms-tabs", StringComparison.Ordinal).Should().BeLessThan(markup.IndexOf("id=\"ms-sessions-list\"", StringComparison.Ordinal), "the tabs sit under the status line");
    }

    [Fact]
    public async Task What_needs_attention_is_a_tile_that_links_to_its_rows_and_the_rest_is_one_fact_line()
    {
        await using Fixture fixture = await ReadyAsync(Closed);

        var page = fixture.Context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());

        var tiles = page.FindAll(".ms-stat-tile");
        tiles.Should().HaveCount(2, "one session waits for a lock and one prepared transaction waits");
        tiles[0].TextContent.Should().Contain("session waiting for a lock").And.NotContain("sessions waiting", "one session waits: the label is singular");
        tiles[0].GetAttribute("href").Should().Contain("view=blocking");
        tiles[1].TextContent.Should().Contain("prepared transaction waiting, oldest 30 min", "one waits: singular, and the state is in words");
        tiles[1].GetAttribute("href").Should().EndWith("#ms-sessions-prepared");
        tiles.Should().OnlyContain(static x => x.ClassList.Contains("ms-stat-tile-warning"), "something is wrong, and each label says what");

        string line = page.Find(".ms-fact-line").TextContent;
        line.Should().Contain("2 sessions").And.Contain("1 idle in transaction").And.Contain("1 active").And.Contain("longest transaction 12 min").And.Contain("3 of 100 in use");
        page.FindAll("dl.ms-sessions-stats").Should().BeEmpty("the stat cards are the fact line now");

        fixture.Sessions.Summary = FakeSessionActivityService.SummaryWith(Closed) with { Waiting = 0, PreparedCount = 0, OldestPrepared = null };
        var quiet = fixture.Context.Render<Sessions>();
        quiet.WaitForAssertion(() => quiet.FindAll(".ms-fact-line").Should().ContainSingle());

        quiet.FindAll(".ms-stat-tile").Should().BeEmpty("a count that is zero is a fact, not a tile");
        quiet.Find(".ms-fact-line").TextContent.Should().Contain("0 waiting for a lock").And.Contain("0 prepared transactions");
    }

    [Fact]
    public async Task A_label_follows_its_count()
    {
        await using Fixture fixture = await ReadyAsync(Closed);
        fixture.Sessions.Summary = FakeSessionActivityService.SummaryWith(Closed) with { SessionCount = 1, Waiting = 2, PreparedCount = 3 };

        var page = fixture.Context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-stat-tile").Should().HaveCount(2));

        page.FindAll(".ms-stat-tile")[0].TextContent.Should().Contain("sessions waiting for a lock");
        page.FindAll(".ms-stat-tile")[1].TextContent.Should().Contain("prepared transactions waiting, oldest 30 min");
        page.Find(".ms-fact-line").TextContent.Should().Contain("1 session").And.NotContain("1 sessions");
    }

    [Fact]
    public async Task A_pool_that_is_not_a_count_says_why_in_a_hint_not_only_a_tooltip()
    {
        await using Fixture fixture = await ReadyAsync(Closed);
        fixture.Sessions.Summary = FakeSessionActivityService.SummaryWith(Closed) with { Pool = new SessionPoolSummary(true, null, null, null, true, Ambiguous: true) };

        var page = fixture.Context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-fact-line").Should().ContainSingle());

        var fact = page.FindAll(".ms-fact-line .ms-fact").Single(static x => x.TextContent.Contains("this process's pool", StringComparison.Ordinal));
        fact.QuerySelector(".ms-fact-value")!.TextContent.Should().Be("not told apart");
        fact.QuerySelector(".ms-hint-popover")!.TextContent.Should().Be("not told apart: more than one pool in this process uses this connection string");
        fact.HasAttribute("title").Should().BeFalse("the sentence is a hint's, which a keyboard and a touch screen reach");
    }

    [Fact]
    public async Task The_notices_that_change_how_to_read_the_page_stay_on_it_outside_any_fold()
    {
        await using Fixture fixture = await ReadyAsync(Closed);

        var page = fixture.Context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-capability-disabled").Should().ContainSingle());

        foreach (string selector in new[] { ".ms-capability-disabled", ".ms-sessions-gate", ".ms-sessions-apps-note", ".ms-sessions-measured" })
        {
            var notice = page.Find(selector);
            notice.TextContent.Trim().Should().NotBeEmpty(selector);
            notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull(selector + " is a notice: visible, never inside a fold or the About");
        }

        page.Find(".ms-capability-disabled").TextContent.Should().Contain("MartenOptions.Capabilities.ViewDatabaseActivity");
        page.Find(".ms-sessions-gate").TextContent.Should().Contain("never process ids, roles, client addresses, application names or statements");
        page.FindAll(".ms-sessions-caveat").Should().NotBeEmpty().And.OnlyContain(static x => x.Closest("details, [hidden], [popover], .ms-about") == null);
    }

    [Fact]
    public async Task The_blocking_tab_is_the_main_content_of_its_view()
    {
        await using Fixture fixture = await ReadyAsync(Open);
        fixture.Context.Navigate("studio/postgres/database/sessions?view=blocking");

        var page = fixture.Context.Render<Sessions>();
        page.WaitForAssertion(() => page.FindAll(".ms-blocking").Should().ContainSingle());

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector(".ms-blocking").Should().NotBeNull();
        page.FindAll(".ms-sessions-table thead th").Should().NotContain(static x => x.TextContent == "pid" && x.Closest("#ms-sessions-list") != null);
    }
}

/// <summary>Database › Sessions' service, as a test says it answers.</summary>
internal sealed class FakeSessionActivityService : ISessionActivityService
{
    private static readonly DateTimeOffset ReadAt = new(2026, 10, 15, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Every summary asked for.</summary>
    public List<StudioScope> SummaryRequests { get; } = [];

    /// <summary>Every details read asked for.</summary>
    public List<StudioScope> DetailsRequests { get; } = [];

    /// <summary>The summary it answers.</summary>
    public SessionActivitySummary Summary { get; set; } = SummaryWith(new(false, false, null, DatabaseRefusal.CapabilityOff, null));

    /// <summary>The details it answers.</summary>
    public SessionActivityDetails Details { get; set; } = DetailsFor();

    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<CancellationToken>? held;

    /// <summary>
    /// Makes the next summary read one that is still in flight: it waits until its token is cancelled, or until
    /// <see cref="ReleaseHeld" />, and never answers by itself. The task completes, with the token that read was given,
    /// once it has started.
    /// </summary>
    public Task<CancellationToken> HoldNextSummaryAsync()
    {
        TaskCompletionSource<CancellationToken> hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref held, hold);
        return hold.Task;
    }

    /// <summary>Lets a held read finish, for a test that is ending whatever the page did.</summary>
    public void ReleaseHeld() => released.TrySetResult();

    /// <inheritdoc />
    public async Task<SessionActivitySummary> GetSummaryAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        SummaryRequests.Add(scope);

        if (Interlocked.Exchange(ref held, null) is { } hold)
        {
            hold.TrySetResult(cancellationToken);
            await released.Task.WaitAsync(cancellationToken);
        }

        return Summary;
    }

    /// <inheritdoc />
    public Task<SessionActivityDetails> GetDetailsAsync(StudioScope scope, CancellationToken cancellationToken = default)
    {
        DetailsRequests.Add(scope);
        return Task.FromResult(Details);
    }

    /// <summary>Two sessions, two locks and a prepared transaction, counted, with <paramref name="access" /> as the gate.</summary>
    public static SessionActivitySummary SummaryWith(SessionDetailsAccess access) => new()
    {
        MeasuredAt = ReadAt,
        SessionCount = 2,
        ByState = [new("idle in transaction", 1), new("active", 1)],
        Sessions =
        [
            new SessionSummaryRow("idle in transaction", "Client", TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(11), TimeSpan.FromMinutes(11), 0, true),
            new SessionSummaryRow("active", "Lock", TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(40), 1, false),
        ],
        Waiting = 1,
        LongestTransaction = TimeSpan.FromMinutes(12),
        Locks =
        [
            new LockSummaryRow("another transaction to finish", "ShareLock", false, 1, TimeSpan.FromSeconds(40)),
            new LockSummaryRow("a relation Marten does not own", "RowExclusiveLock", true, 1, null),
        ],
        LockCount = 2,
        PreparedCount = 1,
        OldestPrepared = TimeSpan.FromMinutes(30),
        MaxPreparedTransactions = 10,
        Pool = new SessionPoolSummary(true, 3, 7, 100, true),
        Connections = new SessionApplicationCounts(null, 2, 1, 0, 1, 1, 0, TimeSpan.FromMinutes(12)),
        Budget = new SessionConnectionBudget(100, 3, 7, false),
        ApplicationCount = 1,
        Details = access,
        Statements = [new HealthStatement("select 1", [])],
    };

    /// <summary>The details behind the gate, a withheld schema already masked in a statement.</summary>
    public static SessionActivityDetails DetailsFor() => new()
    {
        MeasuredAt = ReadAt,
        Sessions =
        [
            new SessionDetailRow(4242, "app_user", "billing-api", "10.1.2.3", ReadAt.AddHours(-1), "idle in transaction", "Client", "ClientRead",
                TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(11), TimeSpan.FromMinutes(11), [],
                new SessionStatementText("update ‹withheld›.employees set salary = 1 where id = 7", null)),
        ],
        Locks = [new LockDetailRow(4242, "a relation Marten does not own", null, "RowExclusiveLock", true, null)],
        Prepared = [new PreparedDetailRow("gid-orphan", "tx_owner", ReadAt.AddMinutes(-30), TimeSpan.FromMinutes(30))],
        Applications = [new SessionApplicationCounts("billing-api", 2, 1, 0, 1, 1, 0, TimeSpan.FromMinutes(12))],
        ApplicationCount = 1,
    };
}
