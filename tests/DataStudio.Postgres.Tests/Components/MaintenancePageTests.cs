using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Postgres.Components.Pages.Maintenance;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Maintenance;
using DataStudio.Postgres.Tests.Support;
using DataStudio.Marten.Tests.Support;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// The Maintenance page (W5-V1) over a stated view: what it draws for each table, what is running, the workers, the
/// forecast, the horizon - and the one thing it does, the bloat measure, through the service and nothing else.
/// </summary>
public class MaintenancePageTests
{
    private static readonly DateTimeOffset Measured = new(2026, 10, 26, 9, 0, 0, TimeSpan.Zero);

    private static AutovacuumUnit Unit(long counter, double trigger) => new()
    {
        Counter = counter,
        Trigger = trigger,
        Threshold = 50,
        ScaleFactor = 0.01,
        Tuples = 1_000_000,
        Last = Measured.AddDays(-3),
    };

    private static MaintenanceView View() => new()
    {
        MeasuredAt = Measured,
        TablesRead = true,
        ServerVersion = 180_006,
        Tables =
        [
            new MaintenanceTableView
            {
                Key = "public.orders",
                Schema = "public",
                Table = "orders",
                Description = "the table public.orders",
                Vacuum = Unit(40_000, 10_050),
                Analyze = Unit(100, 1_050),
                Overrides = ["autovacuum_vacuum_scale_factor=0.01"],
                Due = true,
                Behind = true,
                Measurable = true,
                TotalVacuumMilliseconds = 3_200,
            },
            new MaintenanceTableView
            {
                Key = "public.events",
                Schema = "public",
                Table = "events",
                Description = "the table public.events",
                Partitions = 12,
                Off = "switched off for 2 partitions",
            },
        ],
        TablesWithheld = 1,
        Running = new MaintenanceRunningView(
            true,
            [new MaintenanceRunningRow("vacuum", "public.orders", "scanning heap", 1_200, 10_000, 0, 2, "autovacuum, to prevent wraparound", TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(9))],
            2,
            "Not checked: this needs pg_read_all_stats (pg_monitor includes it) for role app. On a self-hosted server a superuser can grant it."),
        Workers = new MaintenanceWorkersView(3, 16, "3 of 3 autovacuum workers are busy", 60, true, true),
        Freeze = new MaintenanceFreezeView(
            new MaintenanceForecast("transaction ids", 150_000_000, 200_000_000, 2_144_483_647, TimeSpan.FromDays(3), null, "about 700,000 ids an hour, at the rate of the last 40 minutes"),
            new MaintenanceForecast("multixact ids", 10, 400_000_000, 2_144_483_647, null, null, null),
            [new MaintenanceFreezeTable("public.orders", 150_000_000)]),
        Horizon = new MaintenanceHorizonView(null, "Nothing holds the vacuum horizon back."),
    };

    private static async Task<(PostgresComponentContext Context, FakeMaintenanceService Service)> ContextAsync(MaintenanceView view)
    {
        FakeMaintenanceService service = new(view);
        PostgresComponentContext context = await new PostgresComponentContext(services => services.AddSingleton<IMaintenanceService>(service)).ReadyAsync();
        return (context, service);
    }

    /// <summary>D55: a loading line carries no marker, because the browser tests wait on the marker as the sign that the page has loaded; the settled page has exactly one.</summary>
    [Fact]
    public async Task While_the_sweep_runs_there_is_no_main_content_and_once_it_ends_there_is_one()
    {
        (PostgresComponentContext context, FakeMaintenanceService service) = await ContextAsync(View());
        await using PostgresComponentContext disposing = context;
        service.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var page = context.Render<Maintenance>();

        page.WaitForAssertion(() => page.FindAll(".ms-loading-spinner").Should().ContainSingle("the sweep is still running"));
        page.FindAll("[data-ms-main]").Should().BeEmpty("a loading line is not a main content");

        service.Gate.SetResult();
        page.WaitForAssertion(() => page.FindAll(".ms-maint-table tbody tr").Should().HaveCount(2));
        page.FindAll(".ms-loading-spinner").Should().BeEmpty();
        page.FindAll("[data-ms-main]").Should().ContainSingle();
    }

