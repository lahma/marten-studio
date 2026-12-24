using AngleSharp.Dom;

using Bunit;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Query;
using DataStudio.Postgres.Services.Statements;
using DataStudio.Postgres.Tests.Components;

using static DataStudio.Postgres.Tests.Statements.StatementsTestFacts;

using StatementsPage = DataStudio.Postgres.Components.Pages.Statements.Statements;
using DataStudio.Postgres.Tests.Support;

namespace DataStudio.Postgres.Tests.Statements;

/// <summary>
/// Operations › Statements rendered over a fake service (W5-Q1): its gate states - the capability's notice naming the option,
/// a policy's sentence, the extension's status - the withheld sentence in place of a text, the top N and the group view, "rank
/// by storage reads" only where Aurora's are read, every table in a scroll region - and, from 0.6, the drill-in (X1): a Plan link
/// for a statement whose text may be read, and ?queryid= opening its plan, or saying why there is none.
/// </summary>
public class StatementsPageTests
{
    private sealed class FakeStatements(StatementsView view, Func<long, StatementPlanView>? plan = null) : IStatementsService
    {
        public List<StudioScope> Reads { get; } = [];

        public List<StudioScope> Polls { get; } = [];

        public List<long> Plans { get; } = [];

        /// <summary>When set, a read fails with it: the page's error state.</summary>
        public Exception? Failure { get; set; }

        /// <summary>When set, a read waits for it: the page's loading state.</summary>
        public TaskCompletionSource? Gate { get; set; }

        public async Task<StatementsView> GetAsync(StudioScope scope, CancellationToken cancellationToken = default)
        {
            Reads.Add(scope);

            if (Gate is { } gate)
            {
                await gate.Task.Bounded();
            }

            return Failure is { } failure ? throw failure : view;
        }

        public Task<StatementsView> GetLatestAsync(StudioScope scope, CancellationToken cancellationToken = default)
        {
            Polls.Add(scope);
            return Task.FromResult(view);
        }

        public Task<StatementPlanView> PlanAsync(StudioScope scope, long queryId, CancellationToken cancellationToken = default)
        {
            Plans.Add(queryId);
            return Task.FromResult(plan?.Invoke(queryId) ?? new StatementPlanView { QueryId = queryId, NoPlan = StatementsService.NotAmong });
        }

        /// <summary>Every what-if the drill-in asked for (X2).</summary>
        public List<(long QueryId, HypotheticalIndex Index)> WhatIfs { get; } = [];

        /// <summary>What a what-if answers; hypopg not installed when a test says nothing.</summary>
        public Func<HypotheticalIndex, WhatIfResult>? WhatIf { get; set; }

        public Task<WhatIfResult> WhatIfAsync(StudioScope scope, long queryId, HypotheticalIndex index, CancellationToken cancellationToken = default)
        {
            WhatIfs.Add((queryId, index));
            return Task.FromResult(WhatIf?.Invoke(index)
                ?? WhatIfResult.NotCompared(index, HypotheticalIndexAvailability.NotInstalledSentence, HypotheticalIndexState.NotInstalled));
        }

        /// <summary>Every index-advisor run the panel asked for (1.2-INDEX-A).</summary>
        public List<IndexAdviceRequest> Advised { get; } = [];

        /// <summary>What a run answers; an empty view when a test says nothing.</summary>
        public Func<IndexAdviceRequest, IndexAdviceView>? Advice { get; set; }

        public Task<IndexAdviceView> AdviseIndexesAsync(StudioScope scope, IndexAdviceRequest request, CancellationToken cancellationToken = default) =>
            AdviseIndexesAsync(scope, request, recordAudit: true, cancellationToken);

        public Task<IndexAdviceView> AdviseIndexesAsync(StudioScope scope, IndexAdviceRequest request, bool recordAudit, CancellationToken cancellationToken = default)
        {
            Advised.Add(request);
            return Task.FromResult(Advice?.Invoke(request) ?? new IndexAdviceView());
        }
    }

    private static async Task<(PostgresComponentContext Context, FakeStatements Service)> ContextAsync(
        StatementsView view,
        Func<long, StatementPlanView>? plan = null,
        string? address = null)
    {
        FakeStatements service = new(view, plan);
        PostgresComponentContext context = new(services => services.AddSingleton<IStatementsService>(service));
        context.WithAllCapabilities();

        if (address is not null)
        {
            // ?queryid= is a [SupplyParameterFromQuery] parameter, which bUnit delivers the way a browser does.
            context.Navigate(address);
        }

        return (await context.ReadyAsync(), service);
    }

    private static StatementsView Shown(StatementFacts facts) =>
        new StatementsService(
                PostgresSettings.Of(Microsoft.Extensions.Options.Options.Create(new PostgresOptions())),
                null!, null!, null!, null!, null!, new StudioLogThrottle(TimeProvider.System), NullLogger<StatementsService>.Instance)
            .Show(facts, AllSchemas()) with
        {
            StudioCost = new StudioCost(TimeSpan.FromMilliseconds(1_500), 12, TimeSpan.FromMinutes(5)),
        };

