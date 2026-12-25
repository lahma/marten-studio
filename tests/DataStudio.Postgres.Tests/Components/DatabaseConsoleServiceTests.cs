using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// The kit's console service (P205A, D51) with a fake engine, so that the gate - its order, its audit, its log - is held once, for every
/// module: the capability, the source policy, the write policy, the engine's refusal before the run, the advisory guard, and the run. Each outcome
/// is audited once, and a visitor refused as a visitor never reaches the engine.
/// </summary>
public class DatabaseConsoleServiceTests
{
    private static readonly StudioScope Scope = new("default", "default", null);

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static ConsoleOutcome Rows(int count) =>
        new(
            [new SqlResultColumn("n", "int4")],
            [.. Enumerable.Range(0, count).Select(static x => (IReadOnlyList<SqlCell>) [new SqlCell(x.ToString(System.Globalization.CultureInfo.InvariantCulture), SqlCellKind.Number, false, 1)])],
            false,
            TimeSpan.FromMilliseconds(4),
            [],
            null);

    private static (DatabaseConsoleService Service, FakeEngine Engine, CapturingLogger Log) Create(PostgresComponentContext context, FakeEngine? engine = null)
    {
        engine ??= new FakeEngine();
        CapturingLogger log = new();

        DatabaseConsoleService service = new(
            ActivatorUtilities.CreateInstance<StudioSourceResolver>(context.Services),
            context.Services.GetRequiredService<StudioCapabilityGuard>(),
            context.Services.GetRequiredService<StudioActionLog>(),
            context.Services.GetRequiredService<IDatabaseSettings>(),
            engine,
            log,
            context.Services.GetRequiredService<AuthenticationStateProvider>());

        return (service, engine, log);
    }

    private static IReadOnlyList<StudioActionLogEntry> Ring(PostgresComponentContext context) =>
        context.Services.GetRequiredService<StudioActionLogService>().GetLatest();

    private static async Task<PostgresComponentContext> ReadyAsync(Action<PostgresComponentContext>? configure = null)
    {
        PostgresComponentContext context = new();
        context.WithAllCapabilities();
        configure?.Invoke(context);

        return await context.ReadyAsync();
    }

    [Fact]
    public async Task A_run_is_the_capability_then_the_scope_then_the_engines_refusal_then_the_guard_then_the_statement()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        (DatabaseConsoleService service, FakeEngine engine, CapturingLogger log) = Create(context);
        engine.Outcome = Rows(2);

        SqlConsoleResult result = await service.RunSqlAsync(Scope with { TenantId = "acme" }, new SqlConsoleRequest("select 1"), Token);

        engine.Calls.Should().Equal("refuse", "check", "run");
        result.Succeeded.Should().BeTrue();
        result.Rows.Should().HaveCount(2);
        result.RowLimit.Should().Be(context.Options.MaxSqlConsoleRows);
        engine.Ran.Should().ContainSingle().Which.Should().Be(new ConsoleStatement("select 1", "select 1", SqlExplain.None, null));
        engine.Limits.Should().ContainSingle().Which.Cells.Should().Be(ConsoleCellCaps.Default);

        StudioActionLogEntry entry = Ring(context).Should().ContainSingle().Subject;
        entry.Action.Should().Be(DatabaseConsoleService.RunSqlAction);
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Capability.Should().Be(nameof(StudioCapability.RunSql));
        entry.Message.Should().Be("2 rows in 4 ms");
        entry.Scope!.Value.Should().BeOfType<DatabaseAuditScope>().Which.TenantId.Should().BeNull("nothing narrows a typed statement to a tenant: the console is audited for the database as a whole");

