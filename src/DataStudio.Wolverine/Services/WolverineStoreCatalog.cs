using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Services;

/// <summary>Why the catalog lists what it lists: the host has no Wolverine, Wolverine has not started, or it lists the stores Wolverine holds.</summary>
internal enum WolverineHostState
{
    /// <summary>The application's container holds no Wolverine runtime: there is no store.</summary>
    NoWolverine,

    /// <summary>The host has not started (<c>IHostApplicationLifetime.ApplicationStarted</c>): Wolverine has not found its stores, so none is listed.</summary>
    NotStarted,

    /// <summary>The host has started: the stores Wolverine holds are listed, and there may be none.</summary>
    Started,
}

/// <summary>What a listed store is to the application.</summary>
internal enum WolverineStoreKind
{
    /// <summary>The main store, which holds the node information.</summary>
    Main,

    /// <summary>A tenant's database of a multi-tenanted store.</summary>
    TenantDatabase,

    /// <summary>An ancillary store, which belongs to a marker type.</summary>
    Ancillary,
}

/// <summary>One message store the catalog lists: what the module keys a read on, and the store Wolverine reads it from.</summary>
/// <param name="Store">The store's <c>Uri</c> as Wolverine writes it: the resource's <c>Store</c>, and the key of the entry.</param>
/// <param name="Kind">What the store is to the application.</param>
/// <param name="TenantIds">
/// The tenant ids Wolverine holds for the database, copied, distinct and sorted (ordinal): the ids of every store that shares this <c>Uri</c> (Wolverine's PostgreSQL tenancy builds one store per tenant id, even when two
/// tenants share a database), empty for a store with none.
/// </param>
/// <param name="MessageStore">Wolverine's store.</param>
/// <param name="ExclusiveTenant">
/// The one tenant this database is exclusively, and <see langword="null" /> otherwise. Wolverine keeps no tenant filter inside one database (D57): a database is exclusively one tenant's only when every listable store
/// Wolverine has on its <c>Uri</c> is a tenant store (<c>MessageStoreRole.Tenant</c>) and the merged <paramref name="TenantIds" /> are exactly that tenant. A tenant that points at the main database, or at an ancillary or a
/// directly registered store's, shares it with the untenanted messages: the database is shared, whatever its ids say.
/// </param>
internal sealed record WolverineStoreEntry(string Store, WolverineStoreKind Kind, IReadOnlyList<string> TenantIds, IMessageStore MessageStore, string? ExclusiveTenant = null);

/// <summary>The stores the catalog lists, and the state of the host that says why there may be none.</summary>
/// <param name="State">The host's state.</param>
/// <param name="Stores">The stores, in the order main, tenant databases, ancillary stores.</param>
internal sealed record WolverineStoreList(WolverineHostState State, IReadOnlyList<WolverineStoreEntry> Stores)
{
    /// <summary>The list of a host with no Wolverine.</summary>
    public static WolverineStoreList None { get; } = new(WolverineHostState.NoWolverine, []);

    /// <summary>The list of a host that has not started.</summary>
    public static WolverineStoreList NotStarted { get; } = new(WolverineHostState.NotStarted, []);
}

/// <summary>
/// One multi-tenanted store of the runtime: the composite itself, its main database and the databases of its tenancy Wolverine already holds
/// (<c>ITenantedSource.AllActive()</c>, never a refresh).
/// </summary>
/// <param name="Composite">The multi-tenanted store, which is what <c>Stores.Main</c> is when the application's main store is multi-tenanted.</param>
/// <param name="Main">Its main database.</param>
/// <param name="Databases">The tenant databases Wolverine holds.</param>
internal sealed record WolverineTenantedParts(IMessageStore Composite, IMessageStore Main, IReadOnlyList<IMessageStore> Databases);

/// <summary>
/// What the catalog reads of a Wolverine host: the seam that lets its logic be tested without a database (D57, "The stores"). The real reading, of
/// <c>IWolverineRuntime</c>, is <see cref="WolverineRuntimeStoreParts" />. Every member is pure: no IO, and nothing Wolverine would refresh. Only <see cref="State" />
/// may be read before the host has started, and it resolves nothing of Wolverine's.
/// </summary>
internal interface IWolverineStoreParts
{
    /// <summary>The host's state.</summary>
    WolverineHostState State { get; }

