using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.DependencyInjection;

using FirebirdSql.Data.FirebirdClient;
using FirebirdSql.Data.Services;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// A database file opened without a server (<see cref="FirebirdOptions.AddDatabaseFile" />): the guard (D58) over the embedded engine as over a server, the time limit, the
/// statistics service, and what a file that does not open says. It runs on the engine <see cref="EmbeddedEngine" /> finds.
/// </summary>
public sealed class EmbeddedTests(EmbeddedEngine engine) : IClassFixture<EmbeddedEngine>
{
    /// <summary>A count the engine cannot finish.</summary>
    private const string Forever = "select count(*) from rdb$fields a, rdb$fields b, rdb$fields c, rdb$fields d";

    private const string StudioStatements =
        "select count(*) from mon$statements s join mon$attachments a on a.mon$attachment_id = s.mon$attachment_id "
        + "where s.mon$state = 1 and a.mon$remote_process starting with 'Data Studio'";

    [EmbeddedFact]
    public async Task Nothing_the_check_lets_through_changes_anything_and_what_it_refuses_never_runs() =>
        await GuardMatrixTests.ThroughTheCheckAsync(await ProbeAsync("matrix"));

    [EmbeddedFact]
    public async Task Past_the_check_the_read_only_transaction_refuses_the_writes_and_not_everything_else() =>
        await GuardMatrixTests.PastTheCheckAsync(await ProbeAsync("past"));

    [EmbeddedFact]
    public Task The_time_limit_ends_a_long_query_of_the_owners() => TheLimitEndsALongQueryAsync(owner: true);

    [EmbeddedFact]
    public Task The_time_limit_ends_a_long_query_of_a_login_that_may_only_select() => TheLimitEndsALongQueryAsync(owner: false);

    [EmbeddedFact]
    public async Task The_callers_cancel_ends_a_long_query_and_leaves_no_attachment()
    {
        ProbeDatabase probe = await ProbeAsync("cancel");
        using CancellationTokenSource caller = new();

        Task<long> read = CountAsync(ProbeDatabase.Reader(TimeSpan.FromSeconds(60)), probe.Source, caller.Token);
        await UntilAsync(async () => await CountOfAsync(probe, StudioStatements) > 0, read);

        Stopwatch elapsed = Stopwatch.StartNew();
        await caller.CancelAsync();
        await FluentActions.Awaiting(() => read).Should().ThrowAsync<OperationCanceledException>();
        elapsed.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
        await UntilAsync(async () => await CountOfAsync(
            probe, "select count(*) from mon$attachments where mon$remote_process starting with 'Data Studio'") == 0);
    }

    [EmbeddedFact]
    public async Task The_studios_connections_run_none_of_the_databases_triggers()
    {
        TestDatabase database = await engine.CreateDatabaseAsync("triggers");
        await FirebirdServer.ExecuteAsync(database.Owner, "create table connected (who varchar(63))");
        await FirebirdServer.ExecuteAsync(database.Owner, "create trigger on_connect on connect as begin insert into connected values (current_user); end");

        // Read by a login that switches them off, which each of these does; the studio's read is one of them.
        long before = await CountOfAsync(database.Observer, "select count(*) from connected");

        await ProbeDatabase.Reader().ReadAsync(Source(database), static async (session, token) => await CountInAsync(session, "select 1 from rdb$database", token), CancellationToken.None);

        (await CountOfAsync(database.Observer, "select count(*) from connected")).Should().Be(before);
    }

    [EmbeddedFact]
    public async Task The_statistics_service_measures_a_file_the_module_lists()
    {
        TestDatabase database = await engine.CreateDatabaseAsync("statistics");
        await FirebirdServer.ExecuteAsync(database.Owner, "create table t (id int not null primary key)");

        FirebirdOptions options = new();
        options.AddDatabaseFile("copy", database.Path, engine.ClientLibrary);
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        FirebirdConnectionSettings settings = FirebirdConnectionSettings.Parse(options.DataSources.Single().DataSource!(services).ConnectionString);

        IReadOnlyList<string> lines = await new FirebirdStatisticsRunner(ProbeDatabase.Reader(TimeSpan.FromSeconds(30))).RunAsync(settings);

        FirebirdStatisticsOutput.Parse(lines).Should().ContainSingle(static x => x.Table == "T").Which.Indexes.Should().ContainSingle();
    }

