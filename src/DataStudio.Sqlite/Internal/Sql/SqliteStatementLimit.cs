using Microsoft.Data.Sqlite;

using SQLitePCL;

using DataStudio.Database.Services;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// A time limit on one statement inside a runner call, for the checks a row's references run one after another: <see cref="SqliteStatementRunner" /> bounds the whole call, and a
/// check is given less than that. When the limit runs out the statement is interrupted (<c>sqlite3_interrupt</c>, as the runner does) and the check ends in
/// <see cref="StudioSourceTimeoutException" />; the checks after it still run, because an interrupt is addressed to the statement that is running and to no other.
/// </summary>
internal static class SqliteStatementLimit
{
    private const int InterruptedCode = 9;

    /// <summary>Runs <paramref name="statement" /> on <paramref name="connection" />, interrupting it when <paramref name="limit" /> has passed.</summary>
    /// <typeparam name="T">What it answers.</typeparam>
    /// <param name="connection">The runner's connection, open.</param>
    /// <param name="limit">The longest the statement may run.</param>
    /// <param name="timeProvider">The clock of the limit.</param>
    /// <param name="statement">The statement, run to its end and materialized.</param>
    /// <exception cref="StudioSourceTimeoutException">The limit ran out.</exception>
    public static T Run<T>(SqliteConnection connection, TimeSpan limit, TimeProvider timeProvider, Func<T> statement)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(statement);

        using CancellationTokenSource timer = new(limit, timeProvider);
        Lock gate = new();
        bool finished = false;
        bool ranOut = false;

        using CancellationTokenRegistration registration = timer.Token.Register(() =>
        {
            lock (gate)
            {
                // Never once the statement is over: the interrupt of the next one would be this one's.
                if (!finished && connection.Handle is { } handle)
                {
                    ranOut = true;
                    raw.sqlite3_interrupt(handle);
                }
            }
        });

        try
        {
            return statement();
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == InterruptedCode)
        {
            bool timedOut;

            lock (gate)
            {
                timedOut = ranOut;
            }

            if (timedOut)
            {
                throw new StudioSourceTimeoutException(
                    "A check of the SQLite database did not finish within " + SqliteReadConnection.Seconds(limit) + " s and was stopped.",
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
        }
    }
}
