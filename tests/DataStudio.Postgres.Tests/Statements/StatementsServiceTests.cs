using DataStudio.Database.Services.Database;
using DataStudio.Marten.Tests.Support;
using DataStudio.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Query;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Statements;
using DataStudio.Postgres.Tests.Components;

using static DataStudio.Postgres.Tests.Statements.StatementsTestFacts;

namespace DataStudio.Postgres.Tests.Statements;

/// <summary>
/// The Statements page's per-visitor half (W5-Q1): the activity gate in Database › Sessions' order, with the statement sweep
/// never taken for a visitor short of it; every text masked for its visitor; a group naming a table in a schema they may not
/// see shown without it; the extension's status worded for the platform; the first read audited once per circuit.
/// </summary>
public class StatementsServiceTests
{
    /// <summary>The facts read, counted: a refused visitor must never cause one, and a poll never runs one.</summary>
    private sealed class CountingFacts(StatementFacts facts, StatementFacts? latest = null) : IStatementFacts
    {
        public int Reads { get; private set; }

        public int Lookups { get; private set; }

        public Task<StatementFacts> ReadAsync(ResolvedSource resolved, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(facts);
        }

        public StatementFacts? Latest(ResolvedSource resolved)
        {
            Lookups++;
            return latest;
        }
    }

    /// <summary>Facts a test changes between two reads, or that throw.</summary>
    private sealed class SettableFacts : IStatementFacts
    {
        public required StatementFacts Facts { get; set; }

        public Exception? Throws { get; set; }

        public Task<StatementFacts> ReadAsync(ResolvedSource resolved, CancellationToken cancellationToken = default) =>
            Throws is { } exception ? Task.FromException<StatementFacts>(exception) : Task.FromResult(Facts);

        public StatementFacts? Latest(ResolvedSource resolved) => Throws is { } exception ? throw exception : Facts;
    }

    private static StatementFacts Failed() =>
        StatementFacts.Build("default", "default", Now, null, "SQLSTATE 57014.", HealthHistoryView.Empty, null, StatementsTestFacts.Tables, null);

    private static StatementsService Service(PostgresComponentContext context, IStatementFacts facts, ILogger<StatementsService>? logger = null)
    {
        IServiceProvider services = context.Services;

        return new StatementsService(
            services.GetRequiredService<IStudioSettings>(),
            services.GetRequiredService<StudioCapabilityGuard>(),
            services.GetRequiredService<StudioAuthorization>(),
            ActivatorUtilities.CreateInstance<StudioSourceResolver>(services),
            facts,
            services.GetRequiredService<StudioActionLog>(),
            new StudioLogThrottle(TimeProvider.System),
            logger ?? NullLogger<StatementsService>.Instance);
    }

    private static StatementFacts Some() => Facts(Read(null, Statement(1, "select * from public.orders where id = $1", 10, 100, [Orders])));

    private static readonly StudioScope Scope = new("default", "default", null);

    [Fact]
    public async Task With_ViewDatabaseActivity_off_the_page_says_so_and_reads_nothing()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        CountingFacts facts = new(Some());

        StatementsView view = await Service(context, facts).GetAsync(Scope, TestContext.Current.CancellationToken);