    [EmbeddedFact]
    public async Task A_file_is_browsed_and_read_through_the_studio_and_claims_no_network()
    {
        TestDatabase database = await engine.CreateDatabaseAsync("studio");
        await FirebirdServer.ExecuteAsync(database.Owner, "create table t (id int not null primary key)");
        await FirebirdServer.ExecuteAsync(database.Owner, "create sequence s1");
        await FirebirdServer.ExecuteAsync(database.Owner, "insert into t values (1)");

        // The application's own connection, held beside the studio's: a second attachment of the same process opens.
        await using FbConnection application = new(database.Owner);
        await application.OpenAsync(TestContext.Current.CancellationToken);

        await using ConsoleHost host = await ConsoleHost.CreateAsync(null, options => options.AddDatabaseFile("copy", database.Path, engine.ClientLibrary));

        SqlConsoleResult count = await host.RunAsync("select count(*) from t", cancellationToken: TestContext.Current.CancellationToken);
        count.Succeeded.Should().BeTrue();
        count.Rows.Should().ContainSingle().Which.Single().Text.Should().Be("1");

        SqlConsoleResult bump = await host.RunAsync("select gen_id(s1, 1) from rdb$database", cancellationToken: TestContext.Current.CancellationToken);
        bump.Rejection.Should().NotBeNull();
        (await CountOfAsync(database.Observer, "select gen_id(s1, 0) from rdb$database")).Should().Be(0);

        FirebirdPageRead<FirebirdOverviewFacts> overview = await host.Services.GetRequiredService<IFirebirdOverviewReader>()
            .ReadAsync(host.Scope, TestContext.Current.CancellationToken);
        overview.Failure.Should().BeNull();
        overview.Facts!.Database.Should().BeEquivalentTo(database.Path);

        FirebirdActivitySnapshot activity = await ProbeDatabase.Reader().ReadAsync(
            new FirebirdDatabase("copy", engine.ConnectionString("SYSDBA", database.Path), null),
            static (session, token) => FirebirdActivityQueries.ReadAsync(session, DateTimeOffset.UtcNow, token),
            TestContext.Current.CancellationToken);
        activity.OwnWire.Should().NotBeNull();
        activity.OwnWire!.Protocol.Should().BeNull("the embedded engine is reached through no network");
        activity.OwnWire.Address.Should().BeNull();
        activity.OwnWire.Encrypted.Should().BeNull();
    }

    [EmbeddedFact]
    public async Task A_file_in_Firebirds_own_read_only_mode_is_read_and_stays_byte_for_byte()
    {
        TestDatabase database = await engine.CreateDatabaseAsync("readonly");
        await FirebirdServer.ExecuteAsync(database.Owner, "create table t (id int)");
        await new FbConfiguration(database.Sysdba).SetAccessModeAsync(readOnly: true, TestContext.Current.CancellationToken);

        byte[] before = await File.ReadAllBytesAsync(database.Path, TestContext.Current.CancellationToken);

        await ProbeDatabase.Reader().ReadAsync(Source(database), static async (session, token) => await CountInAsync(session, "select count(*) from t", token), CancellationToken.None);

        (await File.ReadAllBytesAsync(database.Path, TestContext.Current.CancellationToken)).Should().Equal(before);
    }

    [EmbeddedFact]
    public async Task A_file_that_is_not_there_is_said_and_none_is_created()
    {
        string missing = engine.NewPath("missing");

        await ShouldSayAsync(engine.ConnectionString("SYSDBA", missing), FirebirdWords.DatabaseFileNotThere);

        File.Exists(missing).Should().BeFalse();
    }

    [EmbeddedFact]
    public async Task A_file_with_the_read_only_attribute_is_said_to_need_writing()
    {
        TestDatabase database = await engine.CreateDatabaseAsync("attribute");
        File.SetAttributes(database.Path, FileAttributes.ReadOnly);

        try
        {
            await ShouldSayAsync(database.Owner, FirebirdWords.DatabaseFileNotWritable);
        }
        finally
        {
            File.SetAttributes(database.Path, FileAttributes.Normal);
        }
    }

    [EmbeddedFact]
    public async Task A_file_that_is_no_database_is_said()
    {
        string junk = engine.NewPath("junk");
        await File.WriteAllTextAsync(junk, string.Concat(Enumerable.Repeat("not a database ", 1000)), TestContext.Current.CancellationToken);

        await ShouldSayAsync(engine.ConnectionString("SYSDBA", junk), FirebirdWords.DatabaseFileNotADatabase);
    }

