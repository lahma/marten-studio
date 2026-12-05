using System.Collections.Concurrent;

using JasperFx.Events.Projections;

namespace DataStudio.Fisher.Services.Projections;

/// <summary>
/// The latest shard state the in-process daemon published, per store and file.
/// </summary>
/// <remarks>
/// <para>
/// Where the daemon runs in this process, its tracker is an observable of <c>ShardState</c> that pushes every advance as it happens: reading it is free, and it makes the numbers fresher between
/// polls. The pages still poll, because the file is the source of truth and a daemon somewhere else publishes nothing here.
/// </para>
/// <para>
/// The subscription is <em>lazy and leased</em>: it is attached when the first page asks and detached when the last one goes, so a studio nobody has open subscribes to nothing, which is what keeps
/// registering the module from changing how the host behaves. Singleton: the tracker is a process-wide object, so one subscription serves every circuit.
/// </para>
/// </remarks>
internal sealed class FisherLiveState : IDisposable
{
    private readonly Dictionary<string, Watch> watches = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock gate = new();
    private bool disposed;

    /// <summary>How many tracker subscriptions are open, for a test and for nothing else.</summary>
    internal int WatchCount
    {
        get
        {
            lock (gate)
            {
                return watches.Count;
            }
        }
    }

    /// <summary>Starts watching a file's tracker if nobody is yet, and returns the lease that stops it; disposing a lease twice is harmless.</summary>
    /// <param name="storeKey">The store's key.</param>
    /// <param name="databaseId">The file's identity.</param>
    /// <param name="tracker">The daemon's tracker.</param>
    public IDisposable Subscribe(string storeKey, string databaseId, IObservable<ShardState> tracker)
    {
        ArgumentException.ThrowIfNullOrEmpty(storeKey);
        ArgumentNullException.ThrowIfNull(databaseId);
        ArgumentNullException.ThrowIfNull(tracker);

        string key = KeyFor(storeKey, databaseId);

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (!watches.TryGetValue(key, out Watch? watch))
            {
                watch = new Watch();
                watches[key] = watch;

                try
                {
                    watch.Subscription = tracker.Subscribe(new TrackerObserver(watch));
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // A tracker that will not be observed costs the page nothing: it falls back to the rows it was already reading.
                }
            }

            watch.Leases++;
            return new Lease(this, key);
        }
    }

    /// <summary>The latest state of every shard this process has seen for one file, by shard name; empty when nothing is watching.</summary>
    /// <param name="storeKey">The store's key.</param>
    /// <param name="databaseId">The file's identity.</param>
    public IReadOnlyDictionary<string, ShardState> Latest(string storeKey, string databaseId)
    {
        Watch? watch;

        lock (gate)
        {
            watches.TryGetValue(KeyFor(storeKey, databaseId), out watch);
        }

        return watch is null
            ? new Dictionary<string, ShardState>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, ShardState>(watch.States, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Detaches every observer: the studio's own shutdown, not the host's.</summary>
    public void Dispose()
    {
        List<Watch> open;

        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            open = [.. watches.Values];
            watches.Clear();
        }

        foreach (Watch watch in open)
        {
            watch.Subscription?.Dispose();
        }
    }

    private static string KeyFor(string storeKey, string databaseId) => storeKey + "|" + databaseId;

    private void Release(string key)
    {
        IDisposable? subscription;

        lock (gate)
        {
            if (!watches.TryGetValue(key, out Watch? watch))
            {
                return;
            }

            watch.Leases--;

            if (watch.Leases > 0)
            {
                return;
            }

            watches.Remove(key);
            subscription = watch.Subscription;
        }

        subscription?.Dispose();
    }

    private sealed class Watch
    {
        public ConcurrentDictionary<string, ShardState> States { get; } = new(StringComparer.OrdinalIgnoreCase);

        public IDisposable? Subscription { get; set; }

        public int Leases { get; set; }
    }

    private sealed class Lease : IDisposable
    {
        private FisherLiveState? owner;
        private readonly string key;

        public Lease(FisherLiveState owner, string key)
        {
            this.owner = owner;
            this.key = key;
        }

        public void Dispose() => Interlocked.Exchange(ref owner, null)?.Release(key);
    }

    /// <summary>It stores and never blocks: <c>OnNext</c> runs on the daemon's own thread, and an admin page must not slow the projections it watches.</summary>
    private sealed class TrackerObserver(Watch watch) : IObserver<ShardState>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(ShardState value)
        {
            if (value?.ShardName is { Length: > 0 } name)
            {
                watch.States[name] = value;
            }
        }
    }
}
