using Microsoft.Data.Sqlite;

using SQLitePCL;

using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Guard;

/// <summary>
/// What a studio read does to the host (D52): nothing the host can see. A file gets a cache of its own whatever the host's string says, because in the host's shared cache the locks are
/// table locks that do not wait; and the transactions the guard still allows (plain <c>BEGIN</c>, <c>SAVEPOINT</c>) end with the call, while the ones that take a write lock are refused.
/// </summary>
public class SqliteHostIsolationTests
{
    private const int Locked = 6;
    private const int Busy = 5;
    private const int ReadOnly = 8;

    private static readonly SqliteStatementRunner Runner = new(TimeSpan.FromSeconds(20));

    [Theory]
    [InlineData("Data Source=h.db;Cache=Shared")]
    [InlineData("Data Source=h.db;Cache=Default")]
    [InlineData("Data Source=h.db;Cache=Private")]
    [InlineData("Data Source=h.db")]
    [InlineData("Data Source=file:h.db?cache=shared")]
    [InlineData("Data Source=file:h.db?mode=rwc&CACHE=SHARED")]
    public void A_file_always_gets_a_private_cache(string hostString)
    {
        using SqliteReadConnection connection = SqliteReadConnection.Create(hostString);

        SqliteConnectionStringBuilder built = new(connection.ConnectionString);

        built.Cache.Should().Be(SqliteCacheMode.Private);
        built.DataSource.Should().NotContainEquivalentOf("cache=shared");
    }

    [Fact]
    public void A_uri_that_asks_for_a_private_cache_keeps_asking_for_it()
    {
        using SqliteReadConnection connection = SqliteReadConnection.Create("Data Source=file:h.db?cache=shared");

        new SqliteConnectionStringBuilder(connection.ConnectionString).DataSource.Should().Contain("cache=private");
    }

    [Fact]
    public void A_named_shared_cache_memory_database_keeps_its_shared_cache_because_it_is_reachable_through_nothing_else()
    {
        using SqliteReadConnection connection = SqliteReadConnection.Create("Data Source=ds_named;Mode=Memory;Cache=Shared");

        SqliteConnectionStringBuilder built = new(connection.ConnectionString);

        built.Cache.Should().Be(SqliteCacheMode.Shared);
        built.Mode.Should().Be(SqliteOpenMode.Memory);
    }