    /// <summary>
    /// A table that is due and not yet behind wears the information tone, one that is behind the warning tone and one with autovacuum off the danger tone: the tone is a class
    /// the page builds from the state, and the hook class (<c>ms-maint-badge-due</c>) has no rule.
    /// </summary>
    [Fact]
    public async Task A_due_table_is_in_the_information_tone_a_behind_one_in_the_warning_tone_and_one_with_autovacuum_off_in_the_danger_tone()
    {
        MaintenanceView view = View();
        MaintenanceTableView only = view.Tables[0] with { Key = "public.due", Table = "due", Behind = false, Due = true };
        (PostgresComponentContext context, _) = await ContextAsync(view with { Tables = [only, view.Tables[0], view.Tables[1]] });
        await using PostgresComponentContext disposing = context;

        var page = context.Render<Maintenance>();

        page.WaitForAssertion(() => page.FindAll(".ms-maint-table tbody tr").Should().HaveCount(3));
        var rows = page.FindAll(".ms-maint-table tbody tr");

        AngleSharp.Dom.IElement due = rows[0].QuerySelector(".ms-maint-badge-due")!;
        due.TextContent.Should().Be("due");
        ChipTones.Of(due).Should().Be("info");
        rows[0].QuerySelector(".ms-maint-badge-behind").Should().BeNull("a table that is only due is not behind");

        ChipTones.Of(rows[1].QuerySelector(".ms-maint-badge-behind")!).Should().Be("warning");
        rows[1].QuerySelector(".ms-maint-badge-due").Should().BeNull("behind is said instead of due");

        ChipTones.Of(rows[2].QuerySelector(".ms-maint-badge-off")!).Should().Be("danger");

        page.FindAll(".ms-maint-badge").Should().OnlyContain(static x => x.ClassList.Contains("ms-chip") && x.ClassList.Contains("ms-chip-flat"));
    }

    [Fact]
    public async Task Each_table_is_drawn_against_its_own_triggers_with_its_badges_worst_first()
    {
        (PostgresComponentContext context, FakeMaintenanceService _) = await ContextAsync(View());
        await using PostgresComponentContext disposing = context;

        var page = context.Render<Maintenance>();

        page.WaitForAssertion(() => page.FindAll(".ms-maint-table tbody tr").Should().HaveCount(2));
        page.Find(".ms-page-title").TextContent.Should().Be("Maintenance");

        var first = page.FindAll(".ms-maint-table tbody tr")[0];
        first.TextContent.Should().Contain("public.orders").And.Contain("behind").And.Contain("40,000 of 10,050").And.Contain("autovacuum_vacuum_scale_factor=0.01");
        first.QuerySelector(".ms-maint-bar")!.ClassName.Should().Contain("ms-maint-bar-behind");
        ChipTones.Of(first.QuerySelector(".ms-maint-badge-behind")!).Should().Be("warning", "behind is the warning tone");
        first.QuerySelector(".ms-maint-bar")!.GetAttribute("aria-label").Should().Be("Dead rows: 40,000 against a trigger of 10,050, past twice the trigger");
        first.TextContent.Should().Contain("3.2 s", "PostgreSQL 18 reports the time spent vacuuming");

        var second = page.FindAll(".ms-maint-table tbody tr")[1];
        second.TextContent.Should().Contain("autovacuum off").And.Contain("12 partitions").And.Contain("per partition");
        ChipTones.Of(second.QuerySelector(".ms-maint-badge-off")!).Should().Be("danger", "autovacuum off is the danger tone");

        page.Find(".ms-maint-withheld").TextContent.Should().Contain("1 table in schemas the database browser does not show you");
    }

    private static MaintenanceView NineteenView()
    {
        MaintenanceView view = View();
        AutovacuumScoreRow orders = new("public", "orders", 3.98, 0.0000001, 0, 3.98, 0.004, 0.09, true, true, false);
        AutovacuumScoreRow events = new("public", "events", 0.002, 0.002, 0, 0, 0, 0, false, false, false);

        MaintenanceTableView[] tables =
        [
            view.Tables[0] with { CountersReset = new DateTimeOffset(2026, 10, 24, 8, 30, 0, TimeSpan.Zero), Score = orders },
            view.Tables[1] with { Score = events },
        ];

        return view with { ServerVersion = 190_000, Tables = tables, ScoresRead = true, Next = MaintenanceService.NextOf(tables) };
    }

