using System.Data.Common;
using System.Globalization;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using FirebirdSql.Data.FirebirdClient;
using FirebirdSql.Data.Services;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Marten.Tests.Support;
using DataStudio.Postgres.Tests.Support;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>The Health checks against a real server: each one's state is brought about and found, a healthy database gives nothing, and a sweep changes nothing.</summary>
public abstract class HealthTests(FirebirdServer server)
{
    [FirebirdFact]
    public async Task A_healthy_database_has_no_finding_but_what_the_configuration_and_the_wire_make_true()
    {
        TestDatabase database = await CreateDatabaseAsync("healthy");
        await ExecuteAllAsync(
            database,
            "create table t (id int not null primary key, name varchar(50))",
            "create index t_name on t (name)",
            "insert into t values (1, 'one')");

        await using (HealthStudio studio = await HealthStudio.CreateAsync(database.Owner))
        {
            HealthReport report = await studio.SweepAsync();

            Ran(report);
            report.Findings.Should().BeEmpty();
        }

        // The console without a login of its own, and a connection that asks for no encryption from a server that allows that.
        await using (HealthStudio studio = await HealthStudio.CreateAsync(Unencrypted(database.Owner), static options => options.Capabilities.RunSql = true))
        {
            HealthReport report = await studio.SweepAsync();

            Ran(report);

            if (server.Major >= 4)
            {
                report.Findings.Select(static x => x.Code).Should().BeEquivalentTo(["F12", "F13"]);
                report.Of("F13").Evidence.Select(static x => x.Label).Should().Contain("Address the server sees");
            }
            else
            {
                report.Findings.Select(static x => x.Code).Should().Equal("F12");
                report.Status("F13").Outcome.Should().Be(HealthCheckOutcome.NotApplicable);
            }
        }
    }

    [FirebirdFact]
    public async Task What_the_catalog_says_is_found_and_a_sweep_changes_nothing()
    {
        TestDatabase database = await CreateDatabaseAsync("catalog");
        await ExecuteAllAsync(
            database,
            "create table formats (id int not null primary key, a varchar(10))",
            "create table twice (id int not null primary key, a int, b int)",
            "create index twice_a on twice (a)",
            "create index twice_a_again on twice (a)",
            "create index twice_b on twice (b)",
            "create index twice_b_a on twice (b, a)",
            "create index twice_b_down on twice (b) ",
            "drop index twice_b_down",
            "create descending index twice_b_down on twice (b)",
            "create table off_index (id int not null primary key, a int)",
            "create index off_index_a on off_index (a)",
            "alter index off_index_a inactive",
            // The key comes after the rows, so that its statistic shows a table of some size, which F08 asks for.
            "create table few (id int not null, flag int)",
            "execute block as declare i int = 0; begin while (i < 2000) do begin insert into few values (:i, mod(:i, 2)); i = i + 1; end end",
            "alter table few add constraint pk_few primary key (id)",
            "create index few_flag on few (flag)",
            "create table small (id int not null primary key, flag int)",
            "insert into small values (1, 1)",
            "create index small_flag on small (flag)",
            "create table no_key (a int)",
            "create table unique_only (a int)",
            "create unique index unique_only_a on unique_only (a)",
            "create trigger off_trigger for twice inactive before insert as begin end",
            "create sequence s1");

        if (server.Major >= 5)
        {
            await ExecuteAllAsync(database, "create table unique_some (a int)", "create unique index unique_some_a on unique_some (a) where a > 0");
        }

        // 200 changes of one column, each committed: one format of the record a commit.
        await using (FbConnection connection = new(database.Owner))
        {
            await connection.OpenAsync();

            for (int length = 11; length <= 210; length++)
            {
                await using FbTransaction transaction = await connection.BeginTransactionAsync();
                await using FbCommand command = new(
                    "alter table formats alter column a type varchar(" + length.ToString(CultureInfo.InvariantCulture) + ")", connection, transaction);
                await command.ExecuteNonQueryAsync();
                await transaction.CommitAsync();
            }
        }

        string before = await StateAsync(database);
        await using HealthStudio studio = await HealthStudio.CreateAsync(database.Owner);

        HealthReport report = await studio.SweepAsync();

        Ran(report);
        report.Findings.Select(static x => x.Code).Distinct().Should().BeEquivalentTo(["F03", "F06", "F07", "F08", "F10", "F11"]);
        report.Of("F03").Severity.Should().Be(HealthSeverity.Warning);
        report.Of("F03").Finding.Subject.Should().Be("FORMATS");
        report.Of("F03").Finding.Title.Should().Be("Table FORMATS is near its limit of record formats");
        report.Of("F06").Finding.Subject.Should().Contain("OFF_INDEX_A");
        report.Findings.Where(static x => x.Code == "F07").Select(static x => x.Finding.Subject).Should().HaveCount(2)
            .And.Contain(static x => x!.Contains("TWICE_A", StringComparison.Ordinal))
            .And.Contain(static x => x!.Contains("TWICE_B", StringComparison.Ordinal))
            .And.NotContain(static x => x!.Contains("TWICE_B_DOWN", StringComparison.Ordinal));
        report.Of("F08").Finding.Subject.Should().Contain("FEW_FLAG");
        Dictionary<string, HealthReportFinding> keyless = report.Findings.Where(static x => x.Code == "F10").ToDictionary(static x => x.Finding.Title);
        keyless.Keys.Should().BeEquivalentTo(
            ["Table NO_KEY has no key", "Table UNIQUE_ONLY has no key", .. server.Major >= 5 ? (string[]) ["Table UNIQUE_SOME has no key"] : []]);

        if (server.Major >= 5)
        {
            keyless["Table UNIQUE_SOME has no key"].Finding.WhyItMatters.Should().Contain("a unique index with a condition");
        }

        if (server.Major >= 4)
        {
            keyless["Table NO_KEY has no key"].Finding.WhyItMatters.Should().Contain("an update or a delete of it stops replication");
            keyless["Table UNIQUE_ONLY has no key"].Finding.WhyItMatters.Should().Contain("replication finds its rows by the unique index");
        }
        else
        {
            keyless.Values.Select(static x => x.Finding.WhyItMatters).Should().NotContain(static x => x.Contains("replication", StringComparison.Ordinal));
        }
        report.Of("F11").Finding.Subject.Should().Contain("OFF_TRIGGER");

        (await StateAsync(database)).Should().Be(before);
    }

