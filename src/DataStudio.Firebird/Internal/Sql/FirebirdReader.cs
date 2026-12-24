using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

using FirebirdSql.Data.FirebirdClient;
using FirebirdSql.Data.Services;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>Whether the application's database triggers ran for the studio's connections.</summary>
internal enum FirebirdTriggerState
{
    /// <summary>The server was asked not to run them, and did not.</summary>
    Off,

    /// <summary>The server refused that login the request, so they ran.</summary>
    Fire,
}

/// <summary>A read failed because a database trigger of the application's ran for the studio's connection and could not run in a read-only transaction.</summary>
internal sealed class FirebirdTriggerBlockedException(string message, Exception innerException) : FirebirdModuleException(message, innerException);

/// <summary>
/// The one way the Firebird module reads (D58): the studio's own connection, one transaction with <c>Read | ReadCommitted | RecVersion | NoWait</c>, the work, a rollback and
/// a close. Nothing commits.
/// </summary>
/// <remarks>
/// <para>
/// <b>Stopping a read.</b> No token is ever handed to a call of the provider's that runs a statement or fetches: its cancel can hang the call or break the connection
/// (upstream #1316). The studio looks at its own token before every statement and between rows, and ends the statement that is running from outside:
/// </para>
/// <list type="bullet">
/// <item><description>the time limit, on Firebird 4.0 and later, is the server's statement timeout: every command gets what is left of the limit;</description></item>
/// <item><description>the caller's cancel, and the limit on 3.0, which has no statement timeout: a second connection of the studio's deletes from
/// <c>MON$STATEMENTS</c> the statements of the attachment that carries this read's mark (<see cref="FirebirdReadConnectionString.Marked" />). The mark, and not the
/// attachment's number: a number is unique in one database only, and a host name can lead the second connection to another server;</description></item>
/// <item><description>a login that may not delete there (a plain user may not, not even for itself): nothing more on 4.0 and later, where the server's timeout ends the
/// statement, and on 3.0 the provider's cancel, which is all there is. It is sent to a statement that still runs after <see cref="SecondStop" /> and to no other: a short
/// read ends by itself, and a cancel that meets its end is what hangs the call and leaves its attachment on the server.</description></item>
/// </list>
/// <para>
/// The caller waits at most <see cref="CancelGrace" /> past the limit, and not at all after its own cancel: the read is left behind, and it closes its own connection
/// when its call returns, however late. Nothing disposes it from outside: the provider takes a connection disposed while a call is in flight for closed, and the read's own
/// dispose then leaves the attachment on the server. A server that never answers keeps that one call, as it does any client's. <b>The work may then still be running when
/// the call has thrown</b>, so it must not touch anything of the caller's once its token is cancelled.
/// </para>
/// <para>
/// <b>The application's database triggers</b> (<c>ON CONNECT</c>, <c>ON DISCONNECT</c>, <c>ON TRANSACTION</c>) would run for the studio's connections too, so it asks for
/// them to be off. The owner, SYSDBA and, from 4.0, a holder of <c>IGNORE_DB_TRIGGERS</c> get that; anyone else is refused at open with
/// <see cref="NoDatabaseTriggersRefused" />, and on exactly that code the reader opens once more without asking, and remembers it for that connection string.
/// </para>
/// </remarks>
internal sealed class FirebirdReader
{
    /// <summary>The server's error code when a login may not switch database triggers off: "Unable to perform operation".</summary>
    internal const int NoDatabaseTriggersRefused = 335544788;

    /// <summary>The server's error code for "no permission": what a login that may not delete from <c>MON$STATEMENTS</c> is answered.</summary>
    internal const int NoPermission = 335544352;

    /// <summary>The most connection strings that are remembered for what the server refused them.</summary>
    internal const int MaxRememberedLogins = 1000;

    /// <summary>How long the reader waits for a read it is stopping before it stops waiting.</summary>
    internal static readonly TimeSpan CancelGrace = TimeSpan.FromSeconds(5);