    [Fact]
    public async Task On_19_the_triggers_have_a_stats_since_column_and_Next_for_autovacuum_lists_the_scores_highest_first()
    {
        (PostgresComponentContext context, FakeMaintenanceService _) = await ContextAsync(NineteenView());
        await using PostgresComponentContext disposing = context;

        var page = context.Render<Maintenance>();
        page.WaitForAssertion(() => page.FindAll(".ms-maint-table tbody tr").Should().HaveCount(2));

        page.FindAll(".ms-maint-table thead th").Select(static x => x.TextContent.Trim()).Should().Contain("Stats since");
        page.FindAll(".ms-maint-table tbody tr")[0].QuerySelector(".ms-maint-since")!.TextContent.Trim().Should().Be("2026-10-24 08:30");
        page.FindAll(".ms-maint-table tbody tr")[1].QuerySelector(".ms-maint-since")!.TextContent.Trim().Should().Be("never reset", "nobody reset it on its own");
        page.FindAll(".ms-maint-table tbody tr")[1].QuerySelector(".ms-maint-since")!.GetAttribute("title").Should().Be("never reset");
        page.FindAll(".ms-maint-table tbody tr")[0].QuerySelector(".ms-maint-since")!.HasAttribute("title").Should().BeFalse();

        page.Find(".ms-maint-next #ms-maint-next-title").TextContent.Should().Be("Next for autovacuum");
        page.FindAll(".ms-maint-next-table tbody tr").Select(static x => x.QuerySelector("td")!.TextContent.Trim()).Should().Equal("public.orders", "public.events");

        var first = page.FindAll(".ms-maint-next-table tbody tr")[0];
        first.TextContent.Should().Contain("3.98").And.Contain("under 0.01").And.Contain("vacuum and analyse");
        page.FindAll(".ms-maint-next-table tbody tr")[1].TextContent.Should().Contain("leave it");
        page.Find(".ms-maint-next .ms-table-scroll").GetAttribute("aria-label").Should().Be("The tables autovacuum would take next, by its own score");
        page.Find(".ms-maint-next .ms-table-scroll .ms-maint-next-table").Should().NotBeNull("the table sits in a TableScroll (D25)");
    }

    [Fact]
    public async Task Below_19_there_is_no_stats_since_column_and_no_Next_for_autovacuum_section()
    {
        (PostgresComponentContext context, FakeMaintenanceService _) = await ContextAsync(View());
        await using PostgresComponentContext disposing = context;

        var page = context.Render<Maintenance>();
        page.WaitForAssertion(() => page.FindAll(".ms-maint-table tbody tr").Should().HaveCount(2));

        page.FindAll(".ms-maint-table thead th").Select(static x => x.TextContent.Trim()).Should().NotContain("Stats since");
        page.FindAll(".ms-maint-since").Should().BeEmpty();
        page.FindAll(".ms-maint-next").Should().BeEmpty("the score is PostgreSQL 19's");
    }

    [Fact]
    public async Task A_19_server_whose_scores_were_read_but_none_is_shown_to_the_visitor_says_so()
    {
        (PostgresComponentContext context, FakeMaintenanceService _) = await ContextAsync(NineteenView() with { Next = [] });
        await using PostgresComponentContext disposing = context;

        var page = context.Render<Maintenance>();
        page.WaitForAssertion(() => page.FindAll(".ms-maint-next").Should().ContainSingle());

        page.Find(".ms-maint-next").TextContent.Should().Contain("PostgreSQL 19 scored none of the tables this page shows you.");
        page.FindAll(".ms-maint-next-table").Should().BeEmpty();
    }

    [Fact]
    public async Task What_is_running_the_workers_the_forecast_and_the_horizon_are_drawn_from_the_view()
    {
        (PostgresComponentContext context, FakeMaintenanceService _) = await ContextAsync(View());
        await using PostgresComponentContext disposing = context;

        var page = context.Render<Maintenance>();

        page.WaitForAssertion(() => page.FindAll(".ms-maint-running-table tbody tr").Should().ContainSingle());
        page.Find(".ms-maint-running-table").TextContent.Should().Contain("autovacuum, to prevent wraparound")
            .And.Contain("1,200 of 10,000 blocks (12%)").And.Contain("about 9 min");
        page.Find(".ms-maint-unseen").TextContent.Should().Contain("2 maintenance processes").And.Contain("pg_read_all_stats");
        page.Find(".ms-maint-workers").TextContent.Should().Contain("3 of 3 autovacuum workers are busy").And.Contain("autovacuum_worker_slots");
        page.Find(".ms-maint-freeze-table").TextContent.Should().Contain("150 million").And.Contain("about 3 days");
        page.Find(".ms-maint-horizon").TextContent.Should().Contain("Nothing holds the vacuum horizon back.");
    }