    [FirebirdFact]
    public async Task A_database_left_without_sweep_and_forced_writes_and_locked_for_a_backup_is_found()
    {
        TestDatabase database = await server.CreateDatabaseAsync("settings");
        FbConfiguration configuration = new(database.Sysdba);
        await configuration.SetSweepIntervalAsync(0);
        await configuration.SetForcedWritesAsync(false);
        await FirebirdServer.ExecuteAsync(database.Owner, "alter database begin backup");

        await using HealthStudio studio = await HealthStudio.CreateAsync(database.Owner);

        HealthReport first = await studio.SweepAsync();

        Ran(first);
        first.Findings.Select(static x => x.Code).Should().BeEquivalentTo(["F02", "F05"], "a lock just taken is a backup running");
        first.Status("F04").Note.Should().Contain("after an hour");

        studio.Clock.Advance(TimeSpan.FromMinutes(61));
        HealthReport later = await studio.SweepAsync();

        Ran(later);
        later.Findings.Select(static x => x.Code).Should().BeEquivalentTo(["F02", "F04", "F05"]);

        await FirebirdServer.ExecuteAsync(database.Owner, "alter database end backup");
        studio.Clock.Advance(TimeSpan.FromMinutes(2));
        (await studio.SweepAsync()).Findings.Select(static x => x.Code).Should().BeEquivalentTo(["F02", "F05"]);

        // A new lock is dated from when it was first seen, not from the one before.
        await FirebirdServer.ExecuteAsync(database.Owner, "alter database begin backup");
        studio.Clock.Advance(TimeSpan.FromHours(24));
        (await studio.SweepAsync()).Findings.Select(static x => x.Code).Should().BeEquivalentTo(["F02", "F05"]);
        await FirebirdServer.ExecuteAsync(database.Owner, "alter database end backup");
    }

