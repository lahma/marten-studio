using DataStudio.Services.Settings;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// A read of a message store, kept for one <c>RefreshInterval</c> and shared by every circuit (D10, D57): one read in flight per key, whatever the number of circuits watching, and a failed read never
/// cached past the next ask. The module's own cache: the two the database kits hold sit in assemblies this module may not reference.
/// </summary>
/// <remarks>
/// <para>
/// <b>Authorization is the caller's, asked before a cached value is served, every time:</b> this class knows no visitor. A key is a kind of read and a store address the catalog listed, so the cache holds one entry per
/// kind per store and is bounded by them; the kind is what keeps two reads of one store (the counts, the stuck messages) from being served each other's value.
/// </para>
/// <para>
/// The read runs on its own token, never a caller's (a visitor leaving must not cancel what others wait on), and every caller waits on it with its own (<c>WaitAsync</c>). The read is expected to apply its own
/// timeout (<see cref="WolverineReads" />).
/// </para>
/// </remarks>
/// <param name="settings">The shell's settings, whose <c>RefreshInterval</c> is how long a value is served.</param>
/// <param name="timeProvider">The clock; optional so that a test can move it by hand.</param>
internal sealed class WolverineSnapshotCache(IShellSettings settings, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly Lock gate = new();
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);

    /// <summary>How many keys the cache holds, for a test.</summary>
    internal int Count
    {
        get
        {
            lock (gate)
            {
                return entries.Count;
            }
        }
    }

    /// <summary>The value of the <paramref name="kind" /> of read of <paramref name="store" />, read by <paramref name="load" /> when none is fresh and none is being read.</summary>
    /// <typeparam name="T">What the read gives: one type for each kind.</typeparam>
    /// <param name="kind">The kind of read (<c>counts</c>), a literal of the module's.</param>
    /// <param name="store">The store's address as the catalog lists it.</param>
    /// <param name="load">The read: it returns a failure as a value, and a value that did not succeed is not kept.</param>
    /// <param name="cancellationToken">Abandons this caller's wait, and nothing else.</param>
    public async Task<WolverineReadResult<T>> GetAsync<T>(string kind, string store, Func<Task<WolverineReadResult<T>>> load, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(kind);
        ArgumentException.ThrowIfNullOrEmpty(store);
        ArgumentNullException.ThrowIfNull(load);

        // The unit separator is in neither a kind nor a store address.
        string key = kind + '\u001f' + store;

        Task<object> flight;
        TimeSpan interval = settings.RefreshInterval;
        DateTimeOffset now = clock.GetUtcNow();

        lock (gate)
        {
            if (entries.TryGetValue(key, out Entry? entry) && entry.IsFresh(now, interval))
            {
                flight = entry.Flight;
            }
            else
            {
                Entry started = new(Start(load), now);
                entries[key] = started;
                flight = started.Flight;
            }
        }

        try
        {
            return (WolverineReadResult<T>) await flight.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Forget(key, flight);
        }
    }

    /// <summary>Starts the read on the thread pool, so that no caller's context is captured and a read that throws is a faulted task, not an exception here.</summary>
    private static Task<object> Start<T>(Func<Task<WolverineReadResult<T>>> load) =>
        Task.Run(async () => (object) await load().ConfigureAwait(false));

    /// <summary>Drops a flight that did not succeed (a failed value, a fault) so that the next ask reads again; a successful one stays until it is stale.</summary>
    private void Forget(string key, Task<object> flight)
    {
        if (!flight.IsCompleted)
        {
            return;
        }

        bool succeeded = flight.IsCompletedSuccessfully && flight.Result is IWolverineReadOutcome { Succeeded: true };

        if (succeeded)
        {
            return;
        }

        lock (gate)
        {
            if (entries.TryGetValue(key, out Entry? entry) && ReferenceEquals(entry.Flight, flight))
            {
                entries.Remove(key);
            }
        }

        // A fault is observed here, so that a read nobody is still waiting on is not an unobserved task exception.
        _ = flight.Exception;
    }

    private sealed class Entry(Task<object> flight, DateTimeOffset startedAt)
    {
        public Task<object> Flight { get; } = flight;

        /// <summary>A flight still running is served to whoever asks; a finished one only if it answered, and for one interval after it started: a failed read is never served to a later ask.</summary>
        public bool IsFresh(DateTimeOffset now, TimeSpan interval) =>
            !Flight.IsCompleted
            || (Flight.IsCompletedSuccessfully && Flight.Result is IWolverineReadOutcome { Succeeded: true } && now - startedAt < interval);
    }
}

/// <summary>What the cache asks of a result it keeps: whether it answered.</summary>
internal interface IWolverineReadOutcome
{
    /// <summary>Whether the read answered.</summary>
    bool Succeeded { get; }
}