    /// <summary>How long after the first stop a second one is sent: for a statement that had not started at the first, and for one that only the provider's cancel can end.</summary>
    private static readonly TimeSpan SecondStop = TimeSpan.FromSeconds(1);

    /// <summary>How much later than the limit the studio's own watch is, where the server has the limit as its statement timeout: the server's answer comes first.</summary>
    private static readonly TimeSpan ServerTimeoutMargin = TimeSpan.FromSeconds(1);

    private const FbTransactionBehavior ReadOnlyBehavior =
        FbTransactionBehavior.Read | FbTransactionBehavior.ReadCommitted | FbTransactionBehavior.RecVersion | FbTransactionBehavior.NoWait;

    // The one statement of the module that changes anything, and why it is here: it ends a statement of the studio's own that is running, which the provider's cancel
    // cannot do safely (it hangs the call or breaks the connection, upstream #1316). Deleting a row of MON$STATEMENTS cancels that statement, in a read-only transaction
    // too. It names the attachment whose application name is the random mark the reader gave its own connection, so it can name no other, whatever database the
    // connection that sends it reaches. Private: nothing but the reader can send it.
    private const string StopOwnStatements =
        "delete from mon$statements where mon$attachment_id in (select mon$attachment_id from mon$attachments where mon$remote_process = @mark)";

    private readonly Func<TimeSpan> queryTimeout;
    private readonly TimeProvider timeProvider;
    private readonly ConcurrentDictionary<string, byte> triggersFire = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> cannotDelete = new(StringComparer.Ordinal);

    /// <param name="queryTimeout">The longest one read may run, read at each call.</param>
    /// <param name="timeProvider">The clock of the limit; the system's when <see langword="null" />.</param>
    public FirebirdReader(Func<TimeSpan> queryTimeout, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(queryTimeout);

        this.queryTimeout = queryTimeout;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Whether the application's database triggers run for connections to <paramref name="database" />: <see cref="FirebirdTriggerState.Fire" /> once the server has refused
    /// the login the request to switch them off, and <see cref="FirebirdTriggerState.Off" /> otherwise, before the first read included.
    /// </summary>
    /// <param name="database">A database of the module's.</param>
    public FirebirdTriggerState TriggerStateOf(IStudioDatabase database)
    {
        FirebirdDatabase own = Own(database);

        return triggersFire.ContainsKey(Key(FirebirdReadConnectionString.Create(own.Settings, queryTimeout())))
            ? FirebirdTriggerState.Fire
            : FirebirdTriggerState.Off;
    }

    /// <summary>Runs <paramref name="work" /> in one read-only transaction on a connection of the studio's own, rolled back and closed when it is done.</summary>
    /// <typeparam name="T">What the work gives.</typeparam>
    /// <param name="database">A database of the module's.</param>
    /// <param name="work">The reads. The token it is handed is cancelled when the read is to stop, at the time limit or at the caller's cancel.</param>
    /// <param name="cancellationToken">The caller's.</param>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    /// <exception cref="StudioSourceTimeoutException">The time limit ended the read.</exception>
    /// <exception cref="FirebirdTriggerBlockedException">A database trigger of the application's could not run in the read-only transaction.</exception>
    /// <exception cref="FirebirdOpenException">The connection string cannot be used, or the embedded engine could not be loaded or could not open the database file.</exception>
    /// <exception cref="FirebirdModuleException">The database is not the module's, or the server stopped the read.</exception>
    public async Task<T> ReadAsync<T>(IStudioDatabase database, Func<FirebirdReadSession, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);

        FirebirdDatabase own = Own(database);
        cancellationToken.ThrowIfCancellationRequested();

        TimeSpan limit = queryTimeout();

        // Composed before anything starts, so that a refusal of the string (a value it cannot carry) is a sentence and no connection.
        string guarded = FirebirdReadConnectionString.Create(own.Settings, limit);

        // Never disposed, and never given a timer of its own: a read that was given up on still looks at its token.
        CancellationTokenSource stop = new();
        Running running = new();
        long started = timeProvider.GetTimestamp();

        // On a thread of the pool: some of the provider's paths are synchronous, and the limit has to be watched while they are.
        Task<T> read = Task.Run(() => RunAsync(own, guarded, limit, started, work, running, stop.Token), CancellationToken.None);

        TaskCompletionSource cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration registration = cancellationToken.Register(() => cancelled.TrySetResult());

        using (CancellationTokenSource watch = new())
        {
            Task expired = LimitAsync(limit, running, watch.Token);
            Task first = await Task.WhenAny(read, cancelled.Task, expired).ConfigureAwait(false);
            await watch.CancelAsync().ConfigureAwait(false);

            if (first == read)
            {
                return await OutcomeAsync(read, limit, started, cancellationToken).ConfigureAwait(false);
            }
        }

        // The read is to stop. Everything that does it runs on the pool, for none of it may keep the caller: not the callbacks of the token, not a send to the server.
        _ = Task.Run(() => Cancel(stop), CancellationToken.None);
        _ = Task.Run(() => StopAsync(read, running), CancellationToken.None);
        Observe(read);

        // A caller that cancelled is answered at once; one that did not is at the limit, and is given what the read gives if it ends within the grace.
        if (!cancellationToken.IsCancellationRequested)
        {
            Task grace = Task.Delay(CancelGrace, timeProvider, CancellationToken.None);

            if (await Task.WhenAny(read, cancelled.Task, grace).ConfigureAwait(false) == read
                && read.IsCompletedSuccessfully
                && !cancellationToken.IsCancellationRequested)
            {
                return await read.ConfigureAwait(false);
            }
        }

        throw cancellationToken.IsCancellationRequested
            ? new OperationCanceledException(cancellationToken)
            : new StudioSourceTimeoutException(FirebirdWords.ReadTimedOut(limit), read.Exception?.InnerException ?? new TimeoutException());
    }

