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

/// <summary>What a visitor may read of a store's row.</summary>
internal enum WolverineRowAccess
{
    /// <summary>The whole store: its counts.</summary>
    Whole,

    /// <summary>The store is exclusively one tenant's database, and the visitor may read it for that tenant.</summary>
    Tenant,

    /// <summary>Only part of the store, or a store its tenants share: the row says that its counts are the whole store's and need access to all of it. Such a store is not read.</summary>
    NeedsWholeStore,
}

/// <summary>One row of the Message stores table.</summary>
/// <param name="Entry">The store.</param>
/// <param name="Access">What the visitor may read of it.</param>
/// <param name="Counts">The counts shown, or <see langword="null" /> when none is.</param>
/// <param name="Failure">Why the read failed, or <see langword="null" />.</param>
internal sealed record WolverineStoreRow(WolverineStoreEntry Entry, WolverineRowAccess Access, WolverineCounts? Counts, WolverineReadFailure? Failure);

/// <summary>
/// The Message stores page's reads (D57): for each store the visitor may see, the counts Wolverine reports (<c>IMessageStoreAdmin.FetchCountsAsync</c>, exact, one query per store per refresh interval and shared
/// by every circuit), judged before a cached value is served.
/// </summary>
/// <remarks>
/// <b>Wolverine keeps no tenant filter inside one database</b>, so a count is the whole database's: it is a whole-store read, asked <c>(Store, null, null)</c>, unless the store is exclusively one tenant's database
/// (<see cref="WolverineStoreEntry.ExclusiveTenant" />), where <c>(Store, tenant, null)</c> opens it too. A tenant filter narrows the stores to the databases that can hold the tenant and never the rows of a shared
/// one: under it a store shows counts only if it is exclusively that tenant's, and a shared store says that its counts need the whole store. A row that shows no counts is not read.
/// </remarks>
/// <param name="authorization">The module's policies.</param>
/// <param name="reads">The runner every read goes through.</param>
/// <param name="cache">The shared snapshots.</param>
internal sealed class WolverineStoresService(WolverineAuthorization authorization, WolverineReads reads, WolverineSnapshotCache cache)
{
    /// <summary>The kind of read this service's counts are, which keys them in the shared snapshots.</summary>
    internal const string CountsRead = "counts";

    /// <summary>Reads the rows of <paramref name="stores" /> for the visitor, in their order.</summary>
    /// <param name="stores">The stores the visitor may see.</param>
    /// <param name="tenant">The tenant filter, or <see langword="null" /> for none.</param>
    /// <param name="cancellationToken">Abandons the call; a read other circuits wait on goes on.</param>
    public async Task<IReadOnlyList<WolverineStoreRow>> ReadAsync(IReadOnlyList<WolverineStoreEntry> stores, string? tenant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stores);

        // One question set per store, then every read at once: a slow store does not hold the others.
        List<(WolverineStoreEntry Entry, WolverineRowAccess Access, Task<WolverineReadResult<WolverineCounts>>? Read)> started = [];

        foreach (WolverineStoreEntry entry in stores)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (tenant is not null)
            {
                // A store that holds other tenants and not this one has nothing for it.
                if (entry.TenantIds.Count > 0 && !entry.TenantIds.Contains(tenant, StringComparer.Ordinal))
                {
                    continue;
                }

                if (entry.ExclusiveTenant is null)
                {
                    // Shared (or conjoined): its counts are every tenant's, which no filter narrows.
                    started.Add((entry, WolverineRowAccess.NeedsWholeStore, null));
                }
                else if (await authorization.IsAuthorizedAsync(entry.Store, tenant, null, cancellationToken))
                {
                    started.Add((entry, WolverineRowAccess.Tenant, ReadCounts(entry, cancellationToken)));
                }

                // Exclusively the tenant's and refused: not shown, and not named.
                continue;
            }

            if (await authorization.IsAuthorizedAsync(entry.Store, null, null, cancellationToken))
            {
                started.Add((entry, WolverineRowAccess.Whole, ReadCounts(entry, cancellationToken)));
            }
            else if (entry.ExclusiveTenant is { } only && await authorization.IsAuthorizedAsync(entry.Store, only, null, cancellationToken))
            {
                started.Add((entry, WolverineRowAccess.Tenant, ReadCounts(entry, cancellationToken)));
            }
            else
            {
                started.Add((entry, WolverineRowAccess.NeedsWholeStore, null));
            }
        }

        List<WolverineStoreRow> rows = [];

        foreach ((WolverineStoreEntry entry, WolverineRowAccess access, Task<WolverineReadResult<WolverineCounts>>? read) in started)
        {
            if (read is null)
            {
                rows.Add(new WolverineStoreRow(entry, access, null, null));
                continue;
            }

            WolverineReadResult<WolverineCounts> result = await read.ConfigureAwait(false);

            rows.Add(new WolverineStoreRow(entry, access, result.Value, result.Failure));
        }

        return rows;
    }

    private Task<WolverineReadResult<WolverineCounts>> ReadCounts(WolverineStoreEntry entry, CancellationToken cancellationToken) =>
        cache.GetAsync(
            CountsRead,
            entry.Store,
            () => reads.RunAsync(entry.Store, token => FetchAsync(entry, token), CancellationToken.None),
            cancellationToken);

    /// <summary>The counts of a store, which Wolverine's member reads without a token: the wait is the timeout's.</summary>
    private static async Task<WolverineCounts> FetchAsync(WolverineStoreEntry entry, CancellationToken cancellationToken)
    {
        // Awaited as a plain Task and read after it completed: awaiting a Task of Wolverine's own type would put that type in the compiler's awaiter machinery, which the allow-list would have to name by the
        // state machine's generated name.
        Task<PersistedCounts> fetch = entry.MessageStore.Admin.FetchCountsAsync();

        // A read abandoned at the timeout may fault later: its failure is observed here, so that it is no unobserved task exception (the runner has already said the read failed).
        Task observed = fetch;
        _ = observed.ContinueWith(static task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        await observed.WaitAsync(cancellationToken).ConfigureAwait(false);
        PersistedCounts counts = fetch.Result;

        return new WolverineCounts(counts.Incoming, counts.Scheduled, counts.ScheduledDue, counts.Outgoing, counts.OldestOutgoing, counts.Handled, counts.DeadLetter);
    }
}
