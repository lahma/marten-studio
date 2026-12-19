using Microsoft.AspNetCore.Components;

namespace DataStudio.Wolverine.Services;

/// <summary>Why the circuit has, or has not, a store in scope.</summary>
internal enum WolverineScopeStatus
{
    /// <summary>Not loaded yet.</summary>
    Unknown,

    /// <summary>The host has no Wolverine.</summary>
    NoWolverine,

    /// <summary>The host has not started: Wolverine has not found its stores.</summary>
    NotStarted,

    /// <summary>Wolverine holds stores and the visitor may see none, or Wolverine holds none.</summary>
    NoStoreYouMaySee,

    /// <summary>The address names a store, or a store and tenant, that does not exist or is not open to the visitor: the two read alike.</summary>
    NotFound,

    /// <summary>A store is in scope.</summary>
    Ready,
}

/// <summary>
/// What the circuit's Wolverine pages are about (D34, D57): the store in scope, the tenant filter, and the stores this visitor may see. The shell's own state is not generalised; this is the module's own.
/// </summary>
/// <remarks>
/// <para>
/// <b>The address.</b> The store travels as <c>?mstore=&lt;address&gt;</c> and the tenant as <c>?mtenant=&lt;id&gt;</c> (D9, D57), read once when the state first loads and written back by the selector once the circuit is
/// interactive and after <see cref="AddressRead" />. The stores are the catalog's (<see cref="WolverineStoreCatalog" />): a name that is not in it is "not found", whatever the policy says.
/// </para>
/// <para>
/// <b>Who may see what.</b> A store is listed for a visitor when the store policy allows <c>(Store, null, null)</c>, or allows <c>(Store, t, null)</c> for at least one tenant id Wolverine knows for it. An address
/// that names a store and a tenant is let in when the policy allows <c>(Store, tenant, null)</c>, listed or not: that is how a visitor allowed only one tenant of a conjoined store, whose tenants Wolverine does not list,
/// reaches it. A store the visitor may not see reads as one that does not exist, so a refusal names nothing. The default store is the first one listed.
/// </para>
/// <para>
/// <b>A picked store is validated.</b> <see cref="SetStoreAsync" /> accepts only an address in <see cref="AvailableStores" />, compared ordinally: a <c>change</c> event's value comes from the browser, and Blazor does
/// not check it against the options the server rendered.
/// </para>
/// <para>
/// <b>It stays on its caller's dispatcher.</b> No await here lets go of the caller's context (no <c>ConfigureAwait(false)</c>), so <see cref="ScopeChanged" />'s handlers run on the circuit's dispatcher and may draw
/// before they await (docs/maintainers/ui.md, "Circuit state stays on the dispatcher").
/// </para>
/// </remarks>
/// <param name="catalog">The stores Wolverine holds.</param>
/// <param name="authorization">The module's policies.</param>
/// <param name="navigation">The circuit's address.</param>
internal sealed class WolverineState(WolverineStoreCatalog catalog, WolverineAuthorization authorization, NavigationManager navigation)
{
    private Task? initialization;
    private string? tenantsFor;
    private string? requestedStore;
    private string? requestedTenant;

    /// <summary>Why there is, or is not, a store in scope.</summary>
    public WolverineScopeStatus Status { get; private set; } = WolverineScopeStatus.Unknown;

    /// <summary>The store in scope, or <see langword="null" /> when <see cref="Status" /> is not <see cref="WolverineScopeStatus.Ready" />.</summary>
    public WolverineStoreEntry? ActiveStore { get; private set; }

    /// <summary>The tenant filter, or <see langword="null" /> for none.</summary>
    public string? Tenant { get; private set; }

    /// <summary>The stores the policy lists for this visitor, in the catalog's order.</summary>
    public IReadOnlyList<WolverineStoreEntry> AvailableStores { get; private set; } = [];

    /// <summary>
    /// The tenant ids the selector offers for <see cref="ActiveStore" />: those Wolverine holds for it that the store policy allows the visitor to address (the policy is asked about each, so that a list never names a tenant a
    /// visitor may not read), at most <see cref="MaxListedTenants" />. Empty for a store with none; a tenant past the cap, or one Wolverine does not list, is typed.
    /// </summary>
    public IReadOnlyList<string> AvailableTenants { get; private set; } = [];

    /// <summary>The most tenants the selector lists (and asks the policy about) for one store.</summary>
    public const int MaxListedTenants = 200;