    [FirebirdFact]
    public async Task A_snapshot_retained_over_a_commit_is_found_once_it_has_not_moved_for_ten_minutes()
    {
        TestDatabase database = await server.CreateDatabaseAsync("retained");
        await using Held held = await Held.OpenAsync(database.Owner, SnapshotTransaction);

        // It goes on under a new number, with the snapshot it had: its own age says nothing.
        await held.Transaction.CommitRetainingAsync(TestContext.Current.CancellationToken);

        HealthReportFinding finding = await FoundOnceStillAsync(database);

        TestContext.Current.TestOutputHelper!.WriteLine(Said(finding));
        finding.Evidence.Single(static x => x.Label == "Held by connection").Value.Should().Be(held.Connection);
    }

    [FirebirdFact]
    public async Task A_snapshot_taken_beside_an_older_one_holds_what_that_one_saw_after_it_ended()
    {
        TestDatabase database = await server.CreateDatabaseAsync("chained");
        await using Held first = await Held.OpenAsync(database.Owner, SnapshotTransaction);
        await using Held second = await Held.OpenAsync(database.Owner, SnapshotTransaction);
        await first.Transaction.CommitAsync(TestContext.Current.CancellationToken);

        HealthReportFinding finding = await FoundOnceStillAsync(database);

        TestContext.Current.TestOutputHelper!.WriteLine(Said(finding));
        finding.Evidence.Single(static x => x.Label == "Held by connection").Value.Should().Be(second.Connection);
        finding.Evidence.Single(static x => x.Label == "User").Value.Should().Be(FirebirdServer.Owner);
    }

    [FirebirdFact]
    public async Task An_idle_read_only_transaction_that_is_read_committed_holds_cleanup_back_from_Firebird_4()
    {
        TestDatabase database = await server.CreateDatabaseAsync("readcommitted");
        await using Held held = await Held.OpenAsync(
            database.Owner,
            FbTransactionBehavior.Read | FbTransactionBehavior.ReadCommitted | FbTransactionBehavior.RecVersion | FbTransactionBehavior.NoWait);

        await TakeNumbersAsync(database);
        await using HealthStudio studio = await HealthStudio.CreateAsync(database.Owner, static options => options.Capabilities.ViewDatabaseActivity = true);
        Ran(await studio.SweepAsync());
        studio.Clock.Advance(TimeSpan.FromMinutes(11));
        HealthReport report = await studio.SweepAsync();

        Ran(report);

        if (server.Major < 4)
        {
            report.Findings.Select(static x => x.Code).Should().NotContain("F01", "Firebird 3.0 keeps nothing for it");
            return;
        }

        TestContext.Current.TestOutputHelper!.WriteLine(Said(report.Of("F01")));
        report.Of("F01").Evidence.Single(static x => x.Label == "Held by connection").Value.Should().Be(held.Connection);
    }

    /// <summary>
    /// F01 over a database where numbers have since gone past what a transaction holds: quiet while the snapshot was first seen moments ago, and found once
    /// it has not moved for more than ten minutes, though the holder is seconds old.
    /// </summary>
    private static async Task<HealthReportFinding> FoundOnceStillAsync(TestDatabase database)
    {
        await TakeNumbersAsync(database);
        await using HealthStudio studio = await HealthStudio.CreateAsync(database.Owner, static options => options.Capabilities.ViewDatabaseActivity = true);

        HealthReport young = await studio.SweepAsync();

        Ran(young);
        young.Findings.Select(static x => x.Code).Should().NotContain("F01");

        studio.Clock.Advance(TimeSpan.FromMinutes(11));
        HealthReport still = await studio.SweepAsync();

        Ran(still);
        HealthReportFinding finding = still.Of("F01");
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Evidence.Single(static x => x.Label == "Oldest snapshot unchanged for").Value.Should().Be("11 min");

        // The statement the finding gives puts first the connection it names.
        await using FbConnection connection = new(database.Owner);
        await connection.OpenAsync();
        await using FbCommand command = new(finding.Finding.Remedy!.Code, connection);
        await using FbDataReader first = await command.ExecuteReaderAsync();
        (await first.ReadAsync()).Should().BeTrue();
        first.GetInt64(first.GetOrdinal("MON$ATTACHMENT_ID")).ToString(CultureInfo.InvariantCulture)
            .Should().Be(finding.Evidence.Single(static x => x.Label == "Held by connection").Value);

        return finding;
    }

