using System.Globalization;
using System.Text.RegularExpressions;

using Microsoft.Data.Sqlite;

using SQLitePCL;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// D52: the connection every read of the SQLite module goes through, and the real guard of the SQLite console. Four layers, each held by this class or the
/// one it installs: the file is opened <c>Mode=ReadOnly</c> (1), <c>PRAGMA query_only = 1</c> is set (2), <see cref="SqliteAuthorizer" /> is installed (3), and
/// <see cref="SqliteStatementRunner" /> bounds the time of every statement and ends the connection with the call (4).
/// </summary>
/// <remarks>
/// <para>
/// <b>Never a connection of the host's.</b> It is built from the host's connection string and never from the host's <c>DbDataSource</c>, and it is never
/// pooled (<c>Pooling=False</c>): on a pooled connection the guard outlives <c>Close()</c> and the host's next connection with the same string would inherit
/// <c>query_only</c> and the authorizer (SPIKE-P0, B3). It also clears the authorizer before it closes, belt and braces.
/// </para>
/// <para>
/// <b>A file gets a cache of its own.</b> Whatever <c>Cache</c> (or a URI's <c>cache=shared</c>) the host wrote, the studio's connection to a file is <c>Private</c>: in the host's shared
/// cache the locks are table locks that do not wait, and a studio read would fail the host's writer with <c>SQLITE_LOCKED</c>. A named shared-cache memory database is reachable
/// only through the shared cache, so it keeps it, and layers 2 and 3 guard it; there the transactions that take a write lock fail under <c>query_only</c>, and the ones that do not end with the
/// call (measured, <c>SqliteHostIsolationTests</c>).
/// </para>
/// <para>
/// <b>It waits for the host's writer for at most two seconds</b> (<c>Default Timeout</c>), not the 30 that Microsoft.Data.Sqlite defaults to, and 0 would mean
/// wait for ever there (B5). The host's own writer waits for a studio read for as long as the read holds a statement open, which is why no read transaction or
/// open reader outlives one call of the runner.
/// </para>
/// </remarks>
internal sealed partial class SqliteReadConnection : SqliteConnection
{
    /// <summary>The seconds a studio read waits for the host's writer (<c>Default Timeout</c>).</summary>
    internal const int BusyTimeoutSeconds = 2;

    /// <summary>
    /// The longest value, in bytes, one value of a statement of this connection may be (<c>SQLITE_LIMIT_LENGTH</c>): 64 MiB. SQLite's own default is a billion bytes, and one
    /// <c>randomblob(900000000)</c> makes it allocate about a gigabyte inside the host's process, which an interrupt cannot stop (REVIEW-1B, finding 3). A statement that would
    /// build a longer value fails with <c>SQLITE_TOOBIG</c> (18) at once, and the connection stays usable. The limit is per connection and touches no connection of the host's.
    /// </summary>
    /// <remarks>
    /// <b>The price:</b> the limit is on every value the connection builds <em>or reads</em>. A value a host stored that is longer than this cannot be selected (the statement fails
    /// with <c>SQLITE_TOOBIG</c>, "string or blob too big"), although <c>length()</c> of it and every other column of its row can; the module never shows a value that size.
    /// <c>SqliteReadGuardTests</c> measures it.
    /// </remarks>
    internal const int MaxValueBytes = 64 * 1024 * 1024;

    private bool authorizerInstalled;

    private SqliteReadConnection(string connectionString)
        : base(connectionString)
    {
    }

    /// <summary>
    /// Builds an unopened read connection from the host's connection string: <c>Mode=ReadOnly</c>, no pooling, a two-second busy timeout, and every other keyword the host set
    /// kept (<c>Password</c>, <c>Cache</c>, <c>Foreign Keys</c>, ...).
    /// </summary>
    /// <param name="hostConnectionString">The host's own connection string, which never leaves this class's caller.</param>
    /// <exception cref="InvalidOperationException">
    /// The string names a private in-memory database, which belongs to the connection that made it and cannot be reached from another.
    /// </exception>
    /// <exception cref="ArgumentException">The string is not a connection string.</exception>
    public static SqliteReadConnection Create(string hostConnectionString)
    {
        ArgumentNullException.ThrowIfNull(hostConnectionString);

        SqliteConnectionStringBuilder builder = new(hostConnectionString);
        string source = builder.DataSource ?? string.Empty;

        bool uri = source.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
        // "file::memory:" is the unnamed memory database. Private, it belongs to the connection that made it; with cache=shared it is the one shared-cache memory database every
        // connection of the process that opens the same URI reaches (REVIEW-1B, finding 4), so it is kept like a named one and guarded by layers 2 and 3.
        bool memory = builder.Mode == SqliteOpenMode.Memory
            || (uri && (UriSays(source, "mode=memory") || source.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase)));
        bool shared = builder.Cache == SqliteCacheMode.Shared || (uri && UriSays(source, "cache=shared"));