    /// <summary>What a read that ended by itself gives, a statement the server ended on its own said as what it was.</summary>
    private async Task<T> OutcomeAsync<T>(Task<T> read, TimeSpan limit, long started, CancellationToken cancellationToken)
    {
        try
        {
            return await read.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException exception)
        {
            // The server's statement timeout, which from 4.0 is the studio's limit (or a shorter one of the server's), or an administrator's stop.
            throw timeProvider.GetElapsedTime(started) >= limit || SaysTimeout(exception)
                ? new StudioSourceTimeoutException(FirebirdWords.ReadTimedOut(limit), exception)
                : new FirebirdModuleException(FirebirdWords.ReadStoppedByServer, exception);
        }
    }

    private static bool SaysTimeout(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains("timeout expired", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The studio's own watch: the limit, and a little more where the server has the same limit as its statement timeout.</summary>
    private async Task LimitAsync(TimeSpan limit, Running running, CancellationToken cancellationToken)
    {
        await Task.Delay(limit, timeProvider, cancellationToken).ConfigureAwait(false);

        if (running.Server is { Major: >= 4 })
        {
            await Task.Delay(ServerTimeoutMargin, timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Behind a caller that no longer waits: stops the read's statement, once and once more.</summary>
    private async Task StopAsync(Task read, Running running)
    {
        // Not waited for: a server that takes nothing must not keep the second try from being made.
        _ = Task.Run(() => StopStatementAsync(read, running, last: false), CancellationToken.None);

        if (await Task.WhenAny(read, Task.Delay(SecondStop, timeProvider, CancellationToken.None)).ConfigureAwait(false) != read)
        {
            await StopStatementAsync(read, running, last: true).ConfigureAwait(false);
        }
    }

    /// <summary>Ends the statement the read is running now, if there is one; never throws.</summary>
    private async Task StopStatementAsync(Task read, Running running, bool last)
    {
        // Before the connection is open nothing runs, and the token is looked at before every statement.
        if (read.IsCompleted || running.Target is not { } target)
        {
            return;
        }

        if (!cannotDelete.ContainsKey(target.Key))
        {
            try
            {
                await DeleteStatementsAsync(target).ConfigureAwait(false);
                return;
            }
            catch (FbException exception) when (exception.ErrorCode == NoPermission)
            {
                if (cannotDelete.Count < MaxRememberedLogins)
                {
                    cannotDelete.TryAdd(target.Key, 0);
                }
            }
            catch (Exception)
            {
                // The server did not take it: the second try or its own timeout is what is left.
                return;
            }
        }

        // 3.0 has no statement timeout, so for a login that may not delete there the provider's cancel is all there is. Only at the last try: sent to a read that is
        // about to end, it hung about one in three hundred, each with its attachment and transaction left on the server.
        if (last && target.Server.Major < 4 && !read.IsCompleted)
        {
            running.Cancel();
        }
    }

    private static async Task DeleteStatementsAsync(StopTarget target)
    {
        FbConnection connection = new(FirebirdReadConnectionString.Marked(target.ConnectionString).ConnectionString);

        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);

            FbTransaction transaction = await connection
                .BeginTransactionAsync(new FbTransactionOptions { TransactionBehavior = ReadOnlyBehavior }, CancellationToken.None)
                .ConfigureAwait(false);

            await using (transaction.ConfigureAwait(false))
            {
                FbCommand command = new(StopOwnStatements, connection, transaction);

                await using (command.ConfigureAwait(false))
                {
                    command.Parameters.AddWithValue("@mark", target.Mark);
                    await command.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                }

                await RollBackAsync(transaction).ConfigureAwait(false);
            }
        }
    }

    private async Task<T> RunAsync<T>(
        FirebirdDatabase database,
        string guarded,
        TimeSpan limit,
        long started,
        Func<FirebirdReadSession, CancellationToken, Task<T>> work,
        Running running,
        CancellationToken stop)
    {
        (FbConnection connection, string mark, string opened, FirebirdTriggerState triggers) = await FirebirdEmbedded
            .OpeningAsync(database.Settings, () => OpenAsync(database, guarded, limit, stop))
            .ConfigureAwait(false);

        await using (new Quiet(connection).ConfigureAwait(false))
        {
            stop.ThrowIfCancellationRequested();

            Version server = FbServerProperties.ParseServerVersion(connection.ServerVersion);
            running.Server = server;

            FbDatabaseInfo info = new(connection);
            Version structure = new(
                await info.GetOdsVersionAsync(CancellationToken.None).ConfigureAwait(false),
                await info.GetOdsMinorVersionAsync(CancellationToken.None).ConfigureAwait(false));

            FbTransaction transaction;

            try
            {
                transaction = await connection
                    .BeginTransactionAsync(new FbTransactionOptions { TransactionBehavior = ReadOnlyBehavior }, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (FbException exception) when (triggers == FirebirdTriggerState.Fire)
            {
                throw new FirebirdTriggerBlockedException(FirebirdWords.TransactionTriggerFailed, exception);
            }

            await using (new Quiet(transaction).ConfigureAwait(false))
            {
                FirebirdReadSession session = new(
                    connection,
                    transaction,
                    () => FirebirdReadConnectionString.Seconds(limit - timeProvider.GetElapsedTime(started)),
                    server,
                    structure,
                    running.Now,
                    stop);

                try
                {
                    // Who to stop, should the read have to be: the connection with this mark, reached as this one was.
                    running.Target = new StopTarget(opened, Key(guarded), mark, server);

                    return await work(session, stop).ConfigureAwait(false);
                }
                finally
                {
                    await session.CloseAsync().ConfigureAwait(false);
                    await RollBackAsync(transaction).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// A connection or a transaction whose end has no failure of its own: it would take the place of what the read gave. After a value the provider could not decode, what
    /// is left of the answer is in its way, and it cannot end the transaction; closing the connection then leaves the server to do it. On 3.0 the detach fails too, before the
    /// provider closes its socket, so an idle attachment with no open transaction stays until the garbage collector ends the socket.
    /// </summary>
    private sealed class Quiet(IAsyncDisposable ended) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await ended.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>Always a rollback. A failure of it is not the read's: the connection is closed next, and the server ends the transaction with it.</summary>
    private static async Task RollBackAsync(FbTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }

    /// <remarks>
    /// No token goes to the open either: nothing of the studio's hands one to the provider, and a caller that cancels does not wait for it. The connect timeout bounds the
    /// TCP connection only, not the attach.
    /// </remarks>
    private async Task<(FbConnection Connection, string Mark, string ConnectionString, FirebirdTriggerState Triggers)> OpenAsync(
        FirebirdDatabase database,
        string guarded,
        TimeSpan limit,
        CancellationToken stop)
    {
        string key = Key(guarded);

        if (!triggersFire.ContainsKey(key))
        {
            try
            {
                (FbConnection off, string offMark) = await OpenOneAsync(guarded, stop).ConfigureAwait(false);
                return (off, offMark, guarded, FirebirdTriggerState.Off);
            }
            catch (FbException exception) when (exception.ErrorCode == NoDatabaseTriggersRefused)
            {
                // Exactly this code, and nothing else, is tried again: every other failure of an open is the host's to see.
            }
        }

        string asked = FirebirdReadConnectionString.Create(database.Settings, limit, databaseTriggersOff: false);
        (FbConnection connection, string mark) = await OpenOneAsync(asked, stop).ConfigureAwait(false);

        // Only once it opened without the request, so that the same code for another reason is not remembered.
        if (triggersFire.Count < MaxRememberedLogins)
        {
            triggersFire.TryAdd(key, 0);
        }

        return (connection, mark, asked, FirebirdTriggerState.Fire);
    }

    private static async Task<(FbConnection Connection, string Mark)> OpenOneAsync(string connectionString, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();

        // Marked here, so that what is remembered of a login (Key) is the same from one read to the next.
        (string marked, string mark) = FirebirdReadConnectionString.Marked(connectionString);
        FbConnection connection;

        try
        {
            connection = new FbConnection(marked);
        }
        catch (Exception exception) when (FirebirdReadConnectionString.IsUnreadable(exception))
        {
            throw new FirebirdOpenException(FirebirdWords.ConnectionStringNotRead(exception.GetType().Name));
        }

        try
        {
            await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            return (connection, mark);
        }
        catch (Exception exception) when (FirebirdReadConnectionString.IsUnreadable(exception))
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw new FirebirdOpenException(FirebirdWords.ConnectionStringNotRead(exception.GetType().Name));
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static FirebirdDatabase Own(IStudioDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        return database as FirebirdDatabase ?? throw new FirebirdModuleException(FirebirdWords.ReadsOnlyItsOwnDatabases);
    }

    /// <summary>A connection string as a key that holds no password.</summary>
    private static string Key(string connectionString) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(connectionString)));

    private static void Cancel(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (Exception)
        {
            // A callback of the work's own that threw: the read is stopped all the same.
        }
    }

    private static void Observe(Task task) =>
        _ = task.ContinueWith(
            static done => _ = done.Exception,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    /// <summary>What a second connection needs to stop a read. A class and not a record: it holds a password, and nothing prints its members.</summary>
    private sealed class StopTarget(string connectionString, string key, string mark, Version server)
    {
        public string ConnectionString { get; } = connectionString;

        public string Key { get; } = key;

        public string Mark { get; } = mark;

        public Version Server { get; } = server;
    }

    /// <summary>What a read has open now, for what stops it from outside.</summary>
    private sealed class Running
    {
        private volatile FbCommand? command;
        private volatile Version? server;
        private volatile StopTarget? target;

        public Version? Server
        {
            get => server;
            set => server = value;
        }

        public StopTarget? Target
        {
            get => target;
            set => target = value;
        }

        public void Now(FbCommand current) => command = current;

        /// <summary>The provider's cancel of the command that runs now.</summary>
        public void Cancel()
        {
            try
            {
                command?.Cancel();
            }
            catch (Exception)
            {
                // A server that cannot take it keeps the statement until it ends.
            }
        }
    }
}