    private const FbTransactionBehavior SnapshotTransaction = FbTransactionBehavior.Concurrency | FbTransactionBehavior.Write | FbTransactionBehavior.Wait;

    /// <summary>
    /// Takes more transaction numbers than the server's default sweep interval of 20,000, the least F01 asks for. The databases of these tests have forced
    /// writes off, as the suite makes them: so many transactions forced to disk take a minute.
    /// </summary>
    private static Task TakeNumbersAsync(TestDatabase database) =>
        FirebirdServer.ExecuteAsync(
            database.Owner, "execute block as declare i int = 0; begin while (i < 21000) do begin in autonomous transaction do i = i + 1; end end");

    private static string Said(HealthReportFinding finding) => string.Join("; ", finding.Evidence.Select(static x => x.Label + " = " + x.Value));

    [FirebirdFact]
    public async Task A_table_read_from_end_to_end_between_two_sweeps_is_found()
    {
        TestDatabase database = await CreateDatabaseAsync("reads");
        await ExecuteAllAsync(
            database,
            "create table big (id int not null primary key)",
            "execute block as declare i int = 0; begin while (i < 100000) do begin insert into big values (:i); i = i + 1; end end");

        // A connection that stays open keeps the database open, and with it its counters. Nothing has read the table since, so the first sweep does not list it.
        await using FbConnection keeper = new(database.Owner);
        await keeper.OpenAsync();
        Convert.ToInt64(
                await FirebirdServer.ScalarAsync(
                    database.Observer,
                    "select count(*) from mon$table_stats t join mon$record_stats r on r.mon$stat_id = t.mon$record_stat_id "
                    + "where t.mon$table_name = 'BIG' and r.mon$record_seq_reads + r.mon$record_idx_reads > 0"),
                CultureInfo.InvariantCulture)
            .Should().Be(0);

        await using HealthStudio studio = await HealthStudio.CreateAsync(database.Owner);
        HealthReport first = await studio.SweepAsync();

        Ran(first);
        first.Findings.Should().BeEmpty();

        for (int i = 0; i < 11; i++)
        {
            await FirebirdServer.ScalarAsync(database.Owner, "select count(*) from big");
        }

        studio.Clock.Advance(TimeSpan.FromMinutes(2));
        HealthReport second = await studio.SweepAsync();

        Ran(second);
        HealthReportFinding finding = second.Of("F09");
        finding.Finding.Subject.Should().Be("BIG");
        finding.Evidence.Single(static x => x.Label == "Share of its reads").Value.Should().Be("100 %");
    }

    [FirebirdFact]
    public async Task A_login_that_sees_only_itself_cannot_say_who_holds_cleanup_back()
    {
        TestDatabase database = await CreateDatabaseAsync("restricted");

        await using HealthStudio studio = await HealthStudio.CreateAsync(database.Reader);
        HealthReport report = await studio.SweepAsync();

        report.Checks.Where(static x => x.Outcome == HealthCheckOutcome.Failed).Should().BeEmpty();

        foreach (string code in (string[]) ["F01", "F09"])
        {
            report.Status(code).Outcome.Should().Be(HealthCheckOutcome.Unavailable, code);
            report.Status(code).Problem.Should().Contain("only the connections of its own user");
        }

        report.Findings.Should().BeEmpty();
    }

    [FirebirdFact]
    public async Task A_constraint_a_restore_left_with_its_index_switched_off_is_a_warning_and_its_remedy_holds()
    {
        TestDatabase database = await CreateDatabaseAsync("inactive");
        await ExecuteAllAsync(
            database,
            "create table keyed (id int not null, constraint pk_keyed primary key (id))",
            "insert into keyed values (1)");
        TestDatabase restored = await RestoreWithoutIndexesAsync(database);

        // Nothing stops a second row with the same key: the constraint is not enforced.
        await FirebirdServer.ExecuteAsync(restored.Owner, "insert into keyed values (1)");

        await using HealthStudio studio = await HealthStudio.CreateAsync(restored.Owner);
        HealthReport report = await studio.SweepAsync();

        Ran(report);
        HealthReportFinding finding = report.Of("F06");
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Finding.Title.Should().StartWith("Constraint PK_KEYED is not enforced");
        report.Findings.Select(static x => x.Code).Should().NotContain("F10", "the table has a primary key, though nothing enforces it");

        string activate = FirebirdHealthQueries.ActivateIndex(finding.Evidence.Single(static x => x.Label == "Index").Value)!;
        finding.Finding.Remedy!.Code.Should().Be(activate);

        await FluentActions.Awaiting(() => FirebirdServer.ExecuteAsync(restored.Owner, activate)).Should().ThrowAsync<FbException>("two rows break it");
        await FirebirdServer.ExecuteAsync(restored.Owner, "delete from keyed");
        await FirebirdServer.ExecuteAsync(restored.Owner, activate);

        studio.Clock.Advance(TimeSpan.FromMinutes(2));
        (await studio.SweepAsync()).Findings.Select(static x => x.Code).Should().NotContain("F06");
    }

