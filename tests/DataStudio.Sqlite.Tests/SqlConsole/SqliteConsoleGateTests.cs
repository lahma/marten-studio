using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Services;
using DataStudio.Sqlite.Services.Database;

namespace DataStudio.Sqlite.Tests.SqlConsole;

/// <summary>
/// The kit's gate in front of SQLite's engine (P205B, D51, rule 5): the capability is asked before the library is, the library older than 3.50.2 - or whose version cannot be read - refuses
/// every run and every plan once, audited under the scope, and each outcome of a run is audited and logged once.
/// </summary>
public sealed class SqliteConsoleGateTests
{
    /// <summary>What SQLitePCLRaw 2.1.6 throws when no provider is set: a plain exception of a type of nobody's, with its own sentence.</summary>
    private sealed class ProviderNotSetException() : Exception("You need to call SQLitePCL.raw.SetProvider()");

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    private static Action<IServiceCollection> EngineReading(Func<string?> version) =>
        services => services.AddSingleton<IDatabaseConsoleEngine>(new SqliteConsoleEngine(null, version));

    [Theory]
    [InlineData("3.50.1", true)]
    [InlineData("3.46.1.4", true)]
    [InlineData("3.9.2", true)]
    [InlineData("3.45.1-sqlcipher", true)]
    [InlineData("3.50.2", false)]
    [InlineData("3.50.4", false)]
    [InlineData("3.51.0", false)]
    [InlineData("4.0.0", false)]
    [InlineData("3.50.2.1", false)]
    public void The_library_is_refused_below_3_50_2_by_its_version_as_a_version(string version, bool refused)
    {
        ConsoleRefusal? refusal = new SqliteConsoleEngine(null, () => version).RefuseBeforeRun();

        if (refused)
        {
            refusal.Should().NotBeNull();
            refusal!.Reason.Should().Be("LibraryTooOld");
            refusal.Message.Should().Contain(version).And.Contain("3.50.2").And.Contain("CVE-2025-6965").And.Contain("updated there");
        }
        else
        {
            refusal.Should().BeNull();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a version")]
    [InlineData("3")]
    public void A_version_that_cannot_be_read_is_refused_too_because_it_is_not_known_to_be_fixed(string? version)
    {
        ConsoleRefusal? refusal = new SqliteConsoleEngine(null, () => version).RefuseBeforeRun();

        refusal.Should().NotBeNull();
        refusal!.Reason.Should().Be("LibraryUnreadable");
        refusal.Message.Should().Contain("could not be read").And.Contain("CVE-2025-6965");
    }

    [Fact]
    public void The_library_the_tests_run_on_is_not_refused_and_its_version_is_asked_once_it_has_been_read()
    {
        int reads = 0;
        SqliteConsoleEngine engine = new(null, () => { reads++; return "3.50.4"; });

        engine.RefuseBeforeRun().Should().BeNull();
        engine.RefuseBeforeRun().Should().BeNull();
        reads.Should().Be(1, "the library cannot change in a process");

        new SqliteConsoleEngine().RefuseBeforeRun().Should().BeNull("the bundled e_sqlite3 is current");
    }

    [Fact]
    public void A_version_that_could_not_be_read_is_asked_again_so_a_provider_set_later_is_found()
    {
        int reads = 0;
        SqliteConsoleEngine engine = new(null, () => ++reads == 1 ? null : "3.50.4");

        engine.RefuseBeforeRun().Should().NotBeNull();
        engine.RefuseBeforeRun().Should().BeNull();
    }

    [Fact]
    public async Task A_refused_library_refuses_every_run_and_plan_audited_once_under_the_scope_and_opens_no_database()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(register: EngineReading(() => "3.50.1"));
        (IReadOnlyDictionary<string, string> fingerprint, string[] files) = bed.Snapshot();

        SqlConsoleResult run = await bed.RunAsync("select 1", cancellationToken: Token);
        SqlConsoleResult plan = await bed.RunAsync("select 1", SqlExplain.Plan, Token);

        foreach (SqlConsoleResult result in new[] { run, plan })
        {
            result.Succeeded.Should().BeFalse();
            result.Rejection!.Reason.Should().Be("LibraryTooOld");
            result.Rejection.Message.Should().Contain("3.50.1");
            result.Rows.Should().BeEmpty();
        }

        bed.Audit.Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused && x.Action == "RunSql" && x.Capability == "RunSql" && x.Message!.Contains("CVE-2025-6965", StringComparison.Ordinal));
        bed.Audit.Should().OnlyContain(static x => x.DatabaseScope()!.StoreKey == "db" && x.DatabaseScope()!.DatabaseId == "db" && x.DatabaseScope()!.TenantId == null, "the database as a whole, never a tenant");
        bed.Logs.Lines.Where(static x => x.EventId == 9205).Should().HaveCount(2);
        bed.Logs.Lines.Should().NotContain(static x => x.EventId == 9204);
        bed.ShouldBeUnchanged(fingerprint, files);
    }