    [Fact]
    public async Task Measure_asks_the_service_for_that_table_and_draws_what_it_found()
    {
        (PostgresComponentContext context, FakeMaintenanceService service) = await ContextAsync(View());
        await using PostgresComponentContext disposing = context;

        service.Measure = new BloatMeasureRow(8_192_000, 12.5, 9_000, 1_000, 9.5, 819_200, 10, [new BloatIndexRow("orders_pkey", "btree", 245_760, 45.2, 3, null, null)]);

        var page = context.Render<Maintenance>();
        page.WaitForAssertion(() => page.FindAll(".ms-maint-measure").Should().ContainSingle());

        await page.Find(".ms-maint-measure").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        page.WaitForAssertion(() => page.FindAll(".ms-maint-bloat").Should().ContainSingle());
        service.Measured.Should().Equal(("public", "orders"));
        page.Find(".ms-maint-bloat").TextContent.Should().Contain("9.5%").And.Contain("orders_pkey").And.Contain("45%");
    }

    /// <summary>D55: a monitor. The title row holds Refresh and the mark, the explanations are the About, the numbers are one line of facts, and the triggers are the one main content.</summary>
    [Fact]
    public async Task The_page_is_a_monitor_with_its_explanations_in_the_About_one_line_of_facts_and_one_main_content()
    {
        (PostgresComponentContext context, FakeMaintenanceService _) = await ContextAsync(NineteenView());
        await using PostgresComponentContext disposing = context;

        var page = context.Render<Maintenance>();
        page.WaitForAssertion(() => page.FindAll(".ms-maint-table tbody tr").Should().HaveCount(2));

        page.Find("h1.ms-page-title").TextContent.Should().Be("Maintenance");
        page.Find(".ms-page-head-actions").TextContent.Should().Contain("Refresh").And.Contain("Mark");
        page.Find(".ms-about-toggle").GetAttribute("data-ms-toggle").Should().Be("about:postgres/maintenance");

        AngleSharp.Dom.IElement about = page.Find(".ms-about");
        about.HasAttribute("hidden").Should().BeTrue("the About is closed until asked for");
        about.TextContent.Should().Contain("What autovacuum makes of each table: its dead rows, inserts and changes against the triggers")
            .And.Contain("Counters read just after a manual VACUUM can be inflated")
            .And.Contain("Each bar is a counter against twice its trigger")
            .And.Contain("PostgreSQL 19's own score");
        page.FindAll(".ms-maint-lead, .ms-maint-legend").Should().OnlyContain(static x => x.Closest(".ms-about") != null, "no standing paragraph holds them any more");

        page.FindAll(".ms-fact-line .ms-fact-label").Select(static x => x.TextContent).Should().Equal("tables judged", "behind", "due", "with autovacuum off", "running now", "autovacuum workers busy");
        page.FindAll(".ms-fact-line .ms-fact-value").Select(static x => x.TextContent).Should().Equal("2", "1", "0", "1", "3", "all"); // the one row listed and the two processes this role cannot see

        page.FindAll("[data-ms-main]").Should().ContainSingle("one main content in every state");
        page.Find("[data-ms-main] .ms-maint-table").Should().NotBeNull();

        // Reference detail is folded and remembered; what is running now and what comes next stay open.
        page.FindAll("details.ms-collapsible").Select(static x => x.GetAttribute("data-ms-remember")).Should().Equal(
            "postgres/maintenance/workers", "postgres/maintenance/freeze", "postgres/maintenance/horizon");
        page.FindAll("details.ms-collapsible").Should().OnlyContain(static x => !x.HasAttribute("open"), "closed until asked for");
        page.Find(".ms-maint-running").Closest("details").Should().BeNull();
        page.Find(".ms-maint-next").Closest("details").Should().BeNull();
    }

    /// <summary>
    /// The status line counts what the page says it counts: every table judged (the listed ones and the "and N more"), and every maintenance process running (the rows, the
    /// ones on tables the page does not name and the ones this role cannot see), and says autovacuum is off the way the page says it everywhere else.
    /// </summary>
    [Fact]
    public async Task The_status_line_counts_the_tables_cut_and_the_processes_it_cannot_name()
    {
        MaintenanceView view = View();
        view = view with
        {
            TablesCut = 150,
            Workers = view.Workers! with { Autovacuum = false, Saturated = false },
            Running = new MaintenanceRunningView(true, view.Running.Rows, 2, "Not checked.") { Unnamed = 3 },
        };
        (PostgresComponentContext context, FakeMaintenanceService _) = await ContextAsync(view);
        await using PostgresComponentContext disposing = context;

        var page = context.Render<Maintenance>();
        page.WaitForAssertion(() => page.FindAll(".ms-maint-table tbody tr").Should().HaveCount(2));

        string[] labels = [.. page.FindAll(".ms-fact-line .ms-fact-label").Select(static x => x.TextContent)];
        string[] values = [.. page.FindAll(".ms-fact-line .ms-fact-value").Select(static x => x.TextContent)];
        values[labels.ToList().IndexOf("tables judged")].Should().Be("152", "the two listed and the 150 more");
        values[labels.ToList().IndexOf("running now")].Should().Be("6", "one row, three on tables the page does not name and two it cannot see");
        labels.Should().Contain("with autovacuum off").And.Contain("autovacuum");
        page.FindAll(".ms-fact-line .ms-fact").Single(static x => x.QuerySelector(".ms-fact-label")!.TextContent == "autovacuum")
            .TextContent.Trim().Should().Be("autovacuum off", "the word comes before its state, as everywhere else");
        page.Find(".ms-maint-workers summary").TextContent.Should().Contain("autovacuum off");
    }