    /// <summary>Backs the database up and restores it into a new one with its indexes switched off, through the server's service manager.</summary>
    private async Task<TestDatabase> RestoreWithoutIndexesAsync(TestDatabase database)
    {
        string backupPath = "/tmp/" + Guid.NewGuid().ToString("N")[..8] + ".fbk";
        TestDatabase restored = server.DatabaseAt(database.Path.Replace(".fdb", "_inactive.fdb", StringComparison.Ordinal));

        // Verbose, with somebody to read what it says: the call then returns when the service is done, and not when it has started.
        FbBackup backup = new(database.Owner) { Verbose = true };
        backup.ServiceOutput += static (_, _) => { };
        backup.BackupFiles.Add(new FbBackupFile(backupPath));
        await backup.ExecuteAsync(TestContext.Current.CancellationToken);

        FbRestore restore = new(restored.Owner) { PageSize = 8192, Options = FbRestoreFlags.Create | FbRestoreFlags.DeactivateIndexes, Verbose = true };
        restore.ServiceOutput += static (_, _) => { };
        restore.BackupFiles.Add(new FbBackupFile(backupPath));
        await restore.ExecuteAsync(TestContext.Current.CancellationToken);

        return restored;
    }

    /// <summary>A database as a server makes one: the suite's own are made with forced writes off, which F05 rightly finds.</summary>
    private async Task<TestDatabase> CreateDatabaseAsync(string name)
    {
        TestDatabase database = await server.CreateDatabaseAsync(name);
        await new FbConfiguration(database.Sysdba).SetForcedWritesAsync(true);

        return database;
    }

    private static string Unencrypted(string connectionString) =>
        new FbConnectionStringBuilder(connectionString) { WireCrypt = FbWireCrypt.Disabled }.ConnectionString;

    private static async Task ExecuteAllAsync(TestDatabase database, params string[] statements)
    {
        foreach (string sql in statements)
        {
            await FirebirdServer.ExecuteAsync(database.Owner, sql);
        }
    }

    /// <summary>No check broke or could not read: what is quiet is quiet because it judged.</summary>
    private static void Ran(HealthReport report)
    {
        report.Refusal.Should().Be(HealthRefusal.None);
        report.Checks.Should().HaveCount(13);
        report.Checks.Where(static x => x.Outcome is HealthCheckOutcome.Failed or HealthCheckOutcome.Unavailable)
            .Select(static x => x.Code + " " + x.Problem)
            .Should().BeEmpty();
    }

    /// <summary>What a sweep could have changed: the catalog, the record formats, the database's settings and the sequence.</summary>
    private static async Task<string> StateAsync(TestDatabase database) =>
        Convert.ToString(
            await FirebirdServer.ScalarAsync(
                database.Observer,
                "select gen_id(s1, 0) || '/' || (select count(*) from rdb$relations) || '/' || (select count(*) from rdb$formats) "
                + "|| '/' || (select sum(coalesce(rdb$index_inactive, 0) * 1000 + 1) from rdb$indices) "
                + "|| '/' || (select sum(coalesce(rdb$trigger_inactive, 0) * 1000 + 1) from rdb$triggers) "
                + "|| '/' || (select mon$sweep_interval || ':' || mon$forced_writes || ':' || mon$backup_state from mon$database) "
                + "|| '/' || (select count(*) from few) from rdb$database"),
            CultureInfo.InvariantCulture)!;
}

