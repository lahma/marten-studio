using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Logging;

using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// One admin facade per cluster (D36), created by the first call that needs it and disposed when it has been idle for the idle timeout. Nothing is created at startup and there is
/// no hosted service: the reaper is a timer started with the first client that stops itself when none is left. A client a call still holds is never disposed: shutting the pool
/// down retires it, and the last lease released disposes it. Unlike the Confluent driver's pool it has no retire-on-timeout and no stale-coordinator rule: Dekaf is managed code, so
/// a call that timed out leaves no native state to crash on (SPIKE-310 Q1), and it asks a group's coordinator afresh on every call.
/// </summary>
internal sealed class DekafAdminPool : IDisposable, IAsyncDisposable
{
    private readonly Func<KafkaClusterDefinition, DekafAdminReads> create;
    private readonly TimeProvider timeProvider;
    private readonly TimeSpan idleTimeout;
    private readonly TimeSpan retiredWait;
    private readonly ILogger logger;
    private readonly Lock gate = new();
    private readonly Dictionary<string, Slot> slots = new(StringComparer.Ordinal);
    private ITimer? reaper;
    private bool disposed;
    private int retiredPending;
    private TaskCompletionSource? retiredDrained;

    /// <summary>Creates a pool; it connects to nothing.</summary>
    /// <param name="create">Builds the facade of a cluster.</param>
    /// <param name="timeProvider">The clock the idle time is read from.</param>
    /// <param name="idleTimeout">How long a client may sit unused.</param>
    /// <param name="logger">Where 9650, 9651 and 9664 go.</param>
    /// <param name="retiredWait">How long <see cref="DisposeAsync" /> waits for the clients that were leased at shutdown.</param>
    public DekafAdminPool(Func<KafkaClusterDefinition, DekafAdminReads> create, TimeProvider timeProvider, TimeSpan idleTimeout, ILogger logger, TimeSpan retiredWait = default)
    {
        this.create = create;
        this.timeProvider = timeProvider;
        this.idleTimeout = idleTimeout;
        this.logger = logger;
        this.retiredWait = retiredWait;
    }

    /// <summary>How many clients exist right now, for a test.</summary>
    internal int ClientCount
    {
        get
        {
            lock (gate)
            {
                return slots.Count;
            }
        }
    }

    /// <summary>Takes a lease on the cluster's client, creating it on first use. Dispose the lease when the call is done.</summary>
    /// <param name="cluster">The cluster.</param>
    public Lease Rent(KafkaClusterDefinition cluster)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (!slots.TryGetValue(cluster.Key, out Slot? slot))
            {
                slot = new Slot(cluster.Key, create(cluster), timeProvider.GetUtcNow());
                slots[cluster.Key] = slot;
                string key = KafkaLogValue.Cap(cluster.Key);
                KafkaEngineLog.AdminClientCreated(logger, "admin", key);
                reaper ??= timeProvider.CreateTimer(Reap, null, idleTimeout / 2, idleTimeout / 2);
            }

            slot.Leases++;
            slot.LastUsed = timeProvider.GetUtcNow();
            return new Lease(this, slot);
        }
    }

    /// <summary>Refuses new leases and disposes every client no call holds; a client a call holds is retired, and its last lease disposes it.</summary>
    public void Dispose()
    {
        List<Slot> toDispose = [];

        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;

            foreach (Slot slot in slots.Values)
            {
                if (slot.Leases == 0)
                {
                    toDispose.Add(slot);
                }
                else
                {
                    slot.Retired = true;
                    retiredPending++;
                }
            }

            if (retiredPending > 0)
            {
                retiredDrained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            slots.Clear();
            reaper?.Dispose();
            reaper = null;
        }

        foreach (Slot slot in toDispose)
        {
            DisposeClient(slot);
        }
    }

    /// <summary>Disposes as <see cref="Dispose" /> does, then waits at most the retired wait for the clients that were leased.</summary>
    public async ValueTask DisposeAsync()
    {
        Dispose();

        Task? drained;

        lock (gate)
        {
            drained = retiredDrained?.Task;
        }

        if (drained is null || drained.IsCompleted)
        {
            return;
        }

        try
        {
            await drained.WaitAsync(retiredWait, timeProvider).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // A call is still in flight; its lease disposes the client when the call ends.
        }
    }

    private void Reap(object? state)
    {
        // A timer callback that throws ends the process, so nothing escapes this method.
        List<Slot> expired = [];

        try
        {
            DateTimeOffset now = timeProvider.GetUtcNow();

            lock (gate)
            {
                if (disposed)
                {
                    return;
                }

                foreach (Slot slot in slots.Values)
                {
                    if (slot.Leases == 0 && now - slot.LastUsed >= idleTimeout)
                    {
                        expired.Add(slot);
                    }
                }

                foreach (Slot slot in expired)
                {
                    slots.Remove(slot.Key);
                }

                if (slots.Count == 0)
                {
                    reaper?.Dispose();
                    reaper = null;
                }
            }

            foreach (Slot slot in expired)
            {
                if (DisposeClient(slot))
                {
                    string key = KafkaLogValue.Cap(slot.Key);
                    KafkaEngineLog.AdminClientDisposed(logger, "admin", key, (int) (now - slot.LastUsed).TotalSeconds);
                }
            }
        }
        catch (Exception exception)
        {
            string clusters = expired.Count == 0 ? "(none picked)" : KafkaLogValue.Cap(string.Join(", ", expired.Select(static x => x.Key)));
            string kind = exception.GetType().Name;
            KafkaEngineLog.AdminClientDisposeFailed(logger, "admin", clusters, kind);
        }
    }

    private bool DisposeClient(Slot slot)
    {
        try
        {
            slot.Client.Dispose();
            return true;
        }
        catch (Exception exception)
        {
            string key = KafkaLogValue.Cap(slot.Key);
            string kind = exception.GetType().Name;
            KafkaEngineLog.AdminClientDisposeFailed(logger, "admin", key, kind);
            return false;
        }
    }

    private void Release(Slot slot)
    {
        bool dispose = false;

        lock (gate)
        {
            slot.Leases--;
            slot.LastUsed = timeProvider.GetUtcNow();

            if (slot.Retired && slot.Leases == 0)
            {
                slot.Retired = false;
                dispose = true;
            }
        }

        if (dispose)
        {
            ThreadPool.UnsafeQueueUserWorkItem(DisposeRetired, slot, preferLocal: false);
        }
    }

    private void DisposeRetired(Slot slot)
    {
        try
        {
            DisposeClient(slot);
        }
        finally
        {
            lock (gate)
            {
                if (--retiredPending == 0)
                {
                    retiredDrained?.TrySetResult();
                }
            }
        }
    }

    internal sealed class Slot(string key, DekafAdminReads client, DateTimeOffset lastUsed)
    {
        public string Key { get; } = key;

        public DekafAdminReads Client { get; } = client;

        public int Leases { get; set; }

        public bool Retired { get; set; }

        public DateTimeOffset LastUsed { get; set; } = lastUsed;
    }

    /// <summary>A call's hold on a cluster's client; the client is not disposed while a lease exists.</summary>
    public sealed class Lease : IDisposable
    {
        private readonly DekafAdminPool pool;
        private readonly Slot slot;
        private int released;

        internal Lease(DekafAdminPool pool, Slot slot)
        {
            this.pool = pool;
            this.slot = slot;
        }

        /// <summary>The client; valid until the lease is disposed.</summary>
        public DekafAdminReads Client => slot.Client;

        /// <inheritdoc />
        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0)
            {
                pool.Release(slot);
            }
        }
    }
}