    [EmbeddedFact]
    public async Task A_file_of_another_on_disk_structure_says_both_versions()
    {
        TestDatabase database = await engine.CreateDatabaseAsync("generation");

        // The on-disk structure version of the header page: a 16-bit little-endian number at offset 18, with the top bit set for Firebird.
        byte[] bytes = await File.ReadAllBytesAsync(database.Path, TestContext.Current.CancellationToken);
        bytes[18] = 11;
        await File.WriteAllBytesAsync(database.Path, bytes, TestContext.Current.CancellationToken);

        FirebirdOpenException refused = await ShouldFailAsync(database.Owner);

        // What this engine reads is its own: 12.x on 3.0, 13.x on 4.0 and 5.0.
        refused.Message.Should().Contain("on-disk structure 11.").And.Contain("reads " + (engine.Major == 3 ? "12." : "13."));
    }

    [EmbeddedFact]
    public async Task A_file_another_process_holds_open_is_said_to_be_in_use()
    {
        TestDatabase database = await engine.CreateDatabaseAsync("held");

        // The engine's own isql, a process of its own, holds the file until it is told to quit.
        string root = Path.GetDirectoryName(engine.ClientLibrary)!;
        ProcessStartInfo start = new(OperatingSystem.IsWindows() ? Path.Combine(root, "isql.exe") : Path.Combine(root, "..", "bin", "isql"))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-user");
        start.ArgumentList.Add("SYSDBA");
        start.ArgumentList.Add(database.Path);

        using Process holder = Process.Start(start)!;

        try
        {
            await holder.StandardInput.WriteLineAsync("select 'HELD' from rdb$database;");
            await holder.StandardInput.FlushAsync(TestContext.Current.CancellationToken);

            string? line;
            using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            waiting.CancelAfter(TimeSpan.FromSeconds(30));

            do
            {
                line = await holder.StandardOutput.ReadLineAsync(waiting.Token);
                line.Should().NotBeNull("isql ended before it answered: " + (line is null ? await holder.StandardError.ReadToEndAsync(waiting.Token) : string.Empty));
            }
            while (!line!.Contains("HELD", StringComparison.Ordinal));

            await ShouldSayAsync(database.Owner, FirebirdWords.DatabaseFileInUse);
        }
        finally
        {
            if (!holder.HasExited)
            {
                await holder.StandardInput.WriteLineAsync("quit;");
                holder.StandardInput.Close();

                if (!holder.WaitForExit(TimeSpan.FromSeconds(10)))
                {
                    // Our own child, stopped by handle - never by image name.
                    holder.Kill(entireProcessTree: true);
                }
            }
        }
    }

    [EmbeddedFact]
    public async Task A_client_library_that_is_no_library_is_said()
    {
        string junk = engine.NewPath("library");
        await File.WriteAllTextAsync(junk, "not a library", TestContext.Current.CancellationToken);

        await ShouldSayAsync(
            engine.ConnectionString("SYSDBA", engine.NewPath("any"), junk), FirebirdWords.ClientLibraryNotLoaded(Environment.Is64BitProcess));
    }

    /// <summary>An engine's plugins find their client library by its name and get the first one, so a second library's reads fail in ways no page can explain.</summary>
    [EmbeddedFact]
    public async Task A_second_client_library_is_refused_with_a_reason_and_the_first_goes_on()
    {
        TestDatabase database = await engine.CreateDatabaseAsync("second");
        await ProbeDatabase.Reader().ReadAsync(Source(database), static async (session, token) => await CountInAsync(session, "select 1 from rdb$database", token), CancellationToken.None);

        // Another file of the same engine. On Linux beside the first, where it finds the libraries it needs; on Windows that would write into a folder that is the user's.
        string another = Path.Combine(
            OperatingSystem.IsWindows() ? engine.Folder : Path.GetDirectoryName(engine.ClientLibrary)!, "studio-second-" + Path.GetFileName(engine.ClientLibrary));
        File.Copy(engine.ClientLibrary, another, overwrite: true);

        await ShouldSayAsync(engine.ConnectionString("SYSDBA", database.Path, another), FirebirdWords.AnotherClientLibrary);
        await ProbeDatabase.Reader().ReadAsync(Source(database), static async (session, token) => await CountInAsync(session, "select 1 from rdb$database", token), CancellationToken.None);
    }