        view.Refusal.Should().Be(DatabaseRefusal.CapabilityOff);
        view.Reason.Should().Be(PostgresText.Instance.StatementsCapabilityDenial).And.Contain("PostgresOptions.Capabilities.ViewDatabaseActivity");
        facts.Reads.Should().Be(0, "a visitor short of the gate never causes a statement sweep");
        context.AuthorizationService.Calls.Should().BeEmpty("nobody is asked who is asking about a capability the process does not have");
    }

    [Fact]
    public async Task Under_ReadOnly_the_page_says_ReadOnly_turned_it_off()
    {
        await using PostgresComponentContext context = new();
        context.WithAllCapabilities();
        context.Options.ReadOnly = true;
        await context.ReadyAsync();
        CountingFacts facts = new(Some());

        StatementsView view = await Service(context, facts).GetAsync(Scope, TestContext.Current.CancellationToken);

        view.Refusal.Should().Be(DatabaseRefusal.ReadOnly);
        view.Reason.Should().Contain("ReadOnly is true");
        facts.Reads.Should().Be(0);
    }

    [Fact]
    public async Task The_write_policy_is_asked_with_the_capability_named_and_no_tenant_and_its_refusal_reads_nothing()
    {
        await using PostgresComponentContext context = new();
        context.WithAllCapabilities();
        context.Options.SourceAuthorizationPolicy = "source";
        context.Options.WriteAuthorizationPolicy = "write";
        context.AuthorizationService.Allow(static resource => resource.Capability is null);
        await context.ReadyAsync();
        CountingFacts facts = new(Some());

        StatementsView view = await Service(context, facts).GetAsync(Scope with { TenantId = "acme" }, TestContext.Current.CancellationToken);

        view.Refusal.Should().Be(DatabaseRefusal.WritePolicy);
        view.Reason.Should().Be(PostgresText.Instance.StatementsWritePolicyDenial);
        facts.Reads.Should().Be(0);
        context.AuthorizationService.Calls.Should().Contain(static x =>
            x.Policy == "write" && x.Resource.Capability == nameof(StudioCapability.ViewDatabaseActivity));
        context.AuthorizationService.Calls.Should().Contain(static x => x.Policy == "source" && x.Resource.Capability == null,
            "the tenant is dropped: a statement belongs to no tenant");
    }

    [Fact]
    public async Task The_store_policy_refuses_the_database_as_a_whole_and_reads_nothing()
    {
        await using PostgresComponentContext context = new();
        context.WithAllCapabilities();
        context.Options.SourceAuthorizationPolicy = "source";
        context.AuthorizationService.Allow(static _ => false);
        await context.ReadyAsync();
        CountingFacts facts = new(Some());

        StatementsView view = await Service(context, facts).GetAsync(Scope, TestContext.Current.CancellationToken);

        view.Refusal.Should().Be(DatabaseRefusal.StorePolicy);
        view.Reason.Should().Be(PostgresText.Instance.StatementsStorePolicyDenial);
        facts.Reads.Should().Be(0);
    }

    /// <summary>
    /// A refusal is event 9450 at Debug and never an audit entry. It names the source and database as the visitor spelt them when the resolver
    /// refused, and by their own names once it resolved them. A source that is not there is no refusal, and no event.
    /// </summary>
    [Fact]
    public async Task A_refusal_is_event_9450_naming_what_was_asked_about_and_is_never_audited()
    {
        StudioScope spelt = new("DEFAULT", "DEFAULT", "acme");

        (await RefusedAsync(spelt, static options => options.Capabilities = new PostgresCapabilities(), static _ => true))
            .Should().Equal("Data Studio did not show the statements of source DEFAULT, database DEFAULT: CapabilityOff");

        (await RefusedAsync(spelt, static options => options.ReadOnly = true, static _ => true))
            .Should().Equal("Data Studio did not show the statements of source DEFAULT, database DEFAULT: ReadOnly");

        (await RefusedAsync(spelt, static _ => { }, static _ => false))
            .Should().Equal("Data Studio did not show the statements of source DEFAULT, database DEFAULT: StorePolicy");

        // The resolver asks by the visitor's spelling and by the names it found; the third question is the page's own.
        int questions = 0;
        (await RefusedAsync(spelt, static _ => { }, _ => ++questions <= 2))
            .Should().Equal("Data Studio did not show the statements of source default, database default: StorePolicy");
        questions.Should().Be(3);

        (await RefusedAsync(spelt, static _ => { }, static resource => resource.Capability is null))
            .Should().Equal("Data Studio did not show the statements of source default, database default: WritePolicy");

        (await RefusedAsync(spelt with { StoreKey = "nowhere" }, static _ => { }, static _ => true)).Should().BeEmpty();

        static async Task<IReadOnlyList<string>> RefusedAsync(StudioScope scope, Action<PostgresOptions> configure, Func<PostgresResource, bool> allow)
        {
            await using PostgresComponentContext context = new();
            context.WithAllCapabilities();
            context.Options.SourceAuthorizationPolicy = "source";
            context.Options.WriteAuthorizationPolicy = "write";
            configure(context.Options);
            await context.ReadyAsync();
            context.AuthorizationService.Allow(allow);

            CapturingLoggerProvider logs = new();
            using ILoggerFactory factory = logs.CreateFactory();
            CountingFacts facts = new(Some());

            StatementsView view = await Service(context, facts, factory.CreateLogger<StatementsService>()).GetAsync(scope, TestContext.Current.CancellationToken);

            view.Refusal.Should().NotBe(DatabaseRefusal.None);
            facts.Reads.Should().Be(0);
            context.Services.GetRequiredService<StudioActionLogService>().GetLatest().Should().BeEmpty();
            logs.Entries.Should().OnlyContain(static x => x.EventId.Id == 9450 && x.Level == LogLevel.Debug);

            return [.. logs.Entries.Select(static x => x.Message)];
        }
    }

    [Fact]
    public async Task Through_the_gate_the_statements_are_read_once_and_the_first_read_is_audited_once_per_circuit()
    {
        await using PostgresComponentContext context = new();
        context.WithAllCapabilities();
        await context.ReadyAsync();
        CountingFacts facts = new(Some());
        StatementsService service = Service(context, facts);

        StatementsView first = await service.GetAsync(Scope, TestContext.Current.CancellationToken);
        await service.GetAsync(Scope, TestContext.Current.CancellationToken);

        first.Refusal.Should().Be(DatabaseRefusal.None);
        first.Rows.Should().ContainSingle();
        first.StudioCost.Should().NotBeNull("the studio's own line is the cost meter's");
        facts.Reads.Should().Be(2);

        Ring(context).Should().ContainSingle("a page that polls adds no entry for the same outcome")
            .Which.Capability.Should().Be(nameof(StudioCapability.ViewDatabaseActivity));
    }

    private static IReadOnlyList<StudioActionLogEntry> Ring(PostgresComponentContext context) =>
        context.Services.GetRequiredService<StudioActionLogService>().GetLatest();

    /// <summary>The sweep says a read that failed as a state of its facts; what it cannot say, such as a source that is gone, it throws.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_read_that_fails_is_audited_once_until_one_succeeds(bool throws)
    {
        await using PostgresComponentContext context = new();
        context.WithAllCapabilities();
        await context.ReadyAsync();
        SettableFacts facts = new() { Throws = throws ? new InvalidOperationException("S3NT1NEL") : null, Facts = Failed() };
        StatementsService service = Service(context, facts);

        StatementsView view = await service.GetAsync(Scope, TestContext.Current.CancellationToken);
        await service.GetLatestAsync(Scope, TestContext.Current.CancellationToken);
        StatementPlanView plan = await service.PlanAsync(Scope, 1, TestContext.Current.CancellationToken);
        await service.WhatIfAsync(Scope, 1, new HypotheticalIndex { Key = "orders_id", Table = "public.orders", Definition = "create index on public.orders (id)", Caption = "an index on public.orders (id)" }, TestContext.Current.CancellationToken);

        StudioActionLogEntry failed = Ring(context).Should().ContainSingle("the page's polls and its drill-in read the same facts").Subject;
        failed.Outcome.Should().Be(StudioActionOutcome.Failed);
        failed.Action.Should().Be(StatementsService.Action);
        failed.Target.Should().Be(StatementsService.Target);
        failed.Capability.Should().Be(nameof(StudioCapability.ViewDatabaseActivity));
        failed.Message.Should().Be(throws ? view.Reason : view.Status).And.Be(throws ? plan.Reason : plan.NoPlan).And.NotContain("S3NT1NEL");

        facts.Throws = null;
        facts.Facts = Some();
        await service.GetAsync(Scope, TestContext.Current.CancellationToken);

        Ring(context).Select(static x => x.Outcome).Should().BeEquivalentTo([StudioActionOutcome.Succeeded, StudioActionOutcome.Failed]);
    }

    [Fact]
    public async Task A_server_without_the_extension_is_no_failed_read()
    {
        await using PostgresComponentContext context = new();
        context.WithAllCapabilities();
        await context.ReadyAsync();
        CountingFacts facts = new(StatementFacts.Build(
            "default", "default", Now,
            new StatementReadOutcome(StatementReadState.NotInstalled, new StatementExtension(170011, null, null), null),
            null, HealthHistoryView.Empty, null, StatementsTestFacts.Tables, null));

        StatementsView view = await Service(context, facts).GetAsync(Scope, TestContext.Current.CancellationToken);

        view.State.Should().Be(StatementsState.NotInstalled);
        Ring(context).Should().BeEmpty("there was no statement to read");
    }

    [Fact]
    public void A_text_is_masked_for_its_visitor_and_withheld_when_their_mask_cannot_be_read()
    {
        StatementsService service = new(PostgresSettings.Of(Microsoft.Extensions.Options.Options.Create(new PostgresOptions())),
            null!, null!, null!, null!, null!, new StudioLogThrottle(TimeProvider.System), NullLogger<StatementsService>.Instance);

        StatementFacts facts = Facts(Read(
            null,
            Statement(1, "select s.amount from hr.salaries s where s.id = $1", 10, 100, [Salaries]),
            Statement(2, "copy (select 'secret') to stdout", 1, 50)));

        StatementsView withheld = service.Show(facts, gate: null);
        withheld.TextsWithheld.Should().Be(StatementsService.TextsUnchecked);
        withheld.Rows.Single(static x => x.QueryId == 1).Text.Should().BeNull();
        withheld.Rows.Single(static x => x.QueryId == 1).TextNote.Should().Be(SessionQueryText.SchemasUncheckedNote);
        withheld.Rows.Single(static x => x.QueryId == 1).GroupLabel.Should().Be("select · a table in a schema you may not see",
            "a gated table is never named when the gate cannot be read");
        withheld.Rows.Single(static x => x.QueryId == 2).TextNote.Should().Be(StatementReads.WithheldUtility);

        DatabaseGateRead hrWithheld = new(
            new DatabaseGate(
                ["public"],
                [new CatalogSchema("public", true, false), new CatalogSchema("hr", true, false)],
                ["public"],
                capabilityEnabled: true,
                readOnly: false,
                authorized: true,
                new DatabaseObjectClassifier([]),
                PostgresText.Instance,
                PostgresEngine.ForRole()),
            DatabaseRefusal.None,
            null);

        StatementRowView masked = service.Show(facts, hrWithheld).Rows.Single(static x => x.QueryId == 1);
        masked.Text.Should().Be("select s.amount from ‹withheld›.salaries s where s.id = $1");
        masked.GroupLabel.Should().Be("select · a table in a schema you may not see");
        masked.GroupKey.Should().Be("select|withheld");
    }

    [Fact]
    public void A_statement_with_no_group_says_whether_its_text_was_read()
    {
        StatementsService service = new(PostgresSettings.Of(Microsoft.Extensions.Options.Options.Create(new PostgresOptions())),
            null!, null!, null!, null!, null!, new StudioLogThrottle(TimeProvider.System), NullLogger<StatementsService>.Instance);

        StatementsView view = service.Show(Facts(Read(null, Statement(1, "(select 1) union (select 2)", 1, 2), Statement(2, null, 1, 1))), gate: null);

        view.Rows.Single(static x => x.QueryId == 1).GroupLabel.Should().Be("not grouped");
        view.Rows.Single(static x => x.QueryId == 2).GroupLabel.Should().Be("its text was not read");
        view.Rows.Single(static x => x.QueryId == 2).TextNote.Should().Be(StatementsService.TextNotReturned);
    }

    [Theory]
    [InlineData(PostgresPlatformKind.SelfHosted, "postgresql.conf", "a superuser can run CREATE EXTENSION pg_stat_statements")]
    [InlineData(PostgresPlatformKind.AmazonAurora, "is \"typically\" loaded already, in AWS's word", "the master user (a member of rds_superuser) can run CREATE EXTENSION pg_stat_statements")]
    public void The_extensions_status_names_who_can_fix_it_on_this_platform(PostgresPlatformKind kind, string where, string who)
    {
        StatementFacts facts = StatementFacts.Build(
            "default", "default", Now,
            new StatementReadOutcome(StatementReadState.NotInstalled, new StatementExtension(170011, null, null), null) { Platform = new PostgresPlatform(kind, null) },
            null, HealthHistoryView.Empty, null, StatementsTestFacts.Tables, null);

        string status = StatementsService.Status(facts, PostgresText.Instance)!;

        status.Should().StartWith("pg_stat_statements is not installed in this database").And.Contain(where).And.Contain(who);
        status.Should().NotContain("GRANT", "a grant is named in words, never as a statement to paste");
    }

    [Fact]
    public void A_status_names_the_sources_own_role_in_the_modules_words()
    {
        StatementFacts nothing = StatementFacts.Build(
            "default", "default", Now,
            new StatementReadOutcome(StatementReadState.NothingRecorded, Pg17, null), null, HealthHistoryView.Empty, null, StatementsTestFacts.Tables, null);

        StatementsService.Status(nothing, PostgresText.Instance).Should().Contain("of the data source's own role");
        StatementsService.Status(Facts(Read(null)), PostgresText.Instance).Should().BeNull("it read");
    }

    [Fact]
    public void The_window_is_said_as_watched_or_as_since_the_counters_began()
    {
        StatementFacts since = Facts(Read(null, Statement(1, "select 1", 1, 1)));
        StatementsService.WindowText(since).Should().StartWith("Each statement's totals since its counters began")
            .And.Contain("A window appears once the statement checks have run twice");

        StatementFacts watched = Facts(
            Read(2_000, Statement(1, "select 1", 20, 2_000)),
            History(StatementsTestFacts.Sample(TimeSpan.FromMinutes(25), 1_000, (1, 10, 1_000)), StatementsTestFacts.Sample(TimeSpan.Zero, 2_000, (1, 20, 2_000))));

        StatementsService.WindowText(watched).Should().StartWith("Over the last 25 min the statement checks watched (2026-10-26 11:35:00 UTC to 2026-10-26 12:00:00 UTC)");

        // UX3-POLISH: the page draws the first sentence as the notice and the explanation as its note: together they are the text as it always was, word for word.
        StatementsService.WindowLead(since).Should().StartWith("Each statement's totals since its counters began").And.EndWith(".", "the lead ends at its own sentence")
            .And.NotContain("A window appears once");
        StatementsService.WindowNote(since).Should().StartWith("A window appears once the statement checks have run twice");
        StatementsService.WindowText(since).Should().Be(StatementsService.WindowLead(since) + " " + StatementsService.WindowNote(since));
        StatementsService.WindowNote(watched).Should().BeNull("a window the checks watched needs no explanation");
        StatementsService.WindowText(watched).Should().Be(StatementsService.WindowLead(watched));
    }

    /// <summary>
    /// W5-Q1-fix F6: the page's poll shows the last statement sweep that finished and never runs one - a sweep plans T02's
    /// statements, and a tab left open must not do that every five minutes on nobody's behalf - behind the same gate.
    /// </summary>
    [Fact]
    public async Task A_poll_shows_the_last_sweep_and_never_runs_one()
    {
        await using PostgresComponentContext context = new();
        context.WithAllCapabilities();
        await context.ReadyAsync();

        CountingFacts none = new(Some(), latest: null);
        StatementsView notRun = await Service(context, none).GetLatestAsync(Scope, TestContext.Current.CancellationToken);

        notRun.Refusal.Should().Be(DatabaseRefusal.None);
        notRun.State.Should().Be(StatementsState.NotRun);
        notRun.Status.Should().Be(StatementsService.NotRun);
        notRun.Rows.Should().BeEmpty();
        notRun.StudioCost.Should().NotBeNull("the studio's own line is the meter's, read or not");
        (none.Reads, none.Lookups).Should().Be((0, 1), "a poll is a lookup, never a sweep");

        CountingFacts some = new(Some(), latest: Some());
        StatementsView shown = await Service(context, some).GetLatestAsync(Scope, TestContext.Current.CancellationToken);

        shown.State.Should().Be(StatementsState.Read);
        shown.Rows.Should().ContainSingle();
        (some.Reads, some.Lookups).Should().Be((0, 1));
    }

    [Fact]
    public async Task A_poll_is_gated_as_the_load_is_and_looks_nothing_up_for_a_refused_visitor()
    {
        await using PostgresComponentContext context = await new PostgresComponentContext().ReadyAsync();
        CountingFacts facts = new(Some(), latest: Some());

        StatementsView view = await Service(context, facts).GetLatestAsync(Scope, TestContext.Current.CancellationToken);

        view.Refusal.Should().Be(DatabaseRefusal.CapabilityOff);
        (facts.Reads, facts.Lookups).Should().Be((0, 0));
    }

    /// <summary>
    /// W5-Q1-fix F2: which of the studio's own statements the page can list depends on the role each read runs as - with
    /// SqlConsoleRole set, the reads it narrows are not among them and the rest are, when they rank; with none set, all of them
    /// are, when they rank. Never "none is left out": only the statements kept are listed.
    /// </summary>
    [Fact]
    public void The_studio_line_says_which_of_the_studios_reads_this_page_can_list()
    {
        StatementsService Of(string? role) => new(
            PostgresSettings.Of(Microsoft.Extensions.Options.Options.Create(new PostgresOptions { SqlConsoleRole = role })),
            null!, null!, null!, null!, null!, new StudioLogThrottle(TimeProvider.System), NullLogger<StatementsService>.Instance);

        string narrowed = Of("studio_reader").StudioCostText();
        narrowed.Should().Contain("SqlConsoleRole is studio_reader. " + PostgresText.Instance.StatementsStudioRoles);
        PostgresText.Instance.StatementsStudioRoles.Should().Contain("but these reads of pg_stat_statements runs as it")
            .And.Contain("when they rank among the ones kept");

        string none = Of(null).StudioCostText();
        none.Should().Contain("With no SqlConsoleRole set, every statement the studio runs here runs as the data source's own role")
            .And.Contain("when they rank among the ones kept, and not otherwise");

        foreach (string line in new[] { narrowed, none })
        {
            line.Should().NotContain("none is left out").And.NotContain("only its reads of pg_stat_statements are listed");
        }
    }

    /// <summary>W5-Q1-fix F1: on pg_stat_statements 1.8 a statement's nested runs are in its row, and the caveat says so.</summary>
    [Fact]
    public void The_caveat_says_what_a_statement_a_function_runs_counts_as_for_the_installed_version()
    {
        StatementRead read = Read(null, Statement(1, "select 1", 1, 1));

        StatementsService.Caveat(Facts(read), PostgresText.Instance).Should()
            .Contain("Top-level statements only").And.Contain("with the most execution time per second since their counters began");

        StatementFacts old = StatementFacts.Build(
            "default", "default", Now, Outcome(read with { Extension = new StatementExtension(140000, "public", "1.8") }), null,
            HealthHistoryView.Empty, null, StatementsTestFacts.Tables, PostgresStatementClassifier.Instance);

        old.FoldsNested.Should().BeTrue();
        StatementsService.Caveat(old, PostgresText.Instance).Should()
            .Contain("pg_stat_statements 1.8 has no toplevel column, so a statement a function runs is summed into its own row")
            .And.NotContain("Top-level statements only");
    }
}