    /// <summary>A visitor's gate that withholds nothing: <c>public</c> and <c>hr</c> both admitted.</summary>
    private static DatabaseGateRead AllSchemas() => new(
        new DatabaseGate(
            ["public"],
            [new CatalogSchema("public", true, false), new CatalogSchema("hr", true, false)],
            ["public", "hr"],
            capabilityEnabled: true,
            readOnly: false,
            authorized: true,
            new DatabaseObjectClassifier([]),
            PostgresText.Instance,
            PostgresEngine.ForRole()),
        DatabaseRefusal.None,
        null);

    private static StatementFacts ThreeStatements(bool aurora = false) => Facts(Read(
        1_000,
        Statement(1, "select * from public.orders where id = $1", 100, 600, [Orders], storage: aurora ? 10 : null),
        Statement(2, "select s.amount from hr.salaries s", 10, 300, [Salaries], storage: aurora ? 900 : null),
        Statement(3, "copy (select 'x') to stdout", 1, 100)));

    [Fact]
    public async Task With_the_capability_off_the_page_names_the_option_and_shows_no_statement()
    {
        (PostgresComponentContext context, FakeStatements service) = await ContextAsync(
            StatementsView.Refused(DatabaseRefusal.CapabilityOff, PostgresText.Instance.StatementsCapabilityDenial));
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-capability-disabled").Should().ContainSingle());

        page.Find(".ms-capability-disabled").TextContent.Should().Contain("Statements is not enabled")
            .And.Contain("PostgresOptions.Capabilities.ViewDatabaseActivity");
        page.FindAll("table").Should().BeEmpty();
        service.Reads.Should().ContainSingle();
    }

    /// <summary>
    /// W5-Q1-fix F6: the load and Refresh may run a statement sweep (GetAsync); the page's polls only look at the last one
    /// (GetLatestAsync), so a tab left open never plans T02's statements on nobody's behalf.
    /// </summary>
    [Fact]
    public async Task The_load_and_Refresh_read_and_the_polls_only_look()
    {
        (PostgresComponentContext context, FakeStatements service) = await ContextAsync(Shown(ThreeStatements()));
        await using PostgresComponentContext owned = context;
        context.ShellOptions.RefreshInterval = TimeSpan.FromMilliseconds(20);
        context.Options.HealthInterval = TimeSpan.FromMilliseconds(20);

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => service.Polls.Should().HaveCountGreaterThanOrEqualTo(2), TimeSpan.FromSeconds(10));
        service.Reads.Should().ContainSingle("only the load read; every interval since only looked");

