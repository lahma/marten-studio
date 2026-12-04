using System.Diagnostics;

using Microsoft.Data.Sqlite;

using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Guard;

/// <summary>
/// REVIEW-1B, finding 3: one statement such as <c>SELECT randomblob(900000000)</c> makes SQLite allocate a gigabyte inside the host's process, and an interrupt cannot stop a single
/// allocation. The studio's connection sets <c>SQLITE_LIMIT_LENGTH</c> to <see cref="SqliteReadConnection.MaxValueBytes" />, so such a statement fails with <c>SQLITE_TOOBIG</c> at once.
/// </summary>
public class SqliteValueLengthTests
{
    private const int TooBig = 18;

    private static readonly SqliteStatementRunner Runner = new(TimeSpan.FromSeconds(20));

    [Fact]
    public void The_limit_is_sixty_four_mebibytes()
    {
        SqliteReadConnection.MaxValueBytes.Should().Be(64 * 1024 * 1024);
    }

    [Theory]
    [InlineData("SELECT randomblob(100000000)")]
    [InlineData("SELECT zeroblob(100000000)")]
    [InlineData("SELECT printf('%.*c', 100000000, 'x')")]
    [InlineData("SELECT length(randomblob(900000000))")]
    [InlineData("SELECT replace(printf('%.*c', 60000000, 'x'), 'x', 'xxxx')")]
    public async Task A_statement_that_builds_a_value_past_the_limit_fails_with_toobig_at_once_and_the_connection_stays_usable(string sql)
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);
        Stopwatch watch = Stopwatch.StartNew();

        (int code, long afterwards) = await Runner.RunAsync(
            TestDatabase.HostString(path),
            connection =>
            {
                int failure = 0;

                try
                {
                    TestDatabase.Run(connection, sql);
                }
                catch (SqliteException e)
                {
                    failure = e.SqliteErrorCode;
                }

                return (failure, TestDatabase.Scalar(connection, "SELECT count(*) FROM t"));
            },
            CancellationToken.None);

        watch.Stop();

        code.Should().Be(TooBig, "string or blob too big");
        afterwards.Should().Be(100, "the same connection answers the next statement");
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5), "the refusal is made before the value is built");
    }

    [Fact]
    public async Task A_value_at_the_limit_is_still_built_and_one_byte_more_is_not()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        (long atLimit, int pastLimit) = await Runner.RunAsync(
            TestDatabase.HostString(path),
            connection =>
            {
                long length = TestDatabase.Scalar(connection, "SELECT length(zeroblob(" + SqliteReadConnection.MaxValueBytes + "))");
                int failure = 0;

                try
                {
                    TestDatabase.Run(connection, "SELECT length(zeroblob(" + (SqliteReadConnection.MaxValueBytes + 1L) + "))");
                }
                catch (SqliteException e)
                {
                    failure = e.SqliteErrorCode;
                }

                return (length, failure);
            },
            CancellationToken.None);

        atLimit.Should().Be(SqliteReadConnection.MaxValueBytes);
        pastLimit.Should().Be(TooBig);
    }

    /// <summary>
    /// The price, measured: the limit is on what the connection reads as well as what it builds. A value the host stored that is longer than the limit cannot be selected - the
    /// statement fails with SQLITE_TOOBIG, "string or blob too big", which is what the page would get - but <c>length()</c> of it and every other column of its row can. The module
    /// never shows a value that size, so this is accepted.
    /// </summary>
    [Fact]
    public async Task A_stored_value_longer_than_the_limit_cannot_be_selected_but_its_length_and_its_row_can()
    {
        using TempFolder folder = new();
        string path = TestDatabase.Create(folder);

        using (SqliteConnection host = new(TestDatabase.HostString(path)))
        {
            host.Open();
            TestDatabase.Execute(host, "CREATE TABLE big (id INTEGER PRIMARY KEY, b BLOB)");
            TestDatabase.Execute(host, "INSERT INTO big (id, b) VALUES (1, zeroblob(80000000))");
        }

        (int select, long length, long id, long rows) = await Runner.RunAsync(
            TestDatabase.HostString(path),
            connection =>
            {
                int failure = 0;
                string? message = null;

                try
                {
                    TestDatabase.Run(connection, "SELECT b FROM big");
                }
                catch (SqliteException e)
                {
                    failure = e.SqliteErrorCode;
                    message = e.Message;
                }

                failure.Should().Be(TooBig, message);

                return (
                    failure,
                    TestDatabase.Scalar(connection, "SELECT length(b) FROM big"),
                    TestDatabase.Scalar(connection, "SELECT id FROM big"),
                    TestDatabase.Run(connection, "SELECT id FROM big"));
            },
            CancellationToken.None);

        select.Should().Be(TooBig);
        length.Should().Be(80_000_000);
        id.Should().Be(1);
        rows.Should().Be(1);
    }
}
