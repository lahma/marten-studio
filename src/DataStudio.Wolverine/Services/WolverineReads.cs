using System.Data.Common;
using System.Net.Sockets;

using DataStudio.Database.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Services;

/// <summary>Why a read of a message store did not give its answer (D57): a value of the result, never an exception on a page.</summary>
internal enum WolverineReadFailure
{
    /// <summary>The read ran out of <c>WolverineModuleOptions.QueryTimeout</c>.</summary>
    TimedOut,

    /// <summary>The store could not be reached: no connection, a refused socket, an error with no SQLSTATE.</summary>
    Unreachable,

    /// <summary>Wolverine's tables are not in the store (SQLSTATE 42P01): the studio creates nothing.</summary>
    MissingTables,

    /// <summary>Any other failure; the log has it.</summary>
    Failed,
}

/// <summary>What one read answered: its value, or why it did not.</summary>
/// <typeparam name="T">The value.</typeparam>
/// <param name="Value">The value; <see langword="default" /> when the read failed.</param>
/// <param name="Failure">Why it failed, or <see langword="null" /> when it did not.</param>
/// <param name="Error">What the read threw, or <see langword="null" /> when it did not fail or the failure was a timeout; read by a write, which must tell a server's refusal from anything else.</param>
internal sealed record WolverineReadResult<T>(T? Value, WolverineReadFailure? Failure, Exception? Error = null) : IWolverineReadOutcome
{
    /// <summary>Whether the read answered.</summary>
    public bool Succeeded => Failure is null;

    /// <summary>A read that answered.</summary>
    /// <param name="value">The value.</param>
    public static WolverineReadResult<T> Success(T value) => new(value, null);

    /// <summary>A read that did not.</summary>
    /// <param name="failure">Why.</param>
    /// <param name="error">What the read threw, if anything.</param>
    public static WolverineReadResult<T> Failed(WolverineReadFailure failure, Exception? error = null) => new(default, failure, error);
}

/// <summary>
/// The one runner every read of a message store goes through (D57): it applies <c>WolverineModuleOptions.QueryTimeout</c> (a token linked to the caller's and cancelled at the timeout, which
/// the read passes to the member that takes one and uses in <c>WaitAsync</c> around the one that takes none), and turns a timeout, an unreachable store, missing tables and any other failure into
/// a value of the result, written as event 9721 (Warning once per window per store and kind, Debug between). The caller's own cancellation propagates.
/// </summary>
/// <param name="options">The module's options, read live.</param>
/// <param name="logger">Where event 9721 goes.</param>
/// <param name="throttle">The window that makes event 9721 a Warning once; optional so that a test can build the runner by hand (without it every failure is a Warning).</param>
internal sealed class WolverineReads(IOptions<WolverineModuleOptions> options, ILogger<WolverineReads> logger, StudioLogThrottle? throttle = null)
{
    private const string Site = "wolverine-store-read";

    /// <summary>Runs <paramref name="read" /> on <paramref name="store" /> under the query timeout.</summary>
    /// <typeparam name="T">What the read gives.</typeparam>
    /// <param name="store">The store's address as Wolverine writes it, for the log; never a visitor's spelling.</param>
    /// <param name="read">The read, given a token that is cancelled at the timeout or when the caller's is.</param>
    /// <param name="cancellationToken">The caller's: it abandons the read and propagates.</param>
    public async Task<WolverineReadResult<T>> RunAsync<T>(string store, Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(store);
        ArgumentNullException.ThrowIfNull(read);

        cancellationToken.ThrowIfCancellationRequested();

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(options.Value.QueryTimeout);

        try
        {
            return WolverineReadResult<T>.Success(await read(linked.Token).ConfigureAwait(false));
        }
        catch (Exception exception)
        {
            // The caller's own cancellation is the caller's: it abandoned the read, and nothing failed.
            cancellationToken.ThrowIfCancellationRequested();

            WolverineReadFailure failure = linked.IsCancellationRequested && exception is OperationCanceledException
                ? WolverineReadFailure.TimedOut
                : Classify(exception);

            logger.StoreReadFailed(
                StudioLogThrottle.LevelOrWarning(throttle, Site, store, null, failure + ":" + StudioLogThrottle.KindOf(exception)),
                exception,
                store,
                failure);

            return WolverineReadResult<T>.Failed(failure, exception);
        }
    }

    /// <summary>
    /// Whether <paramref name="exception" /> carries an answer of the database server: a <see cref="DbException" /> with a SQLSTATE, read through what it wraps. Only a server's refusal proves a statement did not run; a failure with
    /// none (a lost connection, a broken pipe, anything of Wolverine's own) says nothing about it.
    /// </summary>
    /// <param name="exception">What the read threw, or <see langword="null" />.</param>
    internal static bool IsServerError(Exception? exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException { SqlState: not null })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What kind of failure <paramref name="exception" /> is, read through what it wraps: a timeout first (a <see cref="TimeoutException" /> is a command that ran out of time), then missing tables (a
    /// <see cref="DbException" /> with SQLSTATE 42P01, read through <c>System.Data.Common</c> and no driver), then an unreachable store (a socket error, or a database error with no SQLSTATE, which is
    /// what a connection that never opened looks like), and everything else.
    /// </summary>
    /// <param name="exception">What the read threw.</param>
    internal static WolverineReadFailure Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        bool unreachable = false;

        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case DbException { SqlState: "42P01" }:
                    return WolverineReadFailure.MissingTables;
                case TimeoutException:
                    return WolverineReadFailure.TimedOut;
                case SocketException:
                    unreachable = true;
                    break;
                case DbException { SqlState: null }:
                    unreachable = true;
                    break;
            }
        }

        return unreachable ? WolverineReadFailure.Unreachable : WolverineReadFailure.Failed;
    }
}
