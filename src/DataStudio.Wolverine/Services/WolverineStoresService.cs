using Wolverine.Logging;

namespace DataStudio.Wolverine.Services;

/// <summary>One store's counts, as the studio holds them: its own values, so that nothing of Wolverine's is kept past the read.</summary>
/// <param name="Incoming">The envelopes in the durable inbox.</param>
/// <param name="Scheduled">The scheduled envelopes.</param>
/// <param name="ScheduledDue">The scheduled envelopes whose time has passed, or <see langword="null" /> when the store does not report it.</param>
/// <param name="Outgoing">The envelopes in the durable outbox.</param>
/// <param name="OldestOutgoing">When the oldest outgoing envelope was persisted, or <see langword="null" /> when the store does not report it.</param>
/// <param name="Handled">The handled envelopes kept for idempotency.</param>
/// <param name="DeadLetters">The dead letters.</param>
internal sealed record WolverineCounts(int Incoming, int Scheduled, int? ScheduledDue, int Outgoing, DateTimeOffset? OldestOutgoing, int Handled, int DeadLetters);

/// <summary>What one read of a store's counts gave: its own counts, and Wolverine's counts per tenant.</summary>
/// <param name="Counts">The store's counts.</param>
/// <param name="Tenants">Counts per tenant, by tenant id.</param>
internal sealed record WolverineStoreSnapshot(WolverineCounts Counts, IReadOnlyDictionary<string, WolverineCounts> Tenants);

/// <summary>What a visitor may read of a store's row.</summary>
internal enum WolverineRowAccess
{
    /// <summary>The whole store: its counts and the counts of its tenants.</summary>
    Whole,

    /// <summary>One tenant of the store, which the filter names.</summary>
    Tenant,

    /// <summary>Only part of the store: the row says that the counts need the whole of it.</summary>
    NeedsWholeStore,
}

/// <summary>One row of the Message stores table.</summary>
/// <param name="Entry">The store.</param>
/// <param name="Access">What the visitor may read of it.</param>
/// <param name="Counts">The counts shown, or <see langword="null" /> when none is.</param>
/// <param name="Tenants">The first tenants' counts, by tenant id, for the fold; empty with a tenant filter.</param>
/// <param name="TenantCount">How many tenants the store reports counts for.</param>
/// <param name="Failure">Why the read failed, or <see langword="null" />.</param>
internal sealed record WolverineStoreRow(
    WolverineStoreEntry Entry,
    WolverineRowAccess Access,
    WolverineCounts? Counts,
    IReadOnlyList<KeyValuePair<string, WolverineCounts>> Tenants,
    int TenantCount,
    WolverineReadFailure? Failure);

/// <summary>
/// The Message stores page's reads (D57): for each store the visitor may see, the counts Wolverine reports (<c>IMessageStoreAdmin.FetchCountsAsync</c>, exact, one query per store per refresh interval and shared
/// by every circuit), judged before a cached value is served: a whole-store read asks <c>(Store, null, null)</c>, a read filtered to a tenant asks <c>(Store, tenant, null)</c>.
/// </summary>
/// <param name="authorization">The module's policies.</param>
/// <param name="reads">The runner every read goes through.</param>
/// <param name="cache">The shared snapshots.</param>
internal sealed class WolverineStoresService(WolverineAuthorization authorization, WolverineReads reads, WolverineSnapshotCache cache)
{
    /// <summary>The most tenants a row's fold lists.</summary>
    public const int MaxTenantsShown = 50;

    /// <summary>Reads the rows of <paramref name="stores" /> for the visitor, in their order.</summary>
    /// <param name="stores">The stores the visitor may see.</param>
    /// <param name="tenant">The tenant filter, or <see langword="null" /> for the whole of each store.</param>
    /// <param name="cancellationToken">Abandons the call; a read other circuits wait on goes on.</param>
    public async Task<IReadOnlyList<WolverineStoreRow>> ReadAsync(IReadOnlyList<WolverineStoreEntry> stores, string? tenant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stores);

        // One question per store, then every read at once: a slow store does not hold the others.
        List<(WolverineStoreEntry Entry, WolverineRowAccess Access, Task<WolverineReadResult<WolverineStoreSnapshot>>? Read)> started = [];

