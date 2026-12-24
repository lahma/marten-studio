using Microsoft.Data.Sqlite;

using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Guard;

/// <summary>
/// D52's four layers, each rule on a real file. A refused statement must be refused <em>by the authorizer</em> (its words are SQLite's "not authorized" or
/// "authorization denied"), never by the read-only open's own "attempt to write a readonly database", so that a test fails when the layer it is about is
/// removed.
/// </summary>
public class SqliteReadGuardTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(20);

    private static SqliteStatementRunner Runner() => new(Budget);

    /// <summary>Every statement of the guard's list that writes, attaches, loads or reconfigures. <c>{dir}</c> is the test's own folder.</summary>
    [Theory]
    [InlineData("INSERT INTO t (x) VALUES ('new')")]
    [InlineData("UPDATE t SET x = 'changed'")]
    [InlineData("DELETE FROM t")]
    [InlineData("CREATE TABLE z (a)")]
    [InlineData("CREATE TEMP TABLE z (a)")]
    [InlineData("CREATE INDEX ix_other ON t (id)")]
    [InlineData("DROP TABLE t")]
    [InlineData("ALTER TABLE t ADD COLUMN q")]
    [InlineData("ATTACH '{unique}.db' AS other")]
    [InlineData("ATTACH '{dir}/{unique}.db' AS other")]
    [InlineData("ATTACH ':memory:' AS other")]
    [InlineData("DETACH other")]
    [InlineData("VACUUM")]
    [InlineData("VACUUM INTO '{dir}/copy.db'")]
    [InlineData("ANALYZE")]
    [InlineData("REINDEX")]
    [InlineData("PRAGMA query_only = 0")]
    [InlineData("PRAGMA journal_mode = DELETE")]
    [InlineData("PRAGMA user_version = 7")]
    [InlineData("PRAGMA optimize")]
    [InlineData("PRAGMA wal_checkpoint")]
    [InlineData("PRAGMA wal_checkpoint(TRUNCATE)")]
    [InlineData("PRAGMA incremental_vacuum")]
    [InlineData("PRAGMA shrink_memory")]
    public async Task A_statement_that_writes_attaches_or_reconfigures_is_refused_by_the_authorizer_and_the_file_is_not_touched(string sql)
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        IReadOnlyDictionary<string, string> before = TestDatabase.Fingerprint(path);

        // A name of this call's own, so that no earlier run's file can stand in for the one a failing guard would have made.
        string unique = "ds_attach_" + Guid.NewGuid().ToString("N");
        string statement = sql.Replace("{dir}", folder.Slashed, StringComparison.Ordinal).Replace("{unique}", unique, StringComparison.Ordinal);

        SqliteException refused = await Assert.ThrowsAsync<SqliteException>(
            () => Runner().RunAsync(TestDatabase.HostString(path), connection => TestDatabase.Run(connection, statement), CancellationToken.None));

        refused.Message.Should().Match("*authoriz*", "the authorizer refuses it, not the read-only open: " + refused.Message);
        TestDatabase.Fingerprint(path).Should().BeEquivalentTo(before, "a refused statement changes no byte of the file, its journal or its WAL");
        File.Exists(folder.File("copy.db")).Should().BeFalse("VACUUM INTO writes a copy to any path the process can write, unless the authorizer refuses ATTACH");

        // ATTACH of a relative path would create it where SQLite resolves it - the process's current directory - and an absolute one where it says: look in both, and in the database's folder.
        File.Exists(folder.File(unique + ".db")).Should().BeFalse("ATTACH of a path must not create it, in the database's folder");
        File.Exists(Path.Combine(Directory.GetCurrentDirectory(), unique + ".db")).Should().BeFalse("ATTACH of a path must not create it, in the process's current directory");
    }

    /// <summary>
    /// The authorizer's own refusal of a function (<c>not authorized to use function</c>), not SQLite's refusal of extension loading when it is off, whose words are also "not authorized":
    /// so that the row fails when the function rule is removed.
    /// </summary>
    [Theory]
    [InlineData("SELECT load_extension('x')")]
    [InlineData("SELECT load_extension('x', 'y')")]
    [InlineData("SELECT LOAD_EXTENSION('x')")]
    [InlineData("SELECT fts3_tokenizer('simple')")]
    public async Task A_function_that_loads_code_is_refused_by_the_authorizers_function_rule(string sql)
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        SqliteException refused = await Assert.ThrowsAsync<SqliteException>(
            () => Runner().RunAsync(TestDatabase.HostString(path), connection => TestDatabase.Run(connection, sql), CancellationToken.None));

        refused.Message.Should().Match("*not authorized to use function*");
    }

    [Theory]
    [InlineData("SELECT count(*) FROM t", 1)]
    [InlineData("WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c WHERE x < 10) SELECT x FROM c", 10)]
    [InlineData("EXPLAIN QUERY PLAN SELECT * FROM t WHERE x = 'row1'", 1)]
    [InlineData("EXPLAIN SELECT * FROM t", -1)]
    [InlineData("PRAGMA journal_mode", 1)]
    [InlineData("PRAGMA JOURNAL_MODE", 1)]
    [InlineData("PRAGMA user_version", 1)]
    [InlineData("PRAGMA page_count", 1)]
    [InlineData("PRAGMA integrity_check", 1)]
    [InlineData("PRAGMA quick_check", 1)]
    [InlineData("PRAGMA table_info(t)", 3)]
    [InlineData("PRAGMA foreign_key_check", 0)]
    [InlineData("SELECT * FROM pragma_table_xinfo('t')", 3)]
    [InlineData("SELECT * FROM pragma_table_info('t')", 3)]
    [InlineData("SELECT * FROM pragma_index_list('t')", 1)]
    [InlineData("SELECT * FROM pragma_index_xinfo('ix_t_x')", 2)]
    [InlineData("SELECT * FROM pragma_foreign_key_list('t')", 1)]
    [InlineData("SELECT * FROM pragma_table_list", -1)]
    [InlineData("SELECT json_extract('{\"a\":1}', '$.a'), sqlite_version(), upper('x')", 1)]
    [InlineData("BEGIN", 0)]
    public async Task A_read_works(string sql, int rows)
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        int answered = await Runner().RunAsync(TestDatabase.HostString(path), connection => TestDatabase.Run(connection, sql), CancellationToken.None);

        // -1: what it lists differs between SQLite builds (opcodes, the schema's own tables); that it answers is what is asserted.
        if (rows < 0)
        {
            answered.Should().BeGreaterThan(0);
        }
        else
        {
            answered.Should().Be(rows);
        }
    }

    [Fact]
    public async Task The_file_is_opened_read_only_even_when_the_host_says_read_write_create_so_a_missing_file_is_refused_and_never_created()
    {
        using TempFolder folder = new();
        string missing = folder.File("missing.db");

        SqliteException refused = await Assert.ThrowsAsync<SqliteException>(
            () => Runner().RunAsync("Data Source=" + missing + ";Mode=ReadWriteCreate", connection => TestDatabase.Run(connection, "SELECT 1"), CancellationToken.None));

        refused.SqliteErrorCode.Should().Be(14, "unable to open database file");
        File.Exists(missing).Should().BeFalse("a read must not create the database");
        Directory.GetFiles(folder.Path).Should().BeEmpty();
    }

    [Fact]
    public void The_connection_keeps_the_hosts_keywords_and_forces_read_only_no_pooling_and_a_short_busy_timeout()
    {
        using SqliteReadConnection connection = SqliteReadConnection.Create(
            "Data Source=host.db;Mode=ReadWriteCreate;Pooling=True;Default Timeout=30;Foreign Keys=True;Cache=Private");

        SqliteConnectionStringBuilder built = new(connection.ConnectionString);

        built.Mode.Should().Be(SqliteOpenMode.ReadOnly);
        built.Pooling.Should().BeFalse();
        built.DefaultTimeout.Should().Be(2);
        built.ForeignKeys.Should().BeTrue("every other keyword the host set is kept");
        built.Cache.Should().Be(SqliteCacheMode.Private);
        built.DataSource.Should().Be("host.db");
    }

    [Fact]
    public async Task The_connection_is_query_only_and_has_the_authorizer_installed_when_it_is_open()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        long queryOnly = await Runner().RunAsync(TestDatabase.HostString(path), connection => TestDatabase.Scalar(connection, "PRAGMA query_only"), CancellationToken.None);

        queryOnly.Should().Be(1);

        // query_only alone lets a TEMP table be made (it guards the file, not the temp database): only the authorizer refuses it, so this is what proves the authorizer is installed.
        SqliteException refused = await Assert.ThrowsAsync<SqliteException>(
            () => Runner().RunAsync(TestDatabase.HostString(path), connection => TestDatabase.Run(connection, "CREATE TEMP TABLE probe (a)"), CancellationToken.None));

        refused.Message.Should().Match("*not authorized*");
    }

    [Fact]
    public void A_connection_that_opened_is_guarded_and_close_closes_it()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        using SqliteReadConnection connection = SqliteReadConnection.Create(TestDatabase.HostString(path));
        connection.Open();
        connection.State.Should().Be(System.Data.ConnectionState.Open);

        connection.Close();
        connection.State.Should().Be(System.Data.ConnectionState.Closed);
    }

    [Theory]
    [InlineData("Data Source=:memory:")]
    [InlineData("Data Source=:MEMORY:")]
    [InlineData("Data Source=")]
    [InlineData("Data Source=private;Mode=Memory")]
    [InlineData("Data Source=file::memory:")]
    [InlineData("Data Source=file::memory:?cache=private")]
    [InlineData("Data Source=file::memory:?mode=memory")]
    [InlineData("Data Source=FILE::MEMORY:")]
    [InlineData("Data Source=file:x?mode=memory")]
    public void A_private_in_memory_database_is_refused_with_the_words_that_say_it_cannot_be_reached(string hostString)
    {
        InvalidOperationException refused = Assert.ThrowsAny<InvalidOperationException>(() => SqliteReadConnection.Create(hostString));

        refused.Message.Should().Contain("private in-memory database").And.Contain("cannot read it");
    }

    [Fact]
    public async Task A_named_shared_cache_memory_database_is_read_and_its_writes_are_refused()
    {
        string hostString = "Data Source=ds_sqlite_shared_" + Guid.NewGuid().ToString("N") + ";Mode=Memory;Cache=Shared";

        // The database lives while one connection holds it: the host's.
        using SqliteConnection host = new(hostString);
        host.Open();
        TestDatabase.Execute(host, "CREATE TABLE t (id INTEGER PRIMARY KEY, x TEXT)");
        TestDatabase.Execute(host, "INSERT INTO t (x) VALUES ('a')");

        int rows = await Runner().RunAsync(hostString, connection => TestDatabase.Run(connection, "SELECT * FROM t"), CancellationToken.None);
        rows.Should().Be(1);

        SqliteReadConnection kept = SqliteReadConnection.Create(hostString);
        new SqliteConnectionStringBuilder(kept.ConnectionString).Mode.Should().Be(SqliteOpenMode.Memory, "a shared-cache memory database cannot be opened read-only, so layers 2 and 3 guard it");
        kept.Dispose();

        foreach (string sql in new[] { "INSERT INTO t (x) VALUES ('b')", "PRAGMA query_only = 0", "DROP TABLE t" })
        {
            SqliteException refused = await Assert.ThrowsAsync<SqliteException>(
                () => Runner().RunAsync(hostString, connection => TestDatabase.Run(connection, sql), CancellationToken.None));
            refused.Message.Should().Match("*authoriz*");
        }

        TestDatabase.Scalar(host, "SELECT count(*) FROM t").Should().Be(1, "the host's data is untouched");
    }

    /// <summary>
    /// <c>file::memory:?cache=shared</c> is the one shared-cache memory database every connection of the process that opens the same URI reaches, so it is read like a named one
    /// (kept as memory, guarded by layers 2 and 3); without <c>cache=shared</c> it is private and refused (see the theory above). REVIEW-1B, finding 4.
    /// </summary>
    [Theory]
    [InlineData("Data Source=file::memory:?cache=shared")]
    [InlineData("Data Source=file::memory:;Cache=Shared")]
    public async Task The_unnamed_shared_cache_memory_database_is_read_and_its_writes_are_refused(string hostString)
    {
        // The database lives while one connection holds it: the host's.
        using SqliteConnection host = new(hostString + (hostString.Contains("Cache=Shared", StringComparison.Ordinal) ? string.Empty : ";Cache=Shared"));
        host.Open();
        TestDatabase.Execute(host, "CREATE TABLE ds_unnamed_" + Guid.NewGuid().ToString("N") + " (id INTEGER PRIMARY KEY)");
        TestDatabase.Execute(host, "CREATE TABLE t (id INTEGER PRIMARY KEY, x TEXT)");
        TestDatabase.Execute(host, "INSERT INTO t (x) VALUES ('a')");

        try
        {
            using (SqliteReadConnection created = SqliteReadConnection.Create(hostString))
            {
                new SqliteConnectionStringBuilder(created.ConnectionString).Mode.Should().Be(SqliteOpenMode.Memory, "it cannot be opened read-only, so layers 2 and 3 guard it");
            }

            (await Runner().RunAsync(hostString, connection => TestDatabase.Run(connection, "SELECT * FROM t"), CancellationToken.None)).Should().Be(1);

            foreach (string sql in new[] { "INSERT INTO t (x) VALUES ('b')", "PRAGMA query_only = 0", "DROP TABLE t", "CREATE TEMP TABLE z (a)" })
            {
                SqliteException refused = await Assert.ThrowsAsync<SqliteException>(
                    () => Runner().RunAsync(hostString, connection => TestDatabase.Run(connection, sql), CancellationToken.None));
                refused.Message.Should().Match("*authoriz*");
            }

            TestDatabase.Scalar(host, "SELECT count(*) FROM t").Should().Be(1, "the host's data is untouched");
        }
        finally
        {
            TestDatabase.Execute(host, "DROP TABLE IF EXISTS t");
        }
    }

    [Fact]
    public async Task A_studio_read_leaves_the_hosts_read_write_pool_alone_and_the_host_can_write_through_its_own_pooled_string()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        string pooledHost = "Data Source=" + path;

        // The host's own connection is pooled and has been used, so a poisoned handle would be handed back to it. (The studio's string is always read-only, so it can never be
        // this one: that the studio shares no pool with a host's is proved by the theory below, whose host string is the studio's own.)
        using (SqliteConnection first = new(pooledHost))
        {
            first.Open();
            TestDatabase.Scalar(first, "SELECT count(*) FROM t");
        }

        await Runner().RunAsync(pooledHost, connection => TestDatabase.Run(connection, "SELECT * FROM t"), CancellationToken.None);

        using SqliteConnection again = new(pooledHost);
        again.Open();
        TestDatabase.Scalar(again, "PRAGMA query_only").Should().Be(0);
        TestDatabase.Execute(again, "INSERT INTO t (x) VALUES ('host writes')");
        TestDatabase.Execute(again, "ATTACH ':memory:' AS scratch");

        // This test's own pool, and only it: the connection that closes next is then disposed and not pooled.
        SqliteConnection.ClearPool(again);
    }

    /// <summary>
    /// The proof of <c>Pooling=False</c>: the host's string is the studio's own - the same keywords, minus the one that says no pool - so that, were the studio's connection pooled, it
    /// would share the host's pool and leave <c>query_only</c> and the authorizer on the connection the host gets next. The host's string differs from the studio's only by that keyword
    /// (a pool is keyed on the string), so this fails when the studio stops writing <c>Pooling=False</c>.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_studio_read_never_hands_its_guard_to_a_pooled_connection_the_host_opens_with_the_same_keywords(bool wal)
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: wal);

        SqliteConnectionStringBuilder sameKeywords;

        // The host's own string says nothing about pooling (it is on by default), so whether the studio's connection is pooled is the studio's own doing.
        string hostString = "Data Source=" + path;

        using (SqliteReadConnection studio = SqliteReadConnection.Create(hostString))
        {
            sameKeywords = new(studio.ConnectionString);
        }

        sameKeywords.Remove("Pooling");

        // The host's pooled form of the studio's string: read-only, as the studio's is, and with the pool the studio would have shared.
        string hostPooled = sameKeywords.ToString();

        using (SqliteConnection first = new(hostPooled))
        {
            first.Open();
            TestDatabase.Scalar(first, "SELECT count(*) FROM t");
        }

        await Runner().RunAsync(hostString, connection => TestDatabase.Run(connection, "SELECT * FROM t"), CancellationToken.None);

        using SqliteConnection again = new(hostPooled);
        again.Open();
        TestDatabase.Scalar(again, "PRAGMA query_only").Should().Be(0, "the host's connection has no query_only");
        TestDatabase.Execute(again, "ATTACH ':memory:' AS scratch");
        TestDatabase.Execute(again, "CREATE TEMP TABLE scratch_t (a)");

        // This test's own pool, and only it: the connection that closes next is then disposed and not pooled.
        SqliteConnection.ClearPool(again);
    }

    [Fact]
    public async Task A_rollback_journal_writer_of_the_host_is_not_held_off_after_a_studio_read_returned_even_when_the_work_left_a_reader_open()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        // The work leaves a transaction and a statement open, as a careless caller would; the runner ends the connection with the call.
        await Runner().RunAsync(
            TestDatabase.HostString(path),
            connection =>
            {
                TestDatabase.Execute(connection, "BEGIN");
                SqliteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT * FROM t";
                SqliteDataReader reader = command.ExecuteReader();
                reader.Read();
                return reader.FieldCount;
            },
            CancellationToken.None);

        // A one-second busy timeout, never 0: in Microsoft.Data.Sqlite "Default Timeout=0" means retry for ever, so the bug this guards, returning, would hang the run and not fail it.
        // A lock the studio's connection still held would refuse the writer (SQLITE_BUSY) after that second, so the write succeeding is the proof that the call ended with its
        // connection - and it says nothing of how fast any thread was scheduled.
        using SqliteConnection host = new("Data Source=" + path + ";Pooling=False;Default Timeout=1");
        host.Open();

        long before = TestDatabase.Scalar(host, "SELECT count(*) FROM t");
        Action write = () => TestDatabase.Execute(host, "INSERT INTO t (x) VALUES ('after')");

        write.Should().NotThrow("the studio's connection was closed with the call, so nothing holds the file");
        TestDatabase.Scalar(host, "SELECT count(*) FROM t").Should().Be(before + 1);
    }

    [Fact]
    public async Task A_wal_checkpoint_of_the_host_empties_the_wal_after_a_studio_read_returned()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: true);

        // The host keeps a connection open, as an application does, so the WAL is not removed when the studio's connection closes.
        using SqliteConnection host = new(TestDatabase.HostString(path));
        host.Open();
        TestDatabase.Execute(host, "PRAGMA wal_autocheckpoint = 0");

        for (int i = 0; i < 200; i++)
        {
            TestDatabase.Execute(host, "INSERT INTO t (x) VALUES ('wal row " + i + "')");
        }

        new FileInfo(path + "-wal").Length.Should().BeGreaterThan(0);

        await Runner().RunAsync(
            TestDatabase.HostString(path),
            connection =>
            {
                SqliteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT * FROM t";
                SqliteDataReader reader = command.ExecuteReader();
                reader.Read();
                return reader.FieldCount;
            },
            CancellationToken.None);

        using SqliteCommand checkpoint = host.CreateCommand();
        checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
        using SqliteDataReader result = checkpoint.ExecuteReader();
        result.Read();

        result.GetInt32(0).Should().Be(0, "the checkpoint was not blocked by a reader the studio left behind");
        new FileInfo(path + "-wal").Length.Should().Be(0);
    }

    [Fact]
    public async Task A_wal_database_is_read_without_a_byte_written_to_the_wal_or_the_file()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder, wal: true);

        using SqliteConnection host = new(TestDatabase.HostString(path));
        host.Open();
        TestDatabase.Execute(host, "PRAGMA wal_autocheckpoint = 0");
        TestDatabase.Execute(host, "INSERT INTO t (x) VALUES ('in the wal')");

        IReadOnlyDictionary<string, string> before = TestDatabase.Fingerprint(path);

        int rows = await Runner().RunAsync(TestDatabase.HostString(path), connection => TestDatabase.Run(connection, "SELECT * FROM t"), CancellationToken.None);
        rows.Should().Be(101);

        TestDatabase.Fingerprint(path).Should().BeEquivalentTo(before);
    }
}
