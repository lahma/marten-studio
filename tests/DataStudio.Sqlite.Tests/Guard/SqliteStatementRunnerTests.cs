using System.Diagnostics;

using Microsoft.Data.Sqlite;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Guard;

/// <summary>D52's fourth layer: a statement that does not end is interrupted, on the caller's cancellation and on the budget, and the work does not run on the caller's thread.</summary>
public class SqliteStatementRunnerTests
{
    /// <summary>A statement that never ends: counting to infinity.</summary>
    private const string Runaway = "WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c) SELECT count(*) FROM c";

    private static readonly TimeSpan Promptly = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task A_database_file_that_is_not_there_is_refused_in_the_modules_words_on_every_read_and_is_not_made()
    {
        using TempFolder folder = new();
        string path = folder.File("missing.db");
        SqliteDatabase database = new("gone", TestDatabase.HostString(path), null);
        SqliteStatementRunner runner = new(TimeSpan.FromSeconds(10));

        StudioSourceRefusedException refused = await Assert.ThrowsAsync<StudioSourceRefusedException>(
            () => runner.RunAsync(database, _ => 1, TestContext.Current.CancellationToken));

        refused.Message.Should().Be("The database file does not exist yet, and looking creates nothing.");
        SqliteEngine.Instance.IsCatalogFailure(refused).Should().BeTrue();
        SqliteEngine.Instance.DescribeCatalogFailure(refused, null).Should().Be(refused.Message, "Tables and Relationships say the same sentence");
        File.Exists(path).Should().BeFalse("the read connection never makes a file (D52)");
    }

    [Fact]
    public async Task A_runaway_statement_stops_within_250_ms_of_the_callers_cancellation_as_an_operation_canceled_exception()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        SqliteStatementRunner runner = new(TimeSpan.FromSeconds(60));
        using CancellationTokenSource cancel = new();

        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<long> call = runner.RunAsync(
            TestDatabase.HostString(path),
            connection =>
            {
                started.SetResult();
                return TestDatabase.Scalar(connection, Runaway);
            },
            cancel.Token);

        await started.Task;

        Stopwatch watch = Stopwatch.StartNew();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        watch.Stop();

        watch.Elapsed.Should().BeLessThan(Promptly);
    }

    /// <summary>
    /// How long a runaway may take to end after its budget on a loaded machine or a shared runner before it is said not to have been interrupted at all: it counts to infinity, so it
    /// ends only when it is stopped. A generous bound on purpose - this test asserts that the statement was interrupted, not how fast the scheduler woke the thread.
    /// </summary>
    private static readonly TimeSpan NeverEnds = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task A_runaway_statement_is_interrupted_when_the_budget_runs_out_as_a_studio_source_timeout_exception_that_names_it_and_leaves_no_transaction_open()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        TimeSpan budget = TimeSpan.FromMilliseconds(300);
        SqliteStatementRunner runner = new(budget);
        int autocommit = -1;

        Stopwatch watch = Stopwatch.StartNew();
        StudioSourceTimeoutException timeout = await Assert.ThrowsAsync<StudioSourceTimeoutException>(
            () => runner.RunAsync(
                TestDatabase.HostString(path),
                connection =>
                {
                    try
                    {
                        return TestDatabase.Scalar(connection, Runaway);
                    }
                    catch (SqliteException)
                    {
                        // Still inside the call: the connection is reachable, and an interrupted statement leaves it in autocommit - no transaction, no reader.
                        autocommit = SQLitePCL.raw.sqlite3_get_autocommit(connection.Handle);
                        throw;
                    }
                },
                CancellationToken.None));
        watch.Stop();

        timeout.Message.Should().Contain("0.3 s", "the sentence names the budget that ran out");
        timeout.InnerException.Should().BeOfType<SqliteException>().Which.SqliteErrorCode.Should().Be(9, "SQLITE_INTERRUPT");
        autocommit.Should().Be(1, "no transaction is left open by the interrupted statement");
        watch.Elapsed.Should().BeLessThan(budget + NeverEnds, "a runaway that counts to infinity ended only because it was interrupted");
    }

    [Fact]
    public async Task A_token_that_is_cancelled_before_the_call_runs_nothing()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        SqliteStatementRunner runner = new(TimeSpan.FromSeconds(5));
        bool ran = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runner.RunAsync(TestDatabase.HostString(path), connection => { ran = true; return 0; }, new CancellationToken(canceled: true)));

        ran.Should().BeFalse();
    }

    [Fact]
    public async Task The_work_runs_on_another_thread_than_the_callers()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        SqliteStatementRunner runner = new(TimeSpan.FromSeconds(5));

        // A thread of its own that blocks on the call, so the pool cannot hand the worker the caller's thread.
        (int caller, int worker) = await Task.Factory.StartNew(
            () =>
            {
                int callerThread = Environment.CurrentManagedThreadId;
                int workerThread = runner.RunAsync(TestDatabase.HostString(path), _ => Environment.CurrentManagedThreadId, CancellationToken.None).GetAwaiter().GetResult();
                return (callerThread, workerThread);
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        worker.Should().NotBe(caller);
    }

    [Fact]
    public async Task The_connection_is_closed_when_the_call_ends_even_when_the_work_throws()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        SqliteStatementRunner runner = new(TimeSpan.FromSeconds(5));
        SqliteConnection? seen = null;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => runner.RunAsync<int>(TestDatabase.HostString(path), connection => { seen = connection; throw new InvalidOperationException("the work failed"); }, CancellationToken.None));

        seen.Should().NotBeNull();
        seen!.State.Should().Be(System.Data.ConnectionState.Closed);
    }

    [Fact]
    public async Task A_reader_the_work_hands_back_is_closed_when_the_call_ends_because_the_connection_is_disposed_with_it()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        SqliteStatementRunner runner = new(TimeSpan.FromSeconds(5));

        // The contract: the work materializes what it reads inside the delegate. A reader that escapes is not usable.
        SqliteDataReader escaped = await runner.RunAsync(
            TestDatabase.HostString(path),
            connection =>
            {
                SqliteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT * FROM t";
                SqliteDataReader reader = command.ExecuteReader();
                reader.Read().Should().BeTrue("the reader works inside the delegate");
                return reader;
            },
            CancellationToken.None);

        escaped.IsClosed.Should().BeTrue();
        Assert.Throws<InvalidOperationException>(() => escaped.Read());
    }

    [Fact]
    public async Task A_database_whose_connection_is_not_the_guarded_one_is_refused()
    {
        SqliteStatementRunner runner = new(TimeSpan.FromSeconds(5));

        await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => runner.RunAsync(new UnguardedDatabase(), _ => 0, CancellationToken.None));
    }

    [Fact]
    public void A_budget_that_is_not_positive_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SqliteStatementRunner(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SqliteStatementRunner(TimeSpan.FromSeconds(-1)));
    }

    private sealed class UnguardedDatabase : DataStudio.Database.Services.Sources.IStudioDatabase
    {
        public string Identity => "x";

        public string Name => "x";

        public string Server => string.Empty;

        public System.Data.Common.DbDataSource? DataSource => null;

        public System.Data.Common.DbConnection CreateConnection(DataStudio.Database.Services.Sources.StudioConnectionUsage usage) => new SqliteConnection("Data Source=:memory:");
    }
}