/// <summary>The checks on the default server.</summary>
[Collection(FirebirdCollections.Default)]
public sealed class DefaultHealthTests(DefaultFirebird server) : HealthTests(server);

/// <summary>The checks on Firebird 4.</summary>
[Collection(FirebirdCollections.V4)]
public sealed class Firebird4HealthTests(Firebird4 server) : HealthTests(server);

/// <summary>The checks on Firebird 3.</summary>
[Collection(FirebirdCollections.V3)]
public sealed class Firebird3HealthTests(Firebird3 server) : HealthTests(server);

/// <summary>A transaction a test keeps open on a connection of its own, which has read under it.</summary>
internal sealed class Held : IAsyncDisposable
{
    private readonly FbConnection opened;

    private Held(FbConnection connection, FbTransaction transaction, string number)
    {
        opened = connection;
        Transaction = transaction;
        Connection = number;
    }

    /// <summary>The transaction.</summary>
    public FbTransaction Transaction { get; }

    /// <summary>The number of the connection that holds it, as a finding writes it.</summary>
    public string Connection { get; }

    public static async Task<Held> OpenAsync(string connectionString, FbTransactionBehavior behavior)
    {
        FbConnection connection = new(connectionString);
        await connection.OpenAsync();
        FbTransaction transaction = await connection.BeginTransactionAsync(new FbTransactionOptions { TransactionBehavior = behavior });
        await using FbCommand identify = new("select cast(current_connection as bigint) from rdb$database", connection, transaction);
        long number = Convert.ToInt64(await identify.ExecuteScalarAsync(), CultureInfo.InvariantCulture);

        return new Held(connection, transaction, number.ToString("N0", CultureInfo.InvariantCulture));
    }

    // Closing the connection rolls back whatever it left open.
    public ValueTask DisposeAsync() => opened.DisposeAsync();
}

/// <summary>A host with the module over one database, on a clock the test moves, with what a signed-in visitor's Health page reads.</summary>
internal sealed class HealthStudio : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly AsyncServiceScope services;
    private readonly StudioScope scope;

    private HealthStudio(WebApplication app, AsyncServiceScope services, ManualTimeProvider clock, StudioScope scope)
    {
        this.app = app;
        this.services = services;
        this.scope = scope;
        Clock = clock;
    }

    public ManualTimeProvider Clock { get; }

    public static async Task<HealthStudio> CreateAsync(string connectionString, Action<FirebirdOptions>? configure = null)
    {
        ManualTimeProvider clock = new(DateTimeOffset.UtcNow);

        WebApplicationBuilder web = WebApplication.CreateBuilder();
        web.Logging.ClearProviders();
        web.Services.AddSingleton<DbDataSource>(FirebirdClientFactory.Instance.CreateDataSource(connectionString));
        web.Services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider());
        web.Services.AddSingleton<TimeProvider>(clock);
        web.Services.AddDataStudio().AddFirebird(configure);

        WebApplication app = web.Build();
        AsyncServiceScope services = app.Services.CreateAsyncScope();

        IStudioSourceProvider sources = services.ServiceProvider.GetRequiredService<IStudioSourceProvider>();
        StudioSourceRegistration registration = sources.Registrations().Single();
        sources.TryResolve(registration, out IStudioSource? source);
        IStudioDatabase database = (await source!.DatabasesAsync(CancellationToken.None)).Single();

        return new HealthStudio(app, services, clock, new StudioScope(registration.Key, database.Identity, null));
    }

    /// <summary>The report of the Health page; a sweep runs when the last one is older than the interval on this clock.</summary>
    public Task<HealthReport> SweepAsync() =>
        services.ServiceProvider.GetRequiredService<IHealthService>().GetReportAsync(scope, HealthReportRequest.Regular, TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        await app.DisposeAsync();
    }
}

/// <summary>Reading a live report.</summary>
internal static class LiveHealthReports
{
    /// <summary>The one finding of a check.</summary>
    public static HealthReportFinding Of(this HealthReport report, string code) => report.Findings.Single(x => x.Code == code);

    public static HealthCheckStatus Status(this HealthReport report, string code) => report.Checks.Single(x => x.Code == code);
}
