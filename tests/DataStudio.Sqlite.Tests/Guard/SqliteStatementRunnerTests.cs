using System.Diagnostics;

using Microsoft.Data.Sqlite;

using DataStudio.Database.Services;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Guard;

/// <summary>D52's fourth layer: a statement that does not end is interrupted, on the caller's cancellation and on the budget, and the work does not run on the caller's thread.</summary>
public class SqliteStatementRunnerTests
{
    /// <summary>A statement that never ends: counting to infinity.</summary>
    private const string Runaway = "WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c) SELECT count(*) FROM c";

    private static readonly TimeSpan Promptly = TimeSpan.FromMilliseconds(250);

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

    [Fact]
    public async Task A_runaway_statement_stops_within_250_ms_of_the_budget_as_a_studio_source_timeout_exception_that_names_it()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        SqliteStatementRunner runner = new(TimeSpan.FromMilliseconds(300));

        Stopwatch watch = Stopwatch.StartNew();
        StudioSourceTimeoutException timeout = await Assert.ThrowsAsync<StudioSourceTimeoutException>(
            () => runner.RunAsync(TestDatabase.HostString(path), connection => TestDatabase.Scalar(connection, Runaway), CancellationToken.None));
        watch.Stop();

        timeout.Message.Should().Contain("0.3 s");
        timeout.InnerException.Should().BeOfType<SqliteException>().Which.SqliteErrorCode.Should().Be(9);
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(300) + Promptly);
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

        await Assert.ThrowsAsync<InvalidOperationException>(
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