    [Fact]
    public void A_version_read_that_throws_is_a_version_that_cannot_be_read_and_never_an_exception_past_the_gate()
    {
        SqliteConsoleEngine engine = new(null, () => throw new ProviderNotSetException());

        ConsoleRefusal? refusal = engine.RefuseBeforeRun();

        refusal.Should().NotBeNull();
        refusal!.Reason.Should().Be("LibraryUnreadable");
        refusal.Message.Should().NotContain("SetProvider", "a third party's sentence is never the visitor's");
    }

    [Fact]
    public async Task A_version_read_that_throws_refuses_the_run_audited_once_and_logged_once_and_reaches_no_database()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(register: EngineReading(() => throw new ProviderNotSetException()));
        (IReadOnlyDictionary<string, string> fingerprint, string[] files) = bed.Snapshot();

        SqlConsoleResult result = await bed.RunAsync("select 1", cancellationToken: Token);

        result.Rejection!.Reason.Should().Be("LibraryUnreadable");
        bed.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        bed.Logs.Lines.Should().ContainSingle(static x => x.EventId == 9205);
        bed.ShouldBeUnchanged(fingerprint, files);
    }

    [Fact]
    public async Task A_text_with_a_nul_character_is_refused_because_sqlite_stops_reading_at_it_and_the_record_must_be_what_ran()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.RunAsync("select 1\0delete from t", cancellationToken: Token);

        result.Rejection!.Reason.Should().Be("NulCharacter");
        result.Rejection.Position.Should().Be(8);
        result.Rejection.Message.Should().Contain("NUL character");
        bed.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        bed.Logs.Lines.Should().ContainSingle(static x => x.EventId == 9205);
        (await bed.RunAsync("select count(*) from t", cancellationToken: Token)).Rows[0][0].Text.Should().Be("100");
    }

    [Fact]
    public async Task A_library_of_3_50_2_runs()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(register: EngineReading(() => "3.50.2"));

        SqlConsoleResult result = await bed.RunAsync("select 1", cancellationToken: Token);

        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task A_visitor_without_run_sql_never_reaches_the_library_check_so_never_learns_the_version()
    {
        int asked = 0;
        await using ConsoleBed bed = await ConsoleBed.CreateAsync(register: EngineReading(() => { asked++; return "3.40.0"; }), runSql: false);

        StudioCapabilityDeniedException denied = await Assert.ThrowsAsync<StudioCapabilityDeniedException>(() => bed.RunAsync("select 1", cancellationToken: Token));

        denied.Message.Should().NotContain("3.40");
        asked.Should().Be(0);
        bed.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task A_success_is_audited_and_logged_once_with_the_statement_as_sent()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.RunAsync("select * from t limit 3", SqlExplain.Plan, Token);

        result.Succeeded.Should().BeTrue();
        StudioActionLogEntry entry = bed.Audit.Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Action.Should().Be("RunSql");
        entry.Target.Should().Be("explain query plan select * from t limit 3", "what ran is what is recorded");
        entry.Capability.Should().Be("RunSql");
        entry.Message.Should().MatchRegex(@"^\d+ rows in \d+ ms$");
        bed.Logs.Lines.Should().ContainSingle(static x => x.EventId == 9204).Which.Message.Should().Contain("explain query plan select * from t limit 3");
    }

    [Fact]
    public async Task The_guards_refusal_of_an_empty_text_is_a_rejection_audited_and_logged_and_nothing_ran()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult empty = await bed.RunAsync("   ", cancellationToken: Token);
        SqlConsoleResult comments = await bed.RunAsync("-- nothing here\n/* nor here */", cancellationToken: Token);

        empty.Rejection!.Message.Should().Be("There is no statement to run.");
        comments.Rejection!.Message.Should().Be("There is no statement to run, only comments.");
        bed.Audit.Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused);
        bed.Logs.Lines.Where(static x => x.EventId == 9205).Should().HaveCount(2);
    }

    [Fact]
    public async Task An_explain_button_on_a_statement_that_is_an_explain_already_is_refused_with_the_kits_sentence()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.RunAsync("  -- note\n  EXPLAIN query plan select 1", SqlExplain.Plan, Token);

        result.Rejection!.Reason.Should().Be("AlreadyExplain");
        result.Rejection.Message.Should().StartWith("This statement is an EXPLAIN already.");
    }

    [Fact]
    public async Task The_console_is_authorized_against_the_database_as_a_whole_and_a_tenant_is_never_applied()
    {
        await using ConsoleBed bed = await ConsoleBed.CreateAsync();

        SqlConsoleResult result = await bed.Service.RunSqlAsync(bed.StudioScope, new SqlConsoleRequest("select count(*) from t"), Token);

        result.Rows[0][0].Text.Should().Be("100");
        bed.Audit.Should().ContainSingle().Which.Scope.Kind.Should().Be("sqlite");
        bed.Logs.Lines.Should().Contain(static x => x.EventId == 9204 && x.Level == LogLevel.Information);
    }
}