    /// <summary>Whether the address's own store and tenant were read; the address is not rewritten before they were.</summary>
    public bool AddressRead { get; private set; }

    /// <summary>Raised after the store, the tenant or the status changed, or the stores listed did. Awaited one handler after another (hard rule 6: never an <c>Action</c>).</summary>
    public event Func<Task>? ScopeChanged;

    /// <summary>Loads the stores and reads the address, once; later calls wait for the same load, except that a host that had no Wolverine started yet is asked again.</summary>
    /// <param name="cancellationToken">Abandons this caller's wait.</param>
    public async Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        // Listing is pure, and a host that was not started, or had no stores, may have them now: the load is kept only once it found some.
        if (initialization is not null && Status is WolverineScopeStatus.NotStarted or WolverineScopeStatus.NoWolverine)
        {
            initialization = null;
        }

        Task load = initialization ??= InitializeAsync(cancellationToken);

        try
        {
            await load.WaitAsync(cancellationToken);
        }
        catch when (load.IsFaulted)
        {
            _ = Interlocked.CompareExchange(ref initialization, null, load);
            throw;
        }
    }

    private async Task InitializeAsync(CancellationToken cancellationToken)
    {
        requestedStore = WolverineAddress.Get(navigation.Uri, WolverineAddress.StoreParameter);
        requestedTenant = WolverineAddress.NormalizeTenant(WolverineAddress.Get(navigation.Uri, WolverineAddress.TenantParameter));

        await ResolveAsync(relist: true, cancellationToken);
        AddressRead = true;
    }

    /// <summary>Lists the stores again and resolves the scope again: what a tenant database Wolverine found since, or a policy that changed, did. Notifies only when something moved.</summary>
    /// <param name="relistTenants">
    /// Whether the header's tenant list is asked of the policy again (a question a tenant). A page that reloads on a timer passes <see langword="false" />: the list is then taken again only when the store in scope, or the tenant ids
    /// Wolverine holds for it, changed.
    /// </param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    public async Task ReloadAsync(bool relistTenants = true, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);

        string before = Fingerprint();
        await ResolveAsync(relistTenants, cancellationToken);

        if (!string.Equals(before, Fingerprint(), StringComparison.Ordinal))
        {
            await NotifyAsync();
        }
    }

    /// <summary>
    /// Takes the store and tenant the circuit's current address names, as every Wolverine page does on its first render: a page reached from another page, or by Back, opens what its address names. An address that
    /// names neither changes nothing.
    /// </summary>
    public async Task ApplyAddressAsync()
    {
        await EnsureInitializedAsync();

        string? store = WolverineAddress.Get(navigation.Uri, WolverineAddress.StoreParameter);
        string? tenant = WolverineAddress.NormalizeTenant(WolverineAddress.Get(navigation.Uri, WolverineAddress.TenantParameter));

        if (store is null && tenant is null)
        {
            return;
        }

        await SetScopeAsync(store ?? requestedStore, tenant);
    }

    /// <summary>
    /// Moves the scope to <paramref name="store" />, if the visitor may see it. Anything else - an address the listing does not carry, or the one already in scope - changes nothing; the tenant filter is kept.
    /// </summary>
    /// <param name="store">The store's address, as a picker or an address named it.</param>
    public async Task SetStoreAsync(string? store)
    {
        await EnsureInitializedAsync();

        if (!AvailableStores.Any(x => string.Equals(x.Store, store, StringComparison.Ordinal)) || string.Equals(ActiveStore?.Store, store, StringComparison.Ordinal))
        {
            return;
        }

        await SetScopeAsync(store, requestedTenant);
    }

    /// <summary>Applies a tenant filter typed in the box: trimmed, and none when empty. A tenant the visitor may not read for reads as one that does not exist.</summary>
    /// <param name="tenant">What the box says.</param>
    public async Task SetTenantAsync(string? tenant)
    {
        await EnsureInitializedAsync();

        string? normalized = WolverineAddress.NormalizeTenant(tenant);

        if (string.Equals(normalized, requestedTenant, StringComparison.Ordinal))
        {
            return;
        }

        await SetScopeAsync(requestedStore, normalized);
    }

    private async Task SetScopeAsync(string? store, string? tenant)
    {
        string before = Fingerprint();

        requestedStore = store;
        requestedTenant = tenant;
        await ResolveAsync(relist: false, CancellationToken.None);

        if (!string.Equals(before, Fingerprint(), StringComparison.Ordinal))
        {
            await NotifyAsync();
        }
    }

    /// <summary>
    /// Decides the scope, then the tenants the selector offers for the store it settled on. The list costs one policy question a tenant (D57), so it is taken when the store in scope changes (or the tenant ids Wolverine holds for it
    /// did) and when <paramref name="relist" /> says so, and is kept across the navigations that move neither (every page asks for the scope on its first render).
    /// </summary>
    private async Task ResolveAsync(bool relist, CancellationToken cancellationToken)
    {
        await ResolveScopeAsync(cancellationToken);

        if (ActiveStore is not { } active)
        {
            AvailableTenants = [];
            tenantsFor = null;
            return;
        }

        string key = active.Store + '\u001f' + string.Join('\u001f', active.TenantIds.Take(MaxListedTenants));

        if (relist || !string.Equals(key, tenantsFor, StringComparison.Ordinal))
        {
            AvailableTenants = await authorization.FilterTenantsAsync(active, MaxListedTenants, cancellationToken);
            tenantsFor = key;
        }
    }

    /// <summary>Lists, filters and picks: the one place the scope is decided.</summary>
    private async Task ResolveScopeAsync(CancellationToken cancellationToken)
    {
        WolverineStoreList list = catalog.Stores();

        if (list.State != WolverineHostState.Started)
        {
            AvailableStores = [];
            ActiveStore = null;
            Tenant = null;
            Status = list.State == WolverineHostState.NoWolverine ? WolverineScopeStatus.NoWolverine : WolverineScopeStatus.NotStarted;
            return;
        }

        IReadOnlyList<WolverineStoreEntry> available = await authorization.FilterStoresAsync(list.Stores, cancellationToken);

        AvailableStores = available;

        if (requestedStore is not null)
        {
            // A store the catalog does not hold is not found. One it holds is open when it is listed, or when the address names a tenant the policy allows for it and the store may hold (it holds no tenant id, or this one);
            // and a tenant named must be one the policy allows and the store may hold.
            WolverineStoreEntry? named = list.Stores.FirstOrDefault(x => string.Equals(x.Store, requestedStore, StringComparison.Ordinal));

            bool open = false;

            if (named is not null)
            {
                bool mayHold = requestedTenant is null || named.TenantIds.Count == 0 || named.TenantIds.Contains(requestedTenant, StringComparer.Ordinal);
                bool tenantAllowed = requestedTenant is not null && mayHold && await authorization.IsAuthorizedAsync(named.Store, requestedTenant, null, cancellationToken);

                open = requestedTenant is null ? available.Contains(named) : tenantAllowed;
            }

            ActiveStore = open ? named : null;
            Tenant = open ? requestedTenant : null;
            Status = open ? WolverineScopeStatus.Ready : WolverineScopeStatus.NotFound;
            return;
        }

        if (available.Count == 0)
        {
            ActiveStore = null;
            Tenant = null;
            Status = WolverineScopeStatus.NoStoreYouMaySee;
            return;
        }

        // No store named: the first one listed. With a tenant filter, the first listed that may hold the tenant (it holds no tenant id, or this one) and that the policy allows for it.
        WolverineStoreEntry? chosen = null;

        foreach (WolverineStoreEntry candidate in available)
        {
            if (requestedTenant is null
                || ((candidate.TenantIds.Count == 0 || candidate.TenantIds.Contains(requestedTenant, StringComparer.Ordinal))
                    && await authorization.IsAuthorizedAsync(candidate.Store, requestedTenant, null, cancellationToken)))
            {
                chosen = candidate;
                break;
            }
        }

        ActiveStore = chosen;
        Tenant = chosen is null ? null : requestedTenant;
        Status = chosen is null ? WolverineScopeStatus.NotFound : WolverineScopeStatus.Ready;
    }

    /// <summary>What a handler of <see cref="ScopeChanged" /> would redraw for: the status, the store, the tenant and the stores listed.</summary>
    private string Fingerprint() =>
        $"{Status}|{ActiveStore?.Store}|{Tenant}|{string.Join('\u001f', AvailableStores.Select(static x => x.Store))}|{string.Join('\u001f', AvailableTenants)}";

    private async Task NotifyAsync()
    {
        Func<Task>? handlers = ScopeChanged;
        if (handlers is null)
        {
            return;
        }

        foreach (Func<Task> handler in handlers.GetInvocationList().Cast<Func<Task>>())
        {
            await handler();
        }
    }
}