        foreach (WolverineStoreEntry entry in stores)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (tenant is not null)
            {
                // A store that holds tenants and not this one has nothing for it; one the visitor may not read for the tenant is not shown, and not named.
                if ((entry.TenantIds.Count > 0 && !entry.TenantIds.Contains(tenant, StringComparer.Ordinal))
                    || !await authorization.IsAuthorizedAsync(entry.Store, tenant, null, cancellationToken))
                {
                    continue;
                }

                started.Add((entry, WolverineRowAccess.Tenant, ReadSnapshotAsync(entry, cancellationToken)));
            }
            else if (await authorization.IsAuthorizedAsync(entry.Store, null, null, cancellationToken))
            {
                started.Add((entry, WolverineRowAccess.Whole, ReadSnapshotAsync(entry, cancellationToken)));
            }
            else
            {
                started.Add((entry, WolverineRowAccess.NeedsWholeStore, null));
            }
        }

        List<WolverineStoreRow> rows = [];

        foreach ((WolverineStoreEntry entry, WolverineRowAccess access, Task<WolverineReadResult<WolverineStoreSnapshot>>? read) in started)
        {
            if (read is null)
            {
                rows.Add(new WolverineStoreRow(entry, access, null, [], 0, null));
                continue;
            }

            WolverineReadResult<WolverineStoreSnapshot> result = await read.ConfigureAwait(false);

            rows.Add(result.Value is { } snapshot ? Row(entry, access, snapshot, tenant) : new WolverineStoreRow(entry, access, null, [], 0, result.Failure));
        }

        return rows;
    }

    private Task<WolverineReadResult<WolverineStoreSnapshot>> ReadSnapshotAsync(WolverineStoreEntry entry, CancellationToken cancellationToken) =>
        cache.GetAsync(
            entry.Store,
            () => reads.RunAsync(entry.Store, token => FetchAsync(entry, token), CancellationToken.None),
            cancellationToken);

    /// <summary>The counts of a store, which Wolverine's member reads without a token: the wait is the timeout's.</summary>
    private static async Task<WolverineStoreSnapshot> FetchAsync(WolverineStoreEntry entry, CancellationToken cancellationToken)
    {
        // Awaited as a plain Task and read after it completed: awaiting a Task of Wolverine's own type would put that type in the compiler's awaiter machinery, which the allow-list would have to name by the
        // state machine's generated name.
        Task<PersistedCounts> fetch = entry.MessageStore.Admin.FetchCountsAsync();
        await ((Task) fetch).WaitAsync(cancellationToken).ConfigureAwait(false);
        PersistedCounts counts = fetch.Result;

        Dictionary<string, WolverineCounts> tenants = new(StringComparer.Ordinal);

        foreach (KeyValuePair<string, PersistedCounts> pair in counts.Tenants)
        {
            tenants[pair.Key] = Map(pair.Value);
        }

        return new WolverineStoreSnapshot(Map(counts), tenants);
    }

    private static WolverineCounts Map(PersistedCounts counts) =>
        new(counts.Incoming, counts.Scheduled, counts.ScheduledDue, counts.Outgoing, counts.OldestOutgoing, counts.Handled, counts.DeadLetter);

    private static WolverineStoreRow Row(WolverineStoreEntry entry, WolverineRowAccess access, WolverineStoreSnapshot snapshot, string? tenant)
    {
        if (tenant is not null)
        {
            // The tenant's own counts when the store reports them; the whole store's when the store is this tenant's own database; nothing otherwise.
            WolverineCounts? counts = snapshot.Tenants.TryGetValue(tenant, out WolverineCounts? known)
                ? known
                : entry.TenantIds.Contains(tenant, StringComparer.Ordinal) ? snapshot.Counts : null;

            return new WolverineStoreRow(entry, access, counts, [], 0, null);
        }

        List<KeyValuePair<string, WolverineCounts>> shown = [.. snapshot.Tenants.OrderBy(static x => x.Key, StringComparer.Ordinal).Take(MaxTenantsShown)];

        return new WolverineStoreRow(entry, access, snapshot.Counts, shown, snapshot.Tenants.Count, null);
    }
}