    /// <summary>The runtime's main store, which is a composite when the application's main store is multi-tenanted; <see langword="null" /> for none.</summary>
    IMessageStore? Main { get; }

    /// <summary>The multi-tenanted stores of the runtime.</summary>
    IReadOnlyList<WolverineTenantedParts> MultiTenanted { get; }

    /// <summary>The store inside each ancillary store of the container.</summary>
    IReadOnlyList<IMessageStore> Ancillary { get; }

    /// <summary>Each <c>IMessageStore</c> registered directly in the container, which Wolverine demotes to ancillary when two claim to be the main one (GH-3226) and which no other source holds then.</summary>
    IReadOnlyList<IMessageStore> Registered { get; }
}

/// <summary>
/// The message stores of the application's Wolverine, read from what the runtime already holds and refreshing nothing (D57, "The stores"): <c>Stores.Main</c> unless it is a
/// composite or the null store; each multi-tenanted store's main database and its active tenant databases; each ancillary store; and each store registered directly in the container.
/// One <c>Uri</c> is one store, the first seen is kept, in the order main, tenant databases by <c>Uri</c>, ancillary stores by <c>Uri</c>, the rest by <c>Uri</c>. Never <c>FindAllAsync</c>,
/// <c>FindDatabaseAsync</c>, <c>FindForTenantAsync</c> or a tenancy's refresh, which migrate a newly found tenant database; never a store's <c>Describe()</c>, whose properties carry the user name.
/// </summary>
/// <param name="parts">What the runtime holds.</param>
internal sealed class WolverineStoreCatalog(IWolverineStoreParts parts)
{
    /// <summary>The stores Wolverine holds now. Pure: no IO, and it never throws for a host that has none.</summary>
    public WolverineStoreList Stores()
    {
        WolverineHostState state = parts.State;

        if (state != WolverineHostState.Started)
        {
            return state == WolverineHostState.NoWolverine ? WolverineStoreList.None : WolverineStoreList.NotStarted;
        }

        IMessageStore? main = parts.Main;
        IReadOnlyList<WolverineTenantedParts> tenanted = parts.MultiTenanted;

        List<(IMessageStore Store, WolverineStoreKind Kind)> mains = [];
        List<(IMessageStore Store, WolverineStoreKind Kind)> tenants = [];
        List<(IMessageStore Store, WolverineStoreKind Kind)> ancillary = [];
        List<(IMessageStore Store, WolverineStoreKind Kind)> registered = [];

        if (main is not null && IsListable(main))
        {
            mains.Add((main, WolverineStoreKind.Main));
        }

        foreach (WolverineTenantedParts composite in tenanted)
        {
            // The multi-tenanted store that is the runtime's main one has the main database; any other is an ancillary store's.
            bool isMain = ReferenceEquals(composite.Composite, main);

            if (IsListable(composite.Main))
            {
                (isMain ? mains : ancillary).Add((composite.Main, isMain ? WolverineStoreKind.Main : WolverineStoreKind.Ancillary));
            }

            foreach (IMessageStore database in composite.Databases)
            {
                if (IsListable(database))
                {
                    tenants.Add((database, WolverineStoreKind.TenantDatabase));
                }
            }
        }

        foreach (IMessageStore inner in parts.Ancillary)
        {
            if (IsListable(inner))
            {
                ancillary.Add((inner, WolverineStoreKind.Ancillary));
            }
        }

        foreach (IMessageStore direct in parts.Registered)
        {
            if (IsListable(direct))
            {
                registered.Add((direct, ReferenceEquals(direct, main) ? WolverineStoreKind.Main : WolverineStoreKind.Ancillary));
            }
        }

        List<WolverineStoreEntry> entries = [];
        Dictionary<string, SortedSet<string>> tenantIds = new(StringComparer.Ordinal);
        HashSet<string> shared = new(StringComparer.Ordinal);

        Add(mains, entries, tenantIds, shared, sort: false);
        Add(tenants, entries, tenantIds, shared, sort: true);
        Add(ancillary, entries, tenantIds, shared, sort: true);
        Add(registered, entries, tenantIds, shared, sort: true);

        return new WolverineStoreList(
            WolverineHostState.Started,
            [.. entries.Select(entry => entry with
            {
                TenantIds = [.. tenantIds[entry.Store]],
                ExclusiveTenant = !shared.Contains(entry.Store) && tenantIds[entry.Store].Count == 1 ? tenantIds[entry.Store].Min : null,
            })]);
    }