    /// <summary>The host shares its cache, as <c>Cache=Shared</c> or a <c>cache=shared</c> URI says; the studio reads while the host writes, and the host never sees a table lock.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task A_studio_read_holding_a_statement_never_fails_the_hosts_writer_with_a_table_lock(bool wal, bool uri)
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: wal);
        string host = HostSharingItsCache(path, uri);

        using SqliteConnection hostConnection = new(host);
        hostConnection.Open();

        SqliteException? seen = await Runner.RunAsync(
            host,
            studio =>
            {
                using SqliteCommand command = studio.CreateCommand();
                command.CommandText = "SELECT * FROM t";
                using SqliteDataReader reader = command.ExecuteReader();
                reader.Read();

                // The studio's statement is open, and the host writes now.
                return Attempt(() => TestDatabase.Execute(hostConnection, "INSERT INTO t (x) VALUES ('host')"));
            },
            CancellationToken.None);

        if (wal)
        {
            seen.Should().BeNull("in WAL a reader never blocks a writer, and a private cache takes no table lock");
        }
        else
        {
            // The rollback journal makes the writer wait for the reader's file lock (SQLITE_BUSY after its timeout); a table lock (SQLITE_LOCKED) is what the shared cache would have said.
            seen?.SqliteErrorCode.Should().Be(Busy);
        }

        seen?.SqliteErrorCode.Should().NotBe(Locked);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task A_host_transaction_with_an_uncommitted_write_never_fails_the_studios_read_with_a_table_lock(bool wal, bool uri)
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: wal);
        string host = HostSharingItsCache(path, uri);

        using SqliteConnection hostConnection = new(host);
        hostConnection.Open();
        using SqliteTransaction transaction = hostConnection.BeginTransaction();
        TestDatabase.Execute(hostConnection, "INSERT INTO t (x) VALUES ('uncommitted')");

        long count = await Runner.RunAsync(host, studio => TestDatabase.Scalar(studio, "SELECT count(*) FROM t"), CancellationToken.None);

        count.Should().Be(100, "the studio reads what is committed, and the host's open write does not stop it");
        transaction.Commit();
    }

    [Theory]
    [InlineData("BEGIN IMMEDIATE", false)]
    [InlineData("BEGIN EXCLUSIVE", false)]
    [InlineData("BEGIN IMMEDIATE", true)]
    [InlineData("BEGIN EXCLUSIVE", true)]
    public async Task A_transaction_that_takes_a_write_lock_is_refused_on_a_file_and_leaves_no_lock_the_hosts_writer_waits_on(string begin, bool wal)
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: wal);
        string host = TestDatabase.HostString(path) + ";Default Timeout=1";

        using SqliteConnection hostConnection = new(host);
        hostConnection.Open();

        // No time bound: the host's connection waits at most its 1 s Default Timeout, so a lock left behind makes its INSERT throw SQLITE_BUSY, and that is the assertion.
        (int? code, int autocommit) = await Runner.RunAsync(
            host,
            studio =>
            {
                SqliteException? refused = Attempt(() => TestDatabase.Execute(studio, begin));

                TestDatabase.Execute(hostConnection, "INSERT INTO t (x) VALUES ('host, during the call')");
                return (refused?.SqliteErrorCode, raw.sqlite3_get_autocommit(studio.Handle));
            },
            CancellationToken.None);

        code.Should().Be(ReadOnly, "the file is open read-only (and query_only is set): " + begin + " cannot take the write lock");
        autocommit.Should().Be(1, "the refused statement left no transaction open on the studio's connection");
    }

    [Theory]
    [InlineData("BEGIN IMMEDIATE")]
    [InlineData("BEGIN EXCLUSIVE")]
    public async Task A_transaction_that_takes_a_write_lock_is_refused_on_a_named_shared_cache_memory_database_too_and_the_hosts_writer_is_not_held_off(string begin)
    {
        string host = "Data Source=ds_tx_" + Guid.NewGuid().ToString("N") + ";Mode=Memory;Cache=Shared;Default Timeout=1";

        using SqliteConnection hostConnection = new(host);
        hostConnection.Open();
        TestDatabase.Execute(hostConnection, "CREATE TABLE t (id INTEGER PRIMARY KEY, x TEXT)");

        // No time bound: the host's connection waits at most its 1 s Default Timeout, so a lock left behind makes its INSERT throw SQLITE_BUSY, and that is the assertion.
        (int? code, int autocommit) = await Runner.RunAsync(
            host,
            studio =>
            {
                SqliteException? refused = Attempt(() => TestDatabase.Execute(studio, begin));

                TestDatabase.Execute(hostConnection, "INSERT INTO t (x) VALUES ('host, during the call')");
                return (refused?.SqliteErrorCode, raw.sqlite3_get_autocommit(studio.Handle));
            },
            CancellationToken.None);

        code.Should().Be(ReadOnly, "query_only refuses the write lock where the open mode cannot");
        autocommit.Should().Be(1, "the refused statement left no transaction open on the studio's connection");
    }

    /// <summary>
    /// Measured, and why <c>TRANSACTION</c> and <c>SAVEPOINT</c> stay allowed on a named shared-cache memory database too: a plain <c>BEGIN</c> (or a savepoint) that is not ended keeps
    /// its read locks until the connection closes - the table locks fail the host's writer at once while the call runs - but the runner closes the connection when the call ends, so no
    /// lock outlives it and the call is bounded by the budget.
    /// </summary>
    [Theory]
    [InlineData("BEGIN", true)]
    [InlineData("SAVEPOINT a", true)]
    [InlineData("BEGIN", false)]
    [InlineData("SAVEPOINT a", false)]
    public async Task A_transaction_left_open_by_the_work_ends_with_the_call_and_the_hosts_writer_then_writes_at_once(string begin, bool memory)
    {
        using TempFolder folder = new();
        string host = memory
            ? "Data Source=ds_open_" + Guid.NewGuid().ToString("N") + ";Mode=Memory;Cache=Shared;Default Timeout=1"
            : TestDatabase.HostString(TestDatabase.Create(folder)) + ";Default Timeout=1";

        using SqliteConnection hostConnection = new(host);
        hostConnection.Open();

        if (memory)
        {
            TestDatabase.Execute(hostConnection, "CREATE TABLE t (id INTEGER PRIMARY KEY, x TEXT)");
            TestDatabase.Execute(hostConnection, "INSERT INTO t (x) VALUES ('a')");
        }

        // Inside the call the lock is held: that is the call's own cost, bounded by the budget.
        SqliteException? during = await Runner.RunAsync(
            host,
            studio =>
            {
                TestDatabase.Execute(studio, begin);
                TestDatabase.Run(studio, "SELECT * FROM t");
                return Attempt(() => TestDatabase.Execute(hostConnection, "INSERT INTO t (x) VALUES ('host, during the call')"));
            },
            CancellationToken.None);

        during.Should().NotBeNull("the open transaction's read lock is held until the call ends");

        // No time bound: the runner closed the connection and the lock went with it, so the host's writer (1 s Default Timeout) writes without an exception.
        Action write = () => TestDatabase.Execute(hostConnection, "INSERT INTO t (x) VALUES ('host, after the call')");
        write.Should().NotThrow("the runner closed the connection, and the lock went with it");
    }

    private static string HostSharingItsCache(string path, bool uri) =>
        uri
            ? "Data Source=file:" + path.Replace((char) 92, '/') + "?cache=shared;Pooling=False;Default Timeout=1"
            : "Data Source=" + path + ";Cache=Shared;Pooling=False;Default Timeout=1";

    private static SqliteException? Attempt(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (SqliteException exception)
        {
            return exception;
        }
    }
}