        await page.InvokeAsync(() => page.Find(".ms-page-head-actions button").ClickAsync());
        page.WaitForAssertion(() => service.Reads.Should().HaveCount(2, "Refresh is a read, as the load is"));
    }

    [Fact]
    public async Task A_policys_refusal_is_its_own_sentence()
    {
        (PostgresComponentContext context, _) = await ContextAsync(
            StatementsView.Refused(DatabaseRefusal.WritePolicy, PostgresText.Instance.StatementsWritePolicyDenial));
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.Find(".ms-stmts-refusal").TextContent.Should().Contain("refused ViewDatabaseActivity"));
        page.FindAll("table").Should().BeEmpty();
    }

    [Fact]
    public async Task An_extension_that_cannot_be_read_is_its_status_naming_who_can_fix_it()
    {
        StatementFacts facts = StatementFacts.Build(
            "default", "default", Now,
            new StatementReadOutcome(StatementReadState.NotPreloaded, Pg17, null) { Platform = DataStudio.Postgres.Services.Health.PostgresPlatform.SelfHosted },
            null, DataStudio.Database.Services.Health.HealthHistoryView.Empty, null, StatementsTestFacts.Tables, null);
        (PostgresComponentContext context, _) = await ContextAsync(Shown(facts));
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.Find(".ms-stmts-status").TextContent.Should()
            .Contain("its library is not loaded").And.Contain("postgresql.conf"));
        page.FindAll("table").Should().BeEmpty();

        // UX3-POLISH item 9: with no pg_stat_statements the status notice (the empty state) is the page's one main content.
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-stmts-status");

        // UX3-POLISH: the studio's own cost is one sentence, as the Health page's line reads, and what the meter counts is the note beside it, word for word.
        IElement studio = page.Find(".ms-stmts-studio");
        studio.TagName.Should().Be("P");
        studio.ChildNodes.OfType<IText>().Select(static x => x.Data).Single().Should().Be("The studio itself: 1.50 s of database time over 12 connections to this database in the last 5 minutes.");
        studio.QuerySelector(".ms-hint .ms-hint-button")!.GetAttribute("aria-label").Should().Be("About the studio's own cost");
        studio.QuerySelector(".ms-hint-popover")!.TextContent.Should().StartWith("Counted from open to close of every connection the studio opens to this database");
        studio.QuerySelectorAll("ul, li").Should().BeEmpty("one sentence, not a line of facts");
    }

    [Fact]
    public async Task The_statements_are_drawn_in_a_scroll_region_with_their_groups_and_the_withheld_sentence()
    {
        (PostgresComponentContext context, _) = await ContextAsync(Shown(ThreeStatements()));
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-stmts-table tbody tr").Should().HaveCount(3));

        page.Find(".ms-page-title").TextContent.Should().Be("Statements");
        page.FindAll("table.ms-table").Should().OnlyContain(static x => x.ParentElement != null && x.ParentElement.GetAttribute("role") == "region");

        IReadOnlyList<IElement> rows = page.FindAll(".ms-stmts-table tbody tr");
        rows[0].QuerySelector(".ms-stmts-group")!.TextContent.Should().Be("select · public.orders");
        rows[0].QuerySelector(".ms-stmts-share-value")!.TextContent.Should().Be("60%");
        rows[0].QuerySelector(".ms-stmts-bar")!.GetAttribute("style").Should().Be("--ms-stmts-share: 60%", "the share is a bar as well as a number");
        rows[0].QuerySelector("pre")!.TextContent.Should().Be("select * from public.orders where id = $1");

        IElement withheld = rows.Single(static x => x.TextContent.Contains("queryid 3", StringComparison.Ordinal));
        withheld.QuerySelector("pre").Should().BeNull("a withheld text is never drawn");
        withheld.QuerySelector(".ms-stmts-note")!.TextContent.Should().Be(StatementReads.WithheldUtility);

        page.Find(".ms-stmts-window").TextContent.Should().StartWith("Each statement's totals since its counters began");
        page.Find(".ms-stmts-caveat").TextContent.Should().Contain("as the data source's own Postgres role");
        page.Find(".ms-stmts-studio").TextContent.Should().Contain("With no SqlConsoleRole set, every statement the studio runs here runs as");

        rows[0].QuerySelector(".ms-plan-open")!.GetAttribute("href").Should().StartWith("postgres/statements?queryid=1",
            "a statement whose text may be read links to its drill-in, by queryid (D9)");
        withheld.QuerySelector(".ms-plan-open").Should().BeNull("a withheld text has no plan to open");
        page.FindAll(".ms-plan-drill").Should().BeEmpty("no queryid in the address, no drill-in");
        page.FindAll(".ms-stmts-rank-storage").Should().BeEmpty("storage reads are Aurora's, and this is not Aurora");
    }

    /// <summary>
    /// D55 rule 1, UX3-POLISH: every settled state of the page has exactly one main content. What stands where the content would be carries the marker: an error, no database selected, the
    /// capability notice with its gate paragraph, a refusal, the empty state and the statements. The loading line carries none: the browser tests wait on the marker as the sign that the page has loaded.
    /// </summary>
    [Fact]
    public async Task Every_settled_state_of_the_page_has_exactly_one_main_content_and_the_loading_line_has_none()
    {
        // Loading: a read that has not finished carries no marker.
        (PostgresComponentContext loading, FakeStatements waiting) = await ContextAsync(Shown(ThreeStatements()));
        await using PostgresComponentContext ownedLoading = loading;
        waiting.Gate = new TaskCompletionSource();
        var spinner = loading.Render<StatementsPage>();
        spinner.WaitForAssertion(() => spinner.FindAll(".ms-loading-spinner").Should().ContainSingle("the page is loading"));
        spinner.FindAll("[data-ms-main]").Should().BeEmpty("the loading line is not the page's content: the marker is the sign that the page has loaded");
        waiting.Gate.SetResult();
        spinner.WaitForAssertion(() => spinner.FindAll("[data-ms-main]").Should().ContainSingle("once it has loaded, the statements carry it"));

        // An error: the read failed.
        (PostgresComponentContext failing, FakeStatements broken) = await ContextAsync(Shown(ThreeStatements()));
        await using PostgresComponentContext ownedFailing = failing;
        broken.Failure = new InvalidOperationException("the read failed");
        var error = failing.Render<StatementsPage>();
        error.WaitForAssertion(() => error.FindAll("[data-ms-main]").Should().ContainSingle().Which.TextContent.Should().Contain("InvalidOperationException was thrown; event 9238 in the server log says why"));

        // No database selected: every source is refused, so there is none to read.
        await using PostgresComponentContext none = new PostgresComponentContext(static services => services.AddSingleton<IStatementsService>(new FakeStatements(Shown(ThreeStatements()), null))).WithAllCapabilities();
        none.Options.SourceAuthorizationPolicy = "source-policy";
        none.AuthorizationService.Allow(static _ => false);
        await none.ReadyAsync();
        var noDatabase = none.Render<StatementsPage>();
        noDatabase.WaitForAssertion(() => noDatabase.FindAll("[data-ms-main]").Should().ContainSingle().Which.TextContent.Should().Contain("No database selected"));

        // A refusal, and the capability notice (asserted with its own page's test above).
        (PostgresComponentContext refused, _) = await ContextAsync(StatementsView.Refused(DatabaseRefusal.WritePolicy, PostgresText.Instance.StatementsWritePolicyDenial));
        await using PostgresComponentContext ownedRefused = refused;
        var refusal = refused.Render<StatementsPage>();
        refusal.WaitForAssertion(() => refusal.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-stmts-refusal"));

        // The empty state (the extension is not loaded) and the statements themselves.
        StatementFacts facts = StatementFacts.Build(
            "default", "default", Now,
            new StatementReadOutcome(StatementReadState.NotPreloaded, Pg17, null) { Platform = DataStudio.Postgres.Services.Health.PostgresPlatform.SelfHosted },
            null, DataStudio.Database.Services.Health.HealthHistoryView.Empty, null, StatementsTestFacts.Tables, null);
        (PostgresComponentContext unloaded, _) = await ContextAsync(Shown(facts));
        await using PostgresComponentContext ownedUnloaded = unloaded;
        var empty = unloaded.Render<StatementsPage>();
        empty.WaitForAssertion(() => empty.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-stmts-status"));

        (PostgresComponentContext shown, _) = await ContextAsync(Shown(ThreeStatements()));
        await using PostgresComponentContext ownedShown = shown;
        var table = shown.Render<StatementsPage>();
        table.WaitForAssertion(() => table.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector("table.ms-stmts-table").Should().NotBeNull());
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The drill-in (X1)
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>A drill-in's plan, as the service would return it: the generic plan of a LIKE over a large table, on 16.</summary>
    private static StatementPlanView Planned(long queryId) => new()
    {
        QueryId = queryId,
        Statement = new StatementRowView(queryId, "select * from public.orders where note like $1", null, "k", "select · public.orders", null,
            new StatementCounts(10, 100, 10, 1, 2, 0, 0, null), null, null, null),
        Plan = QueryPlanReader.Read(ExplainFixtures.Get("16-seqfilter-plain")).Plan,
        Caveat = "The plan is PostgreSQL's generic plan for the text as pg_stat_statements recorded it.",
        PlannedAt = Now,
        Statements = [new DataStudio.Database.Services.Health.HealthStatement(StatementPlanQueries.Shown(queryId, 1), [])],
    };

    [Fact]
    public async Task The_queryid_in_the_address_opens_the_statements_plan_as_a_tree_with_its_insights()
    {
        (PostgresComponentContext context, FakeStatements service) = await ContextAsync(
            Shown(ThreeStatements()), Planned, "studio/statements?queryid=1");
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle());

        service.Plans.Should().Equal([1L], "the drill-in plans once when it opens");
        page.Find(".ms-plan-drill-title").TextContent.Should().Be("Statement 1");
        page.Find(".ms-plan-drill-text").TextContent.Should().Be("select * from public.orders where note like $1");
        page.Find(".ms-plan-node-type").TextContent.Should().Be("Seq Scan");
        page.Find(".ms-plan-caption").TextContent.Should().StartWith("The plan is PostgreSQL's generic plan");
        page.FindAll(".ms-plan-insight-code").Select(static x => x.TextContent).Should().Equal("P07");
        page.Find(".ms-plan-not-judged").TextContent.Should().Contain("P04 Sequential scan with a selective filter");
        page.Find(".ms-plan-drill-close").GetAttribute("href").Should().StartWith("postgres/statements").And.NotContain("queryid");
        page.FindAll(".ms-plan-raw").Should().BeEmpty("a drill-in's plan is masked for the visitor, and its raw JSON is never handed over");
        page.FindAll(".ms-plan-drill [role=region]").Should().ContainSingle().Which.GetAttribute("aria-label").Should().Be("The generic plan of statement 1");
    }

    [Fact]
    public async Task Plan_again_plans_again_and_the_poll_never_does()
    {
        (PostgresComponentContext context, FakeStatements service) = await ContextAsync(
            Shown(ThreeStatements()), Planned, "studio/statements?queryid=1");
        await using PostgresComponentContext owned = context;

        // Both intervals: the page polls at EffectiveHealthInterval, the longer of the two, and RefreshInterval's five-second
        // default put the second poll on the ten-second wait's own deadline.
        context.ShellOptions.RefreshInterval = TimeSpan.FromMilliseconds(20);
        context.Options.HealthInterval = TimeSpan.FromMilliseconds(20);

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => service.Polls.Should().HaveCountGreaterThanOrEqualTo(2), TimeSpan.FromSeconds(10));
        service.Plans.Should().ContainSingle("a poll looks at the statements and plans nothing");

        await page.InvokeAsync(() => page.Find(".ms-plan-drill-again").ClickAsync());
        page.WaitForAssertion(() => service.Plans.Should().HaveCount(2));
    }

    [Theory]
    [InlineData("Not planned: it is not a plain select, and planning a write takes the lock its execution would.")]
    [InlineData(ExpensiveStatementsCheck.NotPlannedWithheld)]
    [InlineData(StatementsService.NotAmong)]
    [InlineData("Not planned: Postgres refused the plan (SQLSTATE 42501) - SqlConsoleRole, which the studio plans as, may not read a table it names.")]
    public async Task A_statement_with_no_plan_says_why_in_place_of_the_tree(string why)
    {
        (PostgresComponentContext context, _) = await ContextAsync(
            Shown(ThreeStatements()), id => new StatementPlanView { QueryId = id, NoPlan = why }, "studio/statements?queryid=2");
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.Find(".ms-plan-drill-none").TextContent.Should().Be(why));
        page.FindAll(".ms-plan-tree").Should().BeEmpty();
    }

    [Fact]
    public async Task A_refused_plan_says_the_gates_sentence()
    {
        (PostgresComponentContext context, _) = await ContextAsync(
            Shown(ThreeStatements()),
            id => StatementPlanView.Refused(id, DatabaseRefusal.WritePolicy, PostgresText.Instance.StatementsWritePolicyDenial),
            "studio/statements?queryid=1");
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.Find(".ms-plan-drill-refusal").TextContent.Should().Contain("refused ViewDatabaseActivity"));
        page.FindAll(".ms-plan-tree").Should().BeEmpty();
    }

    /// <summary>1.0-P3B: a drill-in whose plan was read masked - a literal replaced - offers Markdown and speedscope built from that plan, and no JSON.</summary>
    [Fact]
    public async Task The_drill_in_offers_Markdown_and_speedscope_of_the_masked_plan_and_no_JSON()
    {
        const string literal = "hunter2";
        string json = "[{\"Plan\": {\"Node Type\": \"Seq Scan\", \"Relation Name\": \"orders\", \"Total Cost\": 42, \"Filter\": \"(note = '" + literal + "'::text)\"}}]";

        (PostgresComponentContext context, _) = await ContextAsync(
            Shown(ThreeStatements()),
            id => Planned(id) with { Plan = QueryPlanReader.Read(json, static x => x.Replace(literal, "[masked]", StringComparison.Ordinal)).Plan },
            "studio/statements?queryid=1");
        await using PostgresComponentContext owned = context;
        context.JSInterop.Setup<bool>("martenStudio.clipboard.copyText", static _ => true).SetResult(true);
        context.JSInterop.Setup<bool>("martenStudio.download.text", static _ => true).SetResult(true);

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-plan-tree").Should().ContainSingle());

        page.Find(".ms-plan-copy-markdown").TextContent.Should().Be("Copy as Markdown");
        page.Find(".ms-plan-download-speedscope").TextContent.Should().Be("Download for speedscope");
        page.FindAll(".ms-plan-copy-json, .ms-plan-copy-text, .ms-plan-download, .ms-plan-raw").Should().BeEmpty("the drill-in has no masked EXPLAIN JSON, and a JSON of the studio's own tree could be mistaken for one");

        await page.Find(".ms-plan-copy-markdown").ClickAsync();
        await page.Find(".ms-plan-download-speedscope").ClickAsync();
        page.WaitForAssertion(() => context.JSInterop.Invocations["martenStudio.download.text"].Should().ContainSingle());

        string markdown = (string) context.JSInterop.Invocations["martenStudio.clipboard.copyText"].Single().Arguments[0]!;
        string speedscope = (string) context.JSInterop.Invocations["martenStudio.download.text"].Single().Arguments[2]!;

        markdown.Should().Contain("Seq Scan").And.NotContain(literal);
        speedscope.Should().Contain("Seq Scan").And.NotContain(literal);
        context.JSInterop.Invocations["martenStudio.download.text"].Single().Arguments[0].Should().Be("plan.speedscope.json");
    }

    [Fact]
    public async Task A_drill_in_with_no_plan_or_a_refusal_offers_no_export()
    {
        (PostgresComponentContext none, _) = await ContextAsync(
            Shown(ThreeStatements()), id => new StatementPlanView { QueryId = id, NoPlan = "nothing" }, "studio/statements?queryid=2");
        await using PostgresComponentContext ownedNone = none;
        var planless = none.Render<StatementsPage>();
        planless.WaitForAssertion(() => planless.Find(".ms-plan-drill-none"));
        planless.FindAll(".ms-plan-export").Should().BeEmpty();

        (PostgresComponentContext refused, _) = await ContextAsync(
            Shown(ThreeStatements()),
            id => StatementPlanView.Refused(id, DatabaseRefusal.WritePolicy, PostgresText.Instance.StatementsWritePolicyDenial),
            "studio/statements?queryid=1");
        await using PostgresComponentContext ownedRefused = refused;
        var page = refused.Render<StatementsPage>();
        page.WaitForAssertion(() => page.Find(".ms-plan-drill-refusal"));
        page.FindAll(".ms-plan-export, .ms-plan-copy-markdown, .ms-plan-download-speedscope").Should().BeEmpty();
    }

    [Theory]
    [InlineData("studio/statements?queryid=abc")]
    [InlineData("studio/statements?queryid=")]
    [InlineData("studio/statements")]
    public async Task An_address_with_no_queryid_opens_no_drill_in_and_plans_nothing(string address)
    {
        (PostgresComponentContext context, FakeStatements service) = await ContextAsync(Shown(ThreeStatements()), Planned, address);
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-stmts-table tbody tr").Should().HaveCount(3));

        page.FindAll(".ms-plan-drill").Should().BeEmpty();
        service.Plans.Should().BeEmpty();
    }

    [Theory]
    [InlineData("-8125336927716329711", -8125336927716329711L)]
    [InlineData("42", 42L)]
    [InlineData(" 42", null)]
    [InlineData("4.2", null)]
    [InlineData("99999999999999999999", null)]
    public void A_queryid_is_a_signed_64_bit_number_and_nothing_else(string value, long? queryId)
    {
        StatementLinks.ParseQueryId(value).Should().Be(queryId);
    }

    [Fact]
    public async Task The_group_view_sums_the_top_statements_by_group()
    {
        (PostgresComponentContext context, _) = await ContextAsync(Shown(ThreeStatements()));
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-stmts-table tbody tr").Should().HaveCount(3));

        await page.Find(".ms-stmts-view-groups").ClickAsync();

        page.WaitForAssertion(() => page.FindAll(".ms-stmts-groups tbody tr").Should().HaveCount(3));
        page.FindAll(".ms-stmts-groups .ms-stmts-group").Select(static x => x.TextContent)
            .Should().Equal("select · public.orders", "select · hr.salaries", "copy · other");
    }

    [Fact]
    public async Task On_Aurora_the_statements_can_be_ranked_by_storage_reads()
    {
        (PostgresComponentContext context, _) = await ContextAsync(Shown(ThreeStatements(aurora: true)));
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-stmts-table tbody tr").Should().HaveCount(3));

        await page.Find(".ms-stmts-rank-storage").ClickAsync();

        page.WaitForAssertion(() => page.FindAll(".ms-stmts-table tbody tr").Should().HaveCount(2, "the statement with no storage reads is not among them"));
        page.FindAll(".ms-stmts-table tbody tr")[0].TextContent.Should().Contain("queryid 2", "900 storage reads rank above 10");
        page.FindAll(".ms-stmts-table th").Select(static x => x.TextContent.Trim()).Should().Contain("Storage reads");
    }

    // ---- 1.2-INDEX-A: the index advisor's panel --------------------------------------------------------------------------

    private static IndexAdviceView Advised() => new()
    {
        StatementsTried = 20,
        StatementsSelected = 20,
        CandidatesFound = 1,
        CandidatesTried = 1,
        RanAt = Now,
        Took = TimeSpan.FromSeconds(4.2),
        Recommended =
        [
            new IndexAdviceItem
            {
                Index = PlanWhatIfCandidates.Candidate("public", "orders", ["customer_id"])!,
                TableKey = "public.orders",
                Remedy = "CREATE INDEX CONCURRENTLY ON \"public\".\"orders\" (\"customer_id\");",
                TableWrites = 1_204_331,
                Saved = 3_800,
                Share = 0.38,
                Helped = 4,
                Statements = [new IndexAdviceStatement(1, 100, 500, 50, true), new IndexAdviceStatement(2, 10, 400, null, false)],
            },
        ],
        Skipped = ["2 writes"],
        NotTried = ["An index on public.big (a): a partition."],
        ComparedColumns = ["customer_id", "total"],
        Ranking = IndexAdvisor.RankedByWindow,
    };

    [Fact]
    public async Task The_advisor_opens_from_the_address_and_plans_nothing_until_Run_is_pressed()
    {
        (PostgresComponentContext context, FakeStatements service) = await ContextAsync(Shown(ThreeStatements()), address: "studio/statements?advise=all");
        await using PostgresComponentContext owned = context;
        service.Advice = _ => Advised();

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-advisor").Should().ContainSingle());
        page.Find(".ms-advisor-idle").TextContent.Should().Contain("Press Run");
        page.Find(".ms-advisor-caveat").TextContent.Should().Contain("Planner estimates, not measurements");
        service.Advised.Should().BeEmpty("opening the panel, the load and the poll never run the advisor");

        await page.Find(".ms-advisor-run").ClickAsync();

        page.WaitForAssertion(() => service.Advised.Should().ContainSingle());
        service.Advised[0].Table.Should().BeNull();
        service.Advised[0].Columns.Should().BeEmpty();
    }

    [Fact]
    public async Task Without_the_parameter_there_is_no_panel_and_the_header_links_to_it_carrying_the_scope()
    {
        (PostgresComponentContext context, _) = await ContextAsync(Shown(ThreeStatements()));
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-advisor-open").Should().ContainSingle());

        page.FindAll(".ms-advisor").Should().BeEmpty();
        page.Find(".ms-advisor-open").GetAttribute("href").Should().Contain("advise=all");
    }

    [Fact]
    public async Task A_run_draws_the_headline_the_remedy_with_a_copy_button_and_the_statements_with_their_links_in_a_scroll_region()
    {
        (PostgresComponentContext context, FakeStatements service) = await ContextAsync(Shown(ThreeStatements()), address: "studio/statements?advise=all");
        await using PostgresComponentContext owned = context;
        service.Advice = _ => Advised();

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.Find(".ms-advisor-run"));
        await page.Find(".ms-advisor-run").ClickAsync();
        page.WaitForAssertion(() => page.FindAll(".ms-advisor-card").Should().ContainSingle());

        page.Find(".ms-advisor-headline").TextContent.Should()
            .Be("Add this index: saves ~38% of the planned cost of the 20 statements tried, weighted by calls, across 4 statements.");
        page.Find(".ms-advisor-caption").TextContent.Should().Be("An index on public.orders (customer_id)");
        page.Find(".ms-advisor-writes").TextContent.Should().Contain("1,204,331 inserts and updates on public.orders");
        page.Find(".ms-advisor-remedy-title").TextContent.Should().Be("To create it");
        page.Find(".ms-advisor-remedy-code").TextContent.Should().Contain("CREATE INDEX CONCURRENTLY");
        page.FindAll(".ms-advisor-remedy .ms-copy-button").Should().ContainSingle();
        page.Find(".ms-advisor-remedy").TextContent.Should().Contain("Run it yourself, outside the studio");
        page.FindAll(".ms-advisor-card [role=region]").Should().ContainSingle();
        page.FindAll(".ms-advisor-statements tbody tr").Should().HaveCount(2);
        page.FindAll(".ms-advisor-statements a").Select(static x => x.GetAttribute("href")).Should().OnlyContain(static x => x!.Contains("queryid=", StringComparison.Ordinal) && x.Contains("advise=all", StringComparison.Ordinal),
                "Back from the drill-in returns to the panel");
        page.Find(".ms-advisor-skipped").TextContent.Should().Contain("2 writes");
        page.Find(".ms-advisor-ran").TextContent.Should().Contain("in 4.2 s").And.Contain("since the statement checks' window began");
        page.FindAll(".ms-advisor-picker").Should().BeEmpty("the picker is only for a run that names a table");
    }

    [Fact]
    public async Task A_run_naming_a_table_offers_the_picker_and_Try_this_index_sends_the_columns()
    {
        (PostgresComponentContext context, FakeStatements service) = await ContextAsync(
            Shown(ThreeStatements()), address: "studio/statements?advise=public.orders");
        await using PostgresComponentContext owned = context;
        service.Advice = _ => Advised();

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.Find(".ms-advisor-run"));
        await page.Find(".ms-advisor-run").ClickAsync();
        page.WaitForAssertion(() => page.FindAll(".ms-advisor-picker").Should().ContainSingle());

        service.Advised[0].Table.Should().Be("public.orders");
        page.FindAll(".ms-advisor-picker-select").Should().HaveCount(3);
        page.Find(".ms-advisor-try").HasAttribute("disabled").Should().BeTrue();

        await page.FindAll(".ms-advisor-picker-select")[0].ChangeAsync("customer_id");
        await page.Find(".ms-advisor-try").ClickAsync();

        page.WaitForAssertion(() => service.Advised.Should().HaveCount(2));
        service.Advised[1].Columns.Should().Equal("customer_id");
        service.Advised[1].Table.Should().Be("public.orders");
    }

    [Fact]
    public async Task Hypopgs_sentence_is_the_answer_when_it_is_not_there()
    {
        (PostgresComponentContext context, FakeStatements service) = await ContextAsync(Shown(ThreeStatements()), address: "studio/statements?advise=all");
        await using PostgresComponentContext owned = context;
        service.Advice = _ => new IndexAdviceView { Unavailable = HypotheticalIndexAvailability.NotInstalledSentence };

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.Find(".ms-advisor-run"));
        await page.Find(".ms-advisor-run").ClickAsync();

        page.WaitForAssertion(() => page.Find(".ms-advisor-unavailable").TextContent.Should().Contain("hypopg is not installed in this database"));
        page.FindAll(".ms-advisor-card").Should().BeEmpty();
    }

    [Fact]
    public async Task A_failure_is_on_the_panel()
    {
        (PostgresComponentContext context, FakeStatements service) = await ContextAsync(Shown(ThreeStatements()), address: "studio/statements?advise=all");
        await using PostgresComponentContext owned = context;
        service.Advice = _ => throw new InvalidOperationException("the advisor failed");

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.Find(".ms-advisor-run"));
        await page.Find(".ms-advisor-run").ClickAsync();

        page.WaitForAssertion(() => page.Find(".ms-advisor").TextContent.Should().Contain("InvalidOperationException was thrown; event 9238 in the server log says why"));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // UX3-PG-MONITORS-A: the page's anatomy (D55)
    // ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_shells_header_leads_the_page_and_the_lead_is_its_About_word_for_word()
    {
        (PostgresComponentContext context, _) = await ContextAsync(Shown(ThreeStatements()));
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-stmts-table tbody tr").Should().HaveCount(3));

        page.FindAll(".ms-page-head").Should().ContainSingle();
        page.Find(".ms-page-head .ms-page-title").TextContent.Should().Be("Statements");

        IElement about = page.Find(".ms-about");
        about.HasAttribute("hidden").Should().BeTrue("the About is closed until it is asked for");
        about.TextContent.Should().Contain("Where this database's time goes, statement by statement: what pg_stat_statements counts for")
            .And.Contain("over the window the statement checks watched, and the text of each statement as you may read it.");
        page.Find("button.ms-about-toggle").GetAttribute("aria-controls").Should().Be(about.Id);
        page.Find("button.ms-about-toggle").GetAttribute("data-ms-toggle").Should().Be("about:postgres/statements");
        page.FindAll(".ms-stmts-lead").Should().ContainSingle().Which.Closest(".ms-about").Should().NotBeNull("the lead lives only in the About");

        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector("table.ms-stmts-table").Should().NotBeNull("the statements are the main content");
        page.FindAll(".ms-page-head-actions button").Select(static x => x.TextContent.Trim()).Should().Contain("Refresh").And.Contain("Mark");
    }

    [Fact]
    public async Task The_notices_that_change_how_to_read_the_table_stay_on_the_page_outside_any_fold()
    {
        (PostgresComponentContext context, _) = await ContextAsync(Shown(ThreeStatements()));
        await using PostgresComponentContext owned = context;

        var page = context.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-stmts-table tbody tr").Should().HaveCount(3));

        foreach (string selector in new[] { ".ms-stmts-window", ".ms-stmts-caveat", ".ms-stmts-studio" })
        {
            IElement notice = page.Find(selector);
            notice.TextContent.Trim().Should().NotBeEmpty(selector);
            notice.Closest("details, [hidden], [popover], .ms-about").Should().BeNull(selector + " is a notice: visible, never inside a fold or the About");
        }

        // The window is a notice (D55, UX3-POLISH): its first sentence, the period the totals cover, is drawn whole in a plain line of the notice kind - never cut, never inside a details - and the
        // sentence that explains a window the checks have not watched yet is the note beside it.
        IElement window = page.Find(".ms-stmts-window");
        IElement line = window.QuerySelector(":scope > p.ms-line-disclosure-notice")!;
        line.TextContent.Should().StartWith("Each statement's totals since its counters began").And.NotContain("A window appears once", "the explanation is the note's");
        line.TextContent.Should().EndWith(".", "the first sentence stands whole");
        window.QuerySelector(":scope > .ms-hint .ms-hint-popover")!.TextContent.Trim().Should().StartWith("A window appears once the statement checks have run twice").And.EndWith("a run is reused for five minutes.");
        window.QuerySelector(":scope > .ms-hint .ms-hint-button")!.GetAttribute("aria-label").Should().Be("About the window");
    }

    [Fact]
    public async Task A_capability_that_is_off_and_an_extension_that_is_not_loaded_are_notices_outside_any_fold()
    {
        (PostgresComponentContext off, _) = await ContextAsync(
            StatementsView.Refused(DatabaseRefusal.CapabilityOff, PostgresText.Instance.StatementsCapabilityDenial));
        await using PostgresComponentContext ownedOff = off;

        var disabled = off.Render<StatementsPage>();
        disabled.WaitForAssertion(() => disabled.FindAll(".ms-capability-disabled").Should().ContainSingle());
        disabled.Find(".ms-capability-disabled").Closest("details, [hidden], [popover], .ms-about").Should().BeNull();
        disabled.Find(".ms-capability-disabled").TextContent.Should().Contain("PostgresOptions.Capabilities.ViewDatabaseActivity");
        disabled.FindAll("[data-ms-main]").Should().ContainSingle("in every state what stands where the content would be carries the marker (D55 rule 1)")
            .Which.QuerySelector(".ms-capability-disabled").Should().NotBeNull("the capability notice, with its gate paragraph, is the marked element");
        disabled.Find("[data-ms-main] .ms-stmts-gate").TextContent.Should().Contain("ViewDatabaseActivity");

        StatementFacts facts = StatementFacts.Build(
            "default", "default", Now,
            new StatementReadOutcome(StatementReadState.NotPreloaded, Pg17, null) { Platform = DataStudio.Postgres.Services.Health.PostgresPlatform.SelfHosted },
            null, DataStudio.Database.Services.Health.HealthHistoryView.Empty, null, StatementsTestFacts.Tables, null);
        (PostgresComponentContext unloaded, _) = await ContextAsync(Shown(facts));
        await using PostgresComponentContext ownedUnloaded = unloaded;

        var page = unloaded.Render<StatementsPage>();
        page.WaitForAssertion(() => page.FindAll(".ms-stmts-status").Should().ContainSingle());
        page.Find(".ms-stmts-status").Closest("details, [hidden], [popover], .ms-about").Should().BeNull("how to enable the extension is an empty state's notice");
        page.Find(".ms-stmts-status").TextContent.Should().Contain("its library is not loaded");
    }
}