    /// <summary>
    /// Appends a group to the list, by <c>Uri</c> when it is to be sorted, keeping the first store seen of each <c>Uri</c> and merging into it the tenant ids of every other store that shares the <c>Uri</c>, in this group
    /// or an earlier or later one. A <c>Uri</c> that any store of a role other than <c>Tenant</c> (the main store, an ancillary one, a directly registered one) has is noted in <paramref name="shared" />: a tenant that
    /// points at that database does not make it the tenant's alone.
    /// </summary>
    private static void Add(
        List<(IMessageStore Store, WolverineStoreKind Kind)> group,
        List<WolverineStoreEntry> entries,
        Dictionary<string, SortedSet<string>> tenants,
        HashSet<string> shared,
        bool sort)
    {
        List<(string Uri, IMessageStore Store, WolverineStoreKind Kind)> keyed = [];

        foreach ((IMessageStore store, WolverineStoreKind kind) in group)
        {
            keyed.Add((store.Uri.ToString(), store, kind));
        }

        if (sort)
        {
            keyed.Sort(static (left, right) => string.CompareOrdinal(left.Uri, right.Uri));
        }

        foreach ((string uri, IMessageStore store, WolverineStoreKind kind) in keyed)
        {
            bool first = !tenants.TryGetValue(uri, out SortedSet<string>? merged);

            if (first)
            {
                merged = new SortedSet<string>(StringComparer.Ordinal);
                tenants[uri] = merged;
            }

            List<string> ids = CopyTenantIds(store, out bool hasDefaultTenant);

            foreach (string id in ids)
            {
                merged!.Add(id);
            }

            // Wolverine's default tenant is no tenant, and a database that holds it holds untenanted messages: it is not exclusively another tenant's.
            if (hasDefaultTenant)
            {
                shared.Add(uri);
            }

            if (store.Role != MessageStoreRole.Tenant)
            {
                shared.Add(uri);
            }

            if (first)
            {
                // The ids are filled in when every group has been read: a later store of this Uri still adds its own.
                entries.Add(new WolverineStoreEntry(uri, kind, [], store));
            }
        }
    }

    /// <summary>
    /// The tenant ids a store holds, copied. <c>IMessageStore.TenantIds</c> is the store's own live <c>List&lt;string&gt;</c>, to which Wolverine adds a tenant while the host runs, and copying a list that grows during the
    /// copy can throw an <see cref="ArgumentException" /> (the destination is smaller than the source was when it was counted). One retry settles it: a second collision in a row would need another tenant added in the same few microseconds.
    /// </summary>
    private static List<string> CopyTenantIds(IMessageStore store, out bool hasDefaultTenant)
    {
        List<string> copy;

        try
        {
            copy = new List<string>(store.TenantIds);
        }
        catch (ArgumentException)
        {
            copy = new List<string>(store.TenantIds);
        }

        // Wolverine's default tenant is no tenant: it is not an id a policy is asked about, and not one that makes a database a tenant's.
        List<string> tenants = [];
        hasDefaultTenant = false;

        foreach (string id in copy)
        {
            if (WolverineTenant.Normalize(id) is { } tenant)
            {
                tenants.Add(tenant);
            }
            else
            {
                hasDefaultTenant = true;
            }
        }

        return tenants;
    }

    /// <summary>A store that holds messages: not a composite, whose parts are listed instead, and not the null store of an application with no durable messaging.</summary>
    private static bool IsListable(IMessageStore store) => store.Role != MessageStoreRole.Composite && store is not NullMessageStore;
}
