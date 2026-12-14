using System.Collections.Concurrent;

using Npgsql;

namespace DataStudio.Postgres.Services.Connection;

/// <summary>
/// The asks of the host's <see cref="IPostgresPoolIdentitySource" /> that are still running (issue #209): <b>one call at a time per
/// source type</b>. A source's <c>GetDataSources()</c> is the host's own synchronous code, so it is called on a thread-pool thread
/// and waited for only until the walk's budget; a source that never returns would otherwise park one more thread in the host's
/// process on every read - one per database per <c>HealthInterval</c>, without end. While an earlier ask of a type has not
/// finished, the source is not asked again and is read as cut off.
/// </summary>
/// <remarks>
/// A singleton of the engine's own registration, never a static: several hosts live in one process. It is keyed by the source's
/// runtime <see cref="Type" />, because a transient registration is a new instance on every walk. Nothing a source throws is
/// logged, kept or left to <see cref="TaskScheduler.UnobservedTaskException" />: the ask catches it, hands it to whoever is still
/// waiting - which drops it - and ends (D33).
/// </remarks>
internal sealed class PoolIdentityAsks
{
    private readonly ConcurrentDictionary<Type, bool> running = new();

    /// <summary>The number of asks still running - for the tests.</summary>
    internal int Running => running.Count;

    /// <summary>
    /// Starts an ask of <paramref name="source" /> on a thread-pool thread, unless an earlier ask of its type has not finished.
    /// </summary>
    /// <param name="source">The host's source.</param>
    /// <param name="limit">How many of its elements to look at, <see langword="null" /> ones included.</param>
    /// <param name="cancellationToken">Stops the enumeration of a lazy sequence; the budget of the walk that started it.</param>
    /// <returns>The ask, which never faults; or <see langword="null" /> when an earlier ask of this type is still running.</returns>
    internal Task<PoolIdentityAnswer>? TryAsk(IPostgresPoolIdentitySource source, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);

        Type key = source.GetType();

        if (!running.TryAdd(key, true))
        {
            return null;
        }

        try
        {
            // No token for Task.Run: a task that never starts would never remove the key.
            return Task.Run(() =>
            {
                try
                {
                    return Read(source, limit, cancellationToken);
                }
                catch (Exception exception)
                {
                    return new PoolIdentityAnswer([], false, exception);
                }
                finally
                {
                    running.TryRemove(key, out _);
                }
            });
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

            // A null element counts: an endless sequence of them must not hold the thread for the whole budget.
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