    /// <summary>A routine the catalog cannot judge could end the engine, and the application with it: a login of the console's own does not make it run.</summary>
    [EmbeddedFact]
    public async Task What_cannot_be_judged_is_refused_in_the_applications_process_whatever_the_consoles_login()
    {
        TestDatabase database = await engine.CreateDatabaseAsync("unjudged");
        await FirebirdServer.ExecuteAsync(
            database.Owner, "create procedure p returns (x int) as begin execute statement 'select 1 from rdb$database' into x; suspend; end");
        await FirebirdServer.ExecuteAsync(database.Owner, "create table t (id int)");
        await FirebirdServer.ExecuteAsync(database.Owner, "grant select on t to user " + FirebirdServer.Reader);

        await using ConsoleHost host = await ConsoleHost.CreateAsync(null, options =>
        {
            options.AddDatabaseFile("copy", database.Path, engine.ClientLibrary);
            options.ConsoleDataSource = _ => FirebirdClientFactory.Instance.CreateDataSource(database.Reader);
        });

        SqlConsoleResult user = await host.RunAsync("select current_user, (select count(*) from t) from rdb$database", cancellationToken: TestContext.Current.CancellationToken);
        user.Succeeded.Should().BeTrue();
        user.Rows.Single()[0].Text.Should().Be(FirebirdServer.Reader);

        SqlConsoleResult refused = await host.RunAsync("select x from p", cancellationToken: TestContext.Current.CancellationToken);
        refused.Rejection!.Message.Should().Be(FirebirdWords.NameCannotBeJudged("P", FirebirdWords.RunsDynamicSql, 15, inProcess: true));
    }

    private async Task<ProbeDatabase> ProbeAsync(string name) => await ProbeDatabase.CreateInAsync(await engine.CreateDatabaseAsync(name), engine.Major);

    private static FirebirdDatabase Source(TestDatabase database) => new("copy", database.Owner, null);

    private static async Task<FirebirdOpenException> ShouldFailAsync(string connectionString)
    {
        FirebirdDatabase source = new("copy", connectionString, null);
        var thrown = await FluentActions.Awaiting(() => ProbeDatabase.Reader().ReadAsync(
                source, static (_, _) => Task.FromResult(true), CancellationToken.None))
            .Should().ThrowAsync<FirebirdOpenException>();

        return thrown.Which;
    }

    // The path is in none of them.
    private static async Task ShouldSayAsync(string connectionString, string sentence)
    {
        FirebirdOpenException refused = await ShouldFailAsync(connectionString);

        refused.Message.Should().Be(sentence).And.NotContain(FirebirdConnectionSettings.Parse(connectionString).Database);
    }

    private async Task TheLimitEndsALongQueryAsync(bool owner)
    {
        ProbeDatabase probe = await ProbeAsync("limit");
        TimeSpan limit = TimeSpan.FromSeconds(4);
        FirebirdDatabase source = owner ? probe.Source : new FirebirdDatabase("probe", probe.Database.Reader, null);
        Stopwatch elapsed = Stopwatch.StartNew();

        Task<long> read = CountAsync(ProbeDatabase.Reader(limit), source, CancellationToken.None);
        await UntilAsync(async () => await CountOfAsync(probe, StudioStatements) > 0, read);

        await FluentActions.Awaiting(() => read).Should().ThrowAsync<StudioSourceTimeoutException>();
        elapsed.Elapsed.Should().BeGreaterThan(limit - TimeSpan.FromSeconds(1));

        // A login that may not delete there has no statement left to stop from 4.0; on 3.0 it has the provider's cancel.
        await UntilAsync(async () => await CountOfAsync(probe, StudioStatements) == 0);
        elapsed.Elapsed.Should().BeLessThan(limit + TimeSpan.FromSeconds(8));
    }

    private static Task<long> CountAsync(FirebirdReader reader, FirebirdDatabase source, CancellationToken cancellationToken) =>
        reader.ReadAsync(source, static (session, token) => CountInAsync(session, Forever, token), cancellationToken);

    private static async Task<long> CountInAsync(FirebirdReadSession session, string sql, CancellationToken cancellationToken)
    {
        FirebirdRows rows = await session.CreateCommand(sql).ExecuteReaderAsync(cancellationToken);
        await rows.ReadAsync(cancellationToken);
        return Convert.ToInt64(rows.GetValue(0), CultureInfo.InvariantCulture);
    }

    private static Task<long> CountOfAsync(ProbeDatabase probe, string sql) => CountOfAsync(probe.Database.Observer, sql);

    private static async Task<long> CountOfAsync(string connectionString, string sql) =>
        Convert.ToInt64(await FirebirdServer.ScalarAsync(connectionString, sql), CultureInfo.InvariantCulture);

    private static async Task UntilAsync(Func<Task<bool>> condition, Task? read = null)
    {
        Stopwatch elapsed = Stopwatch.StartNew();

        while (!await condition())
        {
            if (read is { IsCompleted: true })
            {
                await read;
                throw new InvalidOperationException("The read ended before what was waited for happened.");
            }

            elapsed.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(30), "waited for a condition");
            await Task.Yield();
        }
    }
}