        log.Events.Should().Equal(9204);
    }

    [Fact]
    public async Task A_visitor_the_capability_refuses_never_reaches_the_engine()
    {
        await using PostgresComponentContext context = await ReadyAsync(static x => x.Options.Capabilities.RunSql = false);
        (DatabaseConsoleService service, FakeEngine engine, CapturingLogger log) = Create(context);

        Func<Task> run = () => service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1"), Token);

        await run.Should().ThrowAsync<StudioCapabilityDeniedException>();

        engine.Calls.Should().BeEmpty("the refusal comes first; the engine's own refusal is not told to a visitor who may not run SQL");
        Ring(context).Should().ContainSingle(static x => x.Outcome == StudioActionOutcome.Refused && x.Action == DatabaseConsoleService.RunSqlAction && x.Capability == nameof(StudioCapability.RunSql));
        log.Events.Should().Equal(9205);
    }

    [Fact]
    public async Task ReadOnly_refuses_before_the_engine_is_asked_anything()
    {
        await using PostgresComponentContext context = await ReadyAsync(static x => x.Options.ReadOnly = true);
        (DatabaseConsoleService service, FakeEngine engine, _) = Create(context);

        Func<Task> run = () => service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1"), Token);

        await run.Should().ThrowAsync<StudioCapabilityDeniedException>();

        engine.Calls.Should().BeEmpty();
        Ring(context).Should().ContainSingle(static x => x.Outcome == StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task The_source_policy_refusing_the_scope_stops_the_run_before_the_engine()
    {
        await using PostgresComponentContext context = await ReadyAsync(static x => x.Options.SourceAuthorizationPolicy = "source-policy");
        context.AuthorizationService.Allow(static _ => false);
        (DatabaseConsoleService service, FakeEngine engine, CapturingLogger log) = Create(context);

        Func<Task> run = () => service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1"), Token);

        await run.Should().ThrowAsync<StudioNotAuthorizedException>();

        engine.Calls.Should().BeEmpty();
        Ring(context).Should().ContainSingle(static x => x.Outcome == StudioActionOutcome.Refused && x.Action == DatabaseConsoleService.RunSqlAction);
        log.Events.Should().Equal(9205);
    }

    [Fact]
    public async Task A_write_policy_that_refuses_the_visitor_is_asked_for_the_database_as_a_whole_and_stops_the_run()
    {
        await using PostgresComponentContext context = await ReadyAsync(static x => x.Options.WriteAuthorizationPolicy = "write-policy");

        // The source policy passes and the write policy - the one asked with RunSql on the resource - does not.
        context.AuthorizationService.Allow(static resource => resource.Capability is null);
        (DatabaseConsoleService service, FakeEngine engine, _) = Create(context);

        Func<Task> run = () => service.RunSqlAsync(Scope with { TenantId = "acme" }, new SqlConsoleRequest("select 1"), Token);

        StudioNotAuthorizedException refused = (await run.Should().ThrowAsync<StudioNotAuthorizedException>()).Which;

        refused.Scope.TenantId.Should().BeNull();
        engine.Calls.Should().BeEmpty();
        Ring(context).Should().ContainSingle(static x => x.Outcome == StudioActionOutcome.Refused && x.Action == DatabaseConsoleService.RunSqlAction);
    }

    /// <summary>
    /// Task hvtb: event 9203 names the policy that refused, whichever it was and whether it refused the visitor's spelling of the source or its registered name; it named the write policy for every
    /// refusal. With no write policy the source policy answers for a write too, and is the one named.
    /// </summary>
    [Theory]
    [InlineData(true, "write-policy", "source-policy")]
    [InlineData(false, "write-policy", "write-policy")]
    [InlineData(false, null, "source-policy")]
    public async Task Event_9203_names_the_policy_that_refused_the_run(bool sourcePolicyRefuses, string? writePolicy, string expected)
    {
        foreach (string spelled in new[] { "default", "DEFAULT" })
        {
            CapturingLoggerProvider logs = new();
            await using PostgresComponentContext context = await ReadyAsync(x =>
            {
                x.Options.SourceAuthorizationPolicy = "source-policy";
                x.Options.WriteAuthorizationPolicy = writePolicy;
                x.Services.AddLogging(builder => builder.AddProvider(logs));
            });

            context.AuthorizationService.Allow(resource => resource.SourceName != "default" || sourcePolicyRefuses != (resource.Capability is null));
            (DatabaseConsoleService service, FakeEngine engine, _) = Create(context);

            Func<Task> run = () => service.RunSqlAsync(Scope with { StoreKey = spelled }, new SqlConsoleRequest("select 1"), Token);

            await run.Should().ThrowAsync<StudioNotAuthorizedException>();

            engine.Calls.Should().BeEmpty();
            logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9203).Which.Message.Should().EndWith("by policy " + expected);
        }
    }

    /// <summary>Packet 960-H, decision 6: a write policy whose handler throws is the refusal above - refused before the engine, audited as one, nothing ran.</summary>
    [Fact]
    public async Task A_write_policy_that_throws_is_a_refusal_before_the_engine_and_audited_as_one()
    {
        await using PostgresComponentContext context = await ReadyAsync(static x => x.Options.WriteAuthorizationPolicy = "write-policy");
        context.AuthorizationService.Allow(static resource => resource.Capability is null
            ? true
            : throw new InvalidOperationException("SENTINEL-console-handler-secret"));
        (DatabaseConsoleService service, FakeEngine engine, CapturingLogger log) = Create(context);

        Func<Task> run = () => service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1"), Token);

        StudioNotAuthorizedException refused = (await run.Should().ThrowAsync<StudioNotAuthorizedException>()).Which;

        refused.Message.Should().NotContain("SENTINEL");
        engine.Calls.Should().BeEmpty("nothing ran");
        Ring(context).Should().ContainSingle(static x => x.Outcome == StudioActionOutcome.Refused && x.Action == DatabaseConsoleService.RunSqlAction)
            .Which.Message.Should().NotContain("SENTINEL");
        log.Events.Should().Equal(9205);
    }

    [Fact]
    public async Task The_engines_refusal_before_the_run_is_audited_and_logged_under_the_scope_and_neither_the_guard_nor_the_run_follows()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        FakeEngine engine = new() { Refusal = new ConsoleRefusal("LibraryTooOld", "This engine's library is too old to be trusted with a typed statement.") };
        (DatabaseConsoleService service, _, CapturingLogger log) = Create(context, engine);

        SqlConsoleResult result = await service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1"), Token);

        result.Rejection.Should().NotBeNull();
        result.Rejection!.Reason.Should().Be("LibraryTooOld");
        result.Rejection.Message.Should().Be(engine.Refusal.Message);
        result.Succeeded.Should().BeFalse();

        engine.Calls.Should().Equal("refuse");

        StudioActionLogEntry entry = Ring(context).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused, "the engine's own refusal before the run is the studio's guard saying no");
        entry.Message.Should().Be(engine.Refusal.Message);
        entry.Capability.Should().Be(nameof(StudioCapability.RunSql));
        log.Events.Should().Equal(9205);
        log.Messages.Should().ContainSingle().Which.Should().Contain("LibraryTooOld");
    }

    [Fact]
    public async Task The_advisory_guards_refusal_is_a_value_audited_once_and_the_run_does_not_follow()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        FakeEngine engine = new() { Guard = new ConsoleGuardResult(false, "DisallowedStatement", "Only reads are run here.", "delete", 0) };
        (DatabaseConsoleService service, _, CapturingLogger log) = Create(context, engine);

        SqlConsoleResult result = await service.RunSqlAsync(Scope, new SqlConsoleRequest("delete from t"), Token);

        result.Rejection.Should().Be(new SqlRejection("DisallowedStatement", "Only reads are run here.", "delete", 0));
        engine.Calls.Should().Equal("refuse", "check");

        Ring(context).Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused, "the advisory guard is the studio's own");
        log.Events.Should().Equal(9205);
        log.Messages.Should().ContainSingle().Which.Should().Contain("DisallowedStatement", "a run logs the guard's own name for its refusal");
    }

    [Fact]
    public async Task An_Explain_button_on_an_EXPLAIN_is_refused_with_the_modules_words_and_sends_the_wrapped_statement_otherwise()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        FakeEngine engine = new() { Guard = new ConsoleGuardResult(true, string.Empty, string.Empty, "explain", 0, IsExplain: true) };
        (DatabaseConsoleService service, _, _) = Create(context, engine);

        SqlConsoleResult refused = await service.RunSqlAsync(Scope, new SqlConsoleRequest("explain select 1") { Explain = SqlExplain.Plan }, Token);

        refused.Rejection!.Reason.Should().Be(DatabaseConsoleService.AlreadyExplainReason);
        refused.Rejection.Message.Should().Be(context.Services.GetRequiredService<IDatabaseSettings>().Text.ConsoleAlreadyExplain);
        engine.Ran.Should().BeEmpty();

        // As typed, the same statement runs.
        engine.Outcome = Rows(1);
        (await service.RunSqlAsync(Scope, new SqlConsoleRequest("explain select 1"), Token)).Succeeded.Should().BeTrue();

        // And a statement that is not an EXPLAIN is sent as the engine wraps it, which is what the audit records.
        engine.Guard = new ConsoleGuardResult(true, string.Empty, string.Empty, "select", 0);
        await service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1") { Explain = SqlExplain.Plan }, Token);

        engine.Ran.Should().HaveCount(2);
        engine.Ran[1].Should().Be(new ConsoleStatement("select 1", "wrapped: select 1", SqlExplain.Plan, null));
        Ring(context).Should().Contain(static x => x.Target == "wrapped: select 1");
    }

    [Fact]
    public async Task An_error_the_statement_caused_is_audited_once_as_a_failure_with_its_code_and_message()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        FakeEngine engine = new() { Outcome = new ConsoleOutcome([], [], false, TimeSpan.FromMilliseconds(1), [], new SqlError("42601", "syntax error", 8, null, null)) };
        (DatabaseConsoleService service, _, CapturingLogger log) = Create(context, engine);

        SqlConsoleResult result = await service.RunSqlAsync(Scope, new SqlConsoleRequest("select from"), Token);

        result.Error.Should().NotBeNull();
        result.Succeeded.Should().BeFalse();
        result.ConnectionFailed.Should().BeFalse("the engine answered the statement: the editor's box is what was refused");

        StudioActionLogEntry entry = Ring(context).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed, "the statement ran and the database rejected it");
        entry.Message.Should().Be("42601: syntax error");
        log.Events.Should().Equal(9205);
    }

    [Fact]
    public async Task A_connection_that_failed_is_audited_once_with_what_the_engine_said_and_nothing_ran()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        FakeEngine engine = new()
        {
            Outcome = new ConsoleOutcome([], [], false, TimeSpan.Zero, ["a notice"], new SqlError("08006", "no route to host", 0, null, null)) { ConnectionFailed = true },
        };
        (DatabaseConsoleService service, _, CapturingLogger log) = Create(context, engine);

        SqlConsoleResult result = await service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1"), Token);

        result.Error!.SqlState.Should().Be("08006");
        result.ConnectionFailed.Should().BeTrue("the editor reads it to leave its box unmarked: nothing ran");
        result.Notices.Should().Equal("a notice");
        result.Duration.Should().Be(TimeSpan.Zero);

        Ring(context).Should().ContainSingle().Which.Should().Match<StudioActionLogEntry>(static x => x.Message == "no route to host" && x.Outcome == StudioActionOutcome.Failed);
        log.Events.Should().Equal(9205);
    }

    [Fact]
    public async Task A_cancelled_run_is_audited_once_as_cancelled_and_cancels()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        FakeEngine engine = new() { Throws = new OperationCanceledException() };
        (DatabaseConsoleService service, _, CapturingLogger log) = Create(context, engine);

        Func<Task> run = () => service.RunSqlAsync(Scope, new SqlConsoleRequest("select pg_sleep(60)"), Token);

        await run.Should().ThrowAsync<OperationCanceledException>();

        StudioActionLogEntry entry = Ring(context).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed, "a cancelled run was attempted");
        entry.Message.Should().Be("cancelled");
        log.Events.Should().BeEmpty("a cancelled run is audited, as it always was, and not logged");
    }

    [Fact]
    public async Task A_what_if_asks_the_same_gate_and_gets_every_refusal_back_as_a_value()
    {
        await using PostgresComponentContext context = await ReadyAsync(static x => x.Options.Capabilities.RunSql = false);
        (DatabaseConsoleService service, FakeEngine engine, _) = Create(context);

        ConsoleAdmission admission = await service.AdmitAsync(
            Scope, "select 1", "RunSql what-if", "select 1", "select 1", "someone", refuseExplain: true, refusalsAsValues: true, Token);

        admission.Kind.Should().Be(ConsoleAdmissionKind.CapabilityDenied);
        admission.Denial.Should().BeOfType<StudioCapabilityDeniedException>();
        engine.Calls.Should().BeEmpty();
        Ring(context).Should().ContainSingle().Which.Action.Should().Be("RunSql what-if");
    }

    [Fact]
    public async Task A_plan_that_comes_back_past_the_bound_is_not_drawn_and_says_so()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        ConsolePlanNode[] deep = [.. Enumerable.Range(1, ConsolePlanTree.MaxDepth + 1).Select(static x => new ConsolePlanNode(x, x - 1, "SCAN " + x.ToString(System.Globalization.CultureInfo.InvariantCulture)))];
        FakeEngine engine = new() { Outcome = Rows(0) with { PlanTree = deep } };
        (DatabaseConsoleService service, _, _) = Create(context, engine);

        SqlConsoleResult result = await service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1"), Token);

        result.PlanTree.Should().BeNull();
        result.HasPlan.Should().BeFalse();
        result.PlanUnavailable.Should().Be(context.Services.GetRequiredService<IDatabaseSettings>().Text.ConsolePlanTooLarge);
    }

    [Fact]
    public async Task A_connection_failure_the_engine_reports_with_no_error_is_still_audited_as_a_failure_and_never_as_a_success_of_no_rows()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        FakeEngine engine = new() { Outcome = new ConsoleOutcome([], [], false, TimeSpan.Zero, [], null) { ConnectionFailed = true } };
        (DatabaseConsoleService service, _, CapturingLogger log) = Create(context, engine);

        SqlConsoleResult result = await service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1"), Token);

        result.Succeeded.Should().BeFalse();
        result.ConnectionFailed.Should().BeTrue();
        result.Error!.MessageText.Should().Be(DatabaseConsoleService.ConnectionFailedMessage);
        StudioActionLogEntry entry = Ring(context).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed);
        entry.Message.Should().Be(DatabaseConsoleService.ConnectionFailedMessage);
        log.Events.Should().Equal(9205);
    }

    [Fact]
    public async Task A_plan_tree_with_no_line_is_no_plan_so_the_grid_and_export_are_kept()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        FakeEngine engine = new() { Outcome = Rows(0) with { PlanTree = [] } };
        (DatabaseConsoleService service, _, _) = Create(context, engine);

        SqlConsoleResult result = await service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1"), Token);

        result.PlanTree.Should().BeNull();
        result.HasPlan.Should().BeFalse();
        result.PlanUnavailable.Should().BeNull("nothing was too large: there was no plan");
        new SqlConsoleResult([], [], false, 1, TimeSpan.Zero, [], null, null) { PlanTree = [] }.HasPlan.Should().BeFalse();
    }

    [Fact]
    public async Task A_plan_whose_lines_form_no_tree_says_so_and_is_not_called_too_large()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        FakeEngine engine = new() { Outcome = Rows(0) with { PlanTree = [new ConsolePlanNode(1, 2, "a"), new ConsolePlanNode(2, 1, "b")] } };
        (DatabaseConsoleService service, _, _) = Create(context, engine);

        SqlConsoleResult result = await service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1"), Token);

        result.PlanTree.Should().BeNull();
        result.HasPlan.Should().BeFalse();
        IDatabaseSettings settings = context.Services.GetRequiredService<IDatabaseSettings>();
        result.PlanUnavailable.Should().Be(settings.Text.ConsolePlanNotATree).And.NotBe(settings.Text.ConsolePlanTooLarge);
    }

    [Fact]
    public async Task A_statement_the_engines_session_refused_is_answered_and_audited_as_the_guards_refusal()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        SqlRejection refused = new("Reaches", "this would write", "f", 7);
        FakeEngine engine = new() { Outcome = Rows(0) with { Rejection = refused } };
        (DatabaseConsoleService service, _, CapturingLogger log) = Create(context, engine);

        SqlConsoleResult result = await service.RunSqlAsync(Scope, new SqlConsoleRequest("select f()"), Token);

        result.Succeeded.Should().BeFalse();
        result.Rejection.Should().Be(refused);
        result.Columns.Should().BeEmpty();

        StudioActionLogEntry entry = Ring(context).Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Message.Should().Be("this would write");
        log.Events.Should().Equal(9205);
    }

    [Fact]
    public async Task What_the_statement_read_and_a_plan_beside_its_rows_reach_the_result()
    {
        await using PostgresComponentContext context = await ReadyAsync();
        ConsoleReads reads = new("3 fetches", "Records per table", "Table", "Sequential", "Indexed", [new ConsoleTableReads("t", 1, 2)]);
        FakeEngine engine = new() { Outcome = Rows(2) with { PlanTree = [new ConsolePlanNode(1, 0, "a")], PlanBesideRows = true, PlanCut = true, Reads = reads } };
        (DatabaseConsoleService service, _, _) = Create(context, engine);

        SqlConsoleResult result = await service.RunSqlAsync(Scope, new SqlConsoleRequest("select 1"), Token);

        result.Reads.Should().BeSameAs(reads);
        result.PlanTree.Should().ContainSingle();
        result.PlanCut.Should().BeTrue();
        result.PlanBesideRows.Should().BeTrue();
        result.HasPlan.Should().BeFalse("the rows are the answer, and the plan waits on its own tab");
        result.Rows.Should().HaveCount(2);
    }

    /// <summary>An engine that answers what a test tells it to, and says what it was asked, in order.</summary>
    private sealed class FakeEngine : IDatabaseConsoleEngine
    {
        public List<string> Calls { get; } = [];

        public List<ConsoleStatement> Ran { get; } = [];

        public List<ConsoleLimits> Limits { get; } = [];

        public ConsoleRefusal? Refusal { get; init; }

        public ConsoleGuardResult Guard { get; set; } = new(true, string.Empty, string.Empty, "select", 0);

        public ConsoleOutcome Outcome { get; set; } = new([], [], false, TimeSpan.Zero, [], null);

        public Exception? Throws { get; init; }

        public ConsoleExplainModes ExplainModes => ConsoleExplainModes.Plan;

        public bool HasNotices => false;

        public IReadOnlyList<(string Title, string Snippet, string? Alias)> Examples => [];

        public ConsoleGuardResult Check(string? statement)
        {
            Calls.Add("check");
            return Guard;
        }

        public ConsoleSent Wrap(string statement, SqlExplain explain) =>
            explain == SqlExplain.None ? new ConsoleSent(statement, 0) : new ConsoleSent("wrapped: " + statement, "wrapped: ".Length);

        public ConsoleRefusal? RefuseBeforeRun()
        {
            Calls.Add("refuse");
            return Refusal;
        }

        public Task<ConsoleOutcome> RunAsync(ResolvedSource resolved, ConsoleStatement statement, ConsoleLimits limits, CancellationToken cancellationToken)
        {
            Calls.Add("run");
            Ran.Add(statement);
            Limits.Add(limits);

            return Throws is { } failure ? Task.FromException<ConsoleOutcome>(failure) : Task.FromResult(Outcome);
        }

        public string? DescribeError(SqlError error, TimeSpan timeout, DatabaseText text) => null;

        public int ErrorOffset(SqlError error, ConsoleSent sent) => -1;
    }

    /// <summary>The events and rendered messages a logger was given.</summary>
    private sealed class CapturingLogger : ILogger<DatabaseConsoleService>
    {
        public List<int> Events { get; } = [];

        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Events.Add(eventId.Id);
            Messages.Add(formatter(state, exception));
        }
    }
}