        if (source.Length == 0
            || string.Equals(source, ":memory:", StringComparison.OrdinalIgnoreCase)
            || (memory && !shared))
        {
            throw new InvalidOperationException(
                "This SQLite database is a private in-memory database. It belongs to the connection that made it and no other connection can reach it, so the studio "
                + "cannot read it. Use a file, or a named shared-cache memory database (Mode=Memory;Cache=Shared).");
        }

        // A named shared-cache memory database cannot be opened read-only (SPIKE-P0, B6): it stays Mode=Memory and Cache=Shared (it is only reachable through the shared
        // cache), and layers 2 and 3 guard it.
        builder.Mode = memory ? SqliteOpenMode.Memory : SqliteOpenMode.ReadOnly;

        if (!memory)
        {
            // A file always gets a cache of its own, whatever the host's string says. In the host's shared cache the studio's connection would lock by table, and a
            // table lock does not wait (SQLITE_LOCKED at once, no busy timeout): a studio read would fail the host's writer, and the host's open transaction would fail
            // the studio's read. In a private cache the locks are the file's, which wait and which WAL readers never take. A URI's own cache=shared overrides the keyword
            // (measured), so it is rewritten too.
            builder.Cache = SqliteCacheMode.Private;

            if (uri)
            {
                builder.DataSource = SharedCache().Replace(source, "cache=private");
            }
        }

        builder.Pooling = false;
        builder.DefaultTimeout = BusyTimeoutSeconds;

        return new SqliteReadConnection(builder.ToString());
    }

    /// <summary>
    /// Opens the file, sets <c>PRAGMA query_only = 1</c>, installs the authorizer and returns; if any of that fails, the connection is closed and the failure rethrown, so a
    /// connection that is open is a guarded one.
    /// </summary>
    public override void Open()
    {
        base.Open();

        try
        {
            using (SqliteCommand command = CreateCommand())
            {
                command.CommandText = "PRAGMA query_only = 1";
                command.ExecuteNonQuery();
            }

            // Right after query_only and before the authorizer: a value longer than MaxValueBytes is refused whatever the statement.
            raw.sqlite3_limit(Handle, raw.SQLITE_LIMIT_LENGTH, MaxValueBytes);

            SqliteAuthorizer.Install(this);
            authorizerInstalled = true;
        }
        catch
        {
            Close();
            throw;
        }
    }

    /// <summary>Opens the connection, synchronously: Microsoft.Data.Sqlite opens synchronously whatever the call, and every way in must pass <see cref="Open" />.</summary>
    public override Task OpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Open();
        return Task.CompletedTask;
    }

    /// <summary>Clears the authorizer, then closes.</summary>
    public override void Close()
    {
        try
        {
            ClearAuthorizer();
        }
        finally
        {
            base.Close();
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try
            {
                ClearAuthorizer();
            }
            finally
            {
                base.Dispose(disposing);
            }

            return;
        }

        base.Dispose(disposing);
    }

    private void ClearAuthorizer()
    {
        if (!authorizerInstalled || Handle is null)
        {
            return;
        }

        authorizerInstalled = false;
        SqliteAuthorizer.Clear(this);
    }

    [GeneratedRegex("cache=shared", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SharedCache();

    private static bool UriSays(string source, string pair) =>
        source.Contains(pair, StringComparison.OrdinalIgnoreCase);

    /// <summary>The seconds as a sentence's number, in the invariant culture.</summary>
    internal static string Seconds(TimeSpan span) => span.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
}
