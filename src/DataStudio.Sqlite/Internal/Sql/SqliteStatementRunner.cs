using Microsoft.Data.Sqlite;

using SQLitePCL;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// D52's fourth layer: every statement the SQLite module runs goes through here. It runs the work on a worker thread, because Microsoft.Data.Sqlite's async methods run
/// synchronously and neither its cancellation token, <c>CommandTimeout</c> nor <c>SqliteCommand.Cancel()</c> stops a running statement (SPIKE-P0, B4), registers
/// <c>sqlite3_interrupt</c> on the caller's token and on a budget timer, and disposes the connection when the call ends: no read transaction or open reader outlives one call (B5),
/// so the host's writer is never held off by a reader the studio forgot.
/// </summary>
/// <remarks>
/// <b>The work finishes its reading inside the delegate.</b> The connection is disposed when the call ends, so what the delegate returns must be materialized: no
/// <c>SqliteDataReader</c>, no command and no lazy sequence over either may escape, because each is closed by then (a reader that escapes answers
/// <see cref="InvalidOperationException" /> to its next read: <c>SqliteStatementRunnerTests</c> pins it).
/// </remarks>
internal sealed class SqliteStatementRunner
{
    private const int InterruptedCode = 9;

    /// <summary>How often an interrupt is repeated once a call was cancelled or ran out of budget, until the work has ended.</summary>
    private static readonly TimeSpan RepeatEvery = TimeSpan.FromMilliseconds(10);

    private readonly TimeSpan budget;
    private readonly TimeProvider timeProvider;

    /// <param name="budget">The longest any one call may run before the statement is interrupted: the module's <c>QueryTimeout</c>.</param>
    /// <param name="timeProvider">The clock of the budget; the system's when <see langword="null" />.</param>
    public SqliteStatementRunner(TimeSpan budget, TimeProvider? timeProvider = null)
    {
        if (budget <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(budget), budget, "The budget of a statement must be positive.");
        }

        this.budget = budget;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Runs <paramref name="work" /> against a new read connection to <paramref name="database" />, opened and disposed by the runner.
    /// </summary>
    /// <param name="database">The database; its read connection must be the guarded one.</param>
    /// <param name="work">The statements, run synchronously on a worker thread.</param>
    /// <param name="cancellationToken">Interrupts the running statement.</param>
    /// <exception cref="InvalidOperationException">The database's connection is not a <see cref="SqliteReadConnection" />.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    /// <exception cref="StudioSourceTimeoutException">The budget ran out.</exception>
    /// <exception cref="StudioSourceRefusedException">The database is a plain file that is not there.</exception>
    public Task<T> RunAsync<T>(IStudioDatabase database, Func<SqliteConnection, T> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);

        System.Data.Common.DbConnection created = database.CreateConnection(StudioConnectionUsage.Read);

        if (created is not SqliteReadConnection connection)
        {
            created.Dispose();
            throw new InvalidOperationException("The SQLite module reads only through its guarded connection.");
        }

        return RunAsync(connection, database as SqliteDatabase, work, cancellationToken);
    }

    /// <summary>Runs <paramref name="work" /> against a new read connection built from <paramref name="hostConnectionString" />, opened and disposed by the runner.</summary>
    public Task<T> RunAsync<T>(string hostConnectionString, Func<SqliteConnection, T> work, CancellationToken cancellationToken) =>
        RunAsync(SqliteReadConnection.Create(hostConnectionString), database: null, work, cancellationToken);

    private async Task<T> RunAsync<T>(SqliteReadConnection connection, SqliteDatabase? database, Func<SqliteConnection, T> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // On a worker thread, never the caller's: the work blocks the thread it runs on. The caller awaits it to its end, so nothing outlives the call.
            return await Task.Run(() => Execute(connection, database, work, cancellationToken), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <summary>
    /// Opens the connection. A plain database file that is not there is said as that and not as SQLite's code 14: the read connection never makes one (D52), and every
    /// read of the module opens here, so each page says the same sentence. A file that is there and cannot be opened keeps SQLite's own failure.
    /// </summary>
    private static void Open(SqliteReadConnection connection, SqliteDatabase? database)
    {
        try
        {
            connection.Open();
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == SqliteResultCodes.CantOpen && database is { IsAbsent: true })
        {
            throw new StudioSourceRefusedException(SqliteWords.FileNotThere);
        }
    }

    private T Execute<T>(SqliteReadConnection connection, SqliteDatabase? database, Func<SqliteConnection, T> work, CancellationToken cancellationToken)
    {
        using CancellationTokenSource limit = new(budget, timeProvider);
        Lock gate = new();
        bool finished = false;
        bool budgetRanOut = false;

        bool pumping = false;

        void Interrupt(bool byBudget)
        {
            lock (gate)
            {
                // Never on a handle that is closing: sqlite3_interrupt on a closed connection is undefined.
                if (!finished && connection.Handle is { } handle)
                {
                    budgetRanOut |= byBudget;
                    raw.sqlite3_interrupt(handle);

                    // SQLite ignores an interrupt when no statement is running, so one that arrives between two statements of the work, or just before the
                    // first, would be lost: the interrupt is repeated until the call ends.
                    if (!pumping)
                    {
                        pumping = true;
                        _ = Task.Run(Repeat, CancellationToken.None);
                    }
                }
            }
        }

        async Task Repeat()
        {
            using PeriodicTimer timer = new(RepeatEvery, timeProvider);

            while (await timer.WaitForNextTickAsync(CancellationToken.None).ConfigureAwait(false))
            {
                lock (gate)
                {
                    if (finished || connection.Handle is not { } handle)
                    {
                        return;
                    }

                    raw.sqlite3_interrupt(handle);
                }
            }
        }

        Open(connection, database);

        CancellationTokenRegistration onCaller = cancellationToken.Register(() => Interrupt(byBudget: false));
        CancellationTokenRegistration onBudget = limit.Token.Register(() => Interrupt(byBudget: true));

        try
        {
            return work(connection);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == InterruptedCode)
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool ranOut;
            lock (gate)
            {
                ranOut = budgetRanOut;
            }

            if (ranOut)
            {
                throw new StudioSourceTimeoutException(
                    "A read of the SQLite database did not finish within " + SqliteReadConnection.Seconds(budget) + " s and was stopped.",
                    exception);
            }

            throw;
        }
        finally
        {
            lock (gate)
            {
                finished = true;
            }

            // Waits for a callback that is running; after this none starts, so the connection can be closed.
            onCaller.Dispose();
            onBudget.Dispose();
        }
    }
}
