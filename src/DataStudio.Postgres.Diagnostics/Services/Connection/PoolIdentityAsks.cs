using System.Collections.Concurrent;

using Npgsql;

namespace DataStudio.Postgres.Services.Connection;

/// <summary>
/// The asks of the host's <see cref="IPostgresPoolIdentitySource" /> that are still running (issue #209): <b>one call at a time per
/// source type</b>. A source's <c>GetDataSources()</c> is the host's own synchronous code, so it is called on a thread-pool thread
/// and waited for only until the walk's budget; a source that never returns would otherwise park one more thread in the host's
/// process on every read - one per database per <c>HealthInterval</c>, without end.
/// </summary>
/// <remarks>
/// <para>
/// <b>A walk that finds an ask of its source's type running waits for it</b>, within its own budget, <b>discards what it answered</b>
/// - an answer is never used by another walk or another scope - and then asks for itself, as often as it takes: it is read as cut
/// off only when its budget ends before it has asked and been answered. A healthy source that two overlapping walks both ask is
/// therefore called twice, one after the other, and neither walk is cut off.
/// </para>
/// <para>
/// A singleton of the engine's own registration, never a static: several hosts live in one process. It is keyed by the source's
/// runtime <see cref="Type" />, because a transient registration is a new instance on every walk. Nothing a source throws is
/// logged, kept or left to <see cref="TaskScheduler.UnobservedTaskException" />: the ask catches it, hands it to whoever is still
/// waiting - which drops it - and ends (D33). The key is removed before the ask completes, so a waiter that wakes finds the slot free.
/// </para>
/// </remarks>
internal sealed class PoolIdentityAsks
{
    private readonly ConcurrentDictionary<Type, Task<PoolIdentityAnswer>> running = new();

    /// <summary>The number of asks still running - for the tests.</summary>
    internal int Running => running.Count;

    /// <summary>
    /// Asks <paramref name="source" /> on a thread-pool thread, after any earlier ask of its type has returned.
    /// </summary>
    /// <param name="source">The host's source.</param>
    /// <param name="limit">How many of its elements to look at, <see langword="null" /> ones included.</param>
    /// <param name="cancellationToken">The walk's budget: it ends the wait, and stops the enumeration of a lazy sequence.</param>
    /// <returns>The answer, which carries what the source threw instead of throwing it.</returns>
    /// <exception cref="OperationCanceledException">The budget ended before the source had been asked and had answered.</exception>
    internal async Task<PoolIdentityAnswer> AskAsync(IPostgresPoolIdentitySource source, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);

        Type key = source.GetType();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            TaskCompletionSource<PoolIdentityAnswer> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

            if (running.TryAdd(key, answer.Task))
            {
                Start(source, key, limit, answer, cancellationToken);

                return await answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            if (running.TryGetValue(key, out Task<PoolIdentityAnswer>? earlier))
            {
                // Its answer is another walk's, and is dropped: this walk asks for itself once the earlier call has returned.
                await earlier.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private void Start(IPostgresPoolIdentitySource source, Type key, int limit, TaskCompletionSource<PoolIdentityAnswer> answer, CancellationToken cancellationToken)
    {
        try
        {
            // No token for Task.Run (CancellationToken.None, on purpose): a task that never starts would never remove the key.
            _ = Task.Run(() =>
            {
                PoolIdentityAnswer result;

                try
                {
                    result = Read(source, limit, cancellationToken);
                }
                catch (Exception exception)
                {
                    result = new PoolIdentityAnswer([], false, exception);
                }

                // The slot is freed before the answer is published, so whoever it wakes finds it free. The answer never faults.
                running.TryRemove(key, out _);
                answer.SetResult(result);
            }, CancellationToken.None);
        }
        catch
        {
            running.TryRemove(key, out _);
            throw;
        }
    }

    private static PoolIdentityAnswer Read(IPostgresPoolIdentitySource source, int limit, CancellationToken cancellationToken)
    {
        List<NpgsqlDataSource> taken = [];

        if (source.GetDataSources() is not { } sequence)
        {
            return new PoolIdentityAnswer(taken, false, null);
        }

        int examined = 0;

        foreach (NpgsqlDataSource? dataSource in sequence)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A null element counts toward this ask's limit (bounded per ask, and not a data source: the "no more than 256 data sources
            // in all" of the interface still holds), so an endless sequence of them does not hold the thread for the whole budget.
            if (examined == limit)
            {
                return new PoolIdentityAnswer(taken, true, null);
            }

            examined++;

            if (dataSource is not null)
            {
                taken.Add(dataSource);
            }
        }

        return new PoolIdentityAnswer(taken, false, null);
    }
}

/// <summary>What one ask of an identity source found.</summary>
/// <param name="DataSources">The non-null data sources it handed over, within the limit.</param>
/// <param name="More">Whether it had more elements than the limit looked at.</param>
/// <param name="Failure">What it threw, or <see langword="null" />; read and dropped by whoever is waiting, never logged.</param>
internal sealed record PoolIdentityAnswer(IReadOnlyList<NpgsqlDataSource> DataSources, bool More, Exception? Failure);