    /// <summary>The fold's summary says what matters: the counter nearer its forced freeze, and the horizon holder's severity.</summary>
    [Fact]
    public async Task The_fold_summaries_name_the_nearer_counter_and_the_severity()
    {
        MaintenanceView view = View();
        MaintenanceForecast xids = view.Freeze!.TransactionIds;
        MaintenanceForecast multixacts = view.Freeze.Multixacts with { Age = 390_000_000 };
        (PostgresComponentContext context, FakeMaintenanceService _) = await ContextAsync(view with { Freeze = view.Freeze with { Multixacts = multixacts } });
        await using PostgresComponentContext disposing = context;

        var page = context.Render<Maintenance>();
        page.WaitForAssertion(() => page.FindAll(".ms-maint-table tbody tr").Should().HaveCount(2));

        xids.Age.Should().BeLessThan(xids.ForcedLine);
        page.Find(".ms-maint-freeze summary").TextContent.Should().Contain("multixact ids at").And.NotContain("transaction ids at");
        page.Find(".ms-maint-horizon summary").TextContent.Should().Contain("Nothing holds the vacuum horizon back.");
    }

    /// <summary>A notice is proved visible: it is there, and nothing closed, hidden or popped over holds it.</summary>
    [Theory]
    [InlineData(".ms-maint-measured")]
    [InlineData(".ms-maint-withheld")]
    [InlineData(".ms-maint-unseen")]
    public async Task The_notices_that_change_how_the_page_reads_stay_visible(string selector)
    {
        (PostgresComponentContext context, FakeMaintenanceService _) = await ContextAsync(View());
        await using PostgresComponentContext disposing = context;

        var page = context.Render<Maintenance>();
        page.WaitForAssertion(() => page.FindAll(".ms-maint-table tbody tr").Should().HaveCount(2));

        page.Find(selector).Closest("details, [hidden], [popover], .ms-about").Should().BeNull("the " + selector + " notice is a visible line (D55)");
        page.Find(".ms-maint-measured").TextContent.Should().NotContain("inflated", "the caveat about counters is the About's");
    }

    [Fact]
    public async Task A_refused_view_says_why_and_draws_nothing_else()
    {
        (PostgresComponentContext context, FakeMaintenanceService _) = await ContextAsync(
            MaintenanceView.Refused(MaintenanceRefusal.StorePolicy, "Your account may not see this database's maintenance."));
        await using PostgresComponentContext disposing = context;

        var page = context.Render<Maintenance>();

        page.WaitForAssertion(() => page.FindAll(".ms-maint-refusal").Should().ContainSingle());
        page.Find(".ms-maint-refusal").TextContent.Should().Contain("may not see this database's maintenance");
        page.Find(".ms-maint-refusal").HasAttribute("data-ms-main").Should().BeTrue("a refusal is the page's main content when there is nothing else");
        page.Find(".ms-maint-refusal").Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
        page.FindAll(".ms-maint-table").Should().BeEmpty();
    }

    /// <summary>A stated view, and every measure the page asked for.</summary>
    private sealed class FakeMaintenanceService(MaintenanceView view) : IMaintenanceService
    {
        public List<(string Schema, string Table)> Measured { get; } = [];

        public BloatMeasureRow? Measure { get; set; }

        /// <summary>When set, a read waits for it: the page stays in its loading state until a test completes it.</summary>
        public TaskCompletionSource? Gate { get; set; }

        public async Task<MaintenanceView> GetAsync(StudioScope scope, CancellationToken cancellationToken = default)
        {
            if (Gate is not null)
            {
                await Gate.Task.Bounded();
            }

            return view;
        }

        public Task<BloatMeasureResult> MeasureBloatAsync(StudioScope scope, string schema, string table, CancellationToken cancellationToken = default)
        {
            Measured.Add((schema, table));
            return Task.FromResult(new BloatMeasureResult(schema + "." + table, Measure, Measure is null ? "refused" : null, At));
        }

        private static DateTimeOffset At => new(2026, 10, 26, 9, 1, 0, TimeSpan.Zero);
    }
}
