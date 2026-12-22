using System.Security.Claims;

using DataStudio.Database.Services;
using DataStudio.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The Wolverine module's authorization (D5, D57): the store and write policies, asked about a <see cref="WolverineStoreResource" /> on every call.
/// </summary>
/// <remarks>
/// <para>
/// <b>It never asks the shell's policies, and never falls back to them.</b> The other modules' policies are written for their own resources, and handing one a <see cref="WolverineStoreResource" /> under the same
/// policy name is what D30 forbids. With neither of the module's policies set nothing is asked and everything passes (the shell's <c>AuthorizationPolicy</c> has decided who gets in).
/// </para>
/// <para>
/// <b>What a question asks.</b> The <c>store</c> in every resource is the catalog's own address, never a visitor's spelling. A read (no capability) asks
/// <see cref="WolverineModuleOptions.StoreAuthorizationPolicy" />: a whole-store read with <c>TenantId</c> <see langword="null" />, a list filtered to a tenant with the tenant. A capability's use asks the
/// store policy first, capability unnamed, and then <c>WriteAuthorizationPolicy ?? StoreAuthorizationPolicy</c> with the capability named.
/// </para>
/// <para>
/// <b>A policy that cannot answer has allowed nothing</b> (D5). When anything the host supplies for one question - the authentication state, the authorization service, a policy's handler - throws, the answer
/// is <see langword="false" />, written as event 9720 once per window per policy and kind of failure and at Debug between. When the caller's own token is cancelled the question is abandoned and the
/// cancellation propagates (<see cref="StudioVisitor.IsOwnCancellation" />); when it is not, everything thrown is a refusal, a handler's own cancellation or timeout included.
/// </para>
/// </remarks>
/// <param name="options">The module's options.</param>
/// <param name="authorizationService">The application's policy evaluator.</param>
/// <param name="authenticationStateProvider">Who is asking.</param>
/// <param name="logger">Where event 9720 goes.</param>
/// <param name="throttle">The window that makes event 9720 a Warning once; optional so that a test can build the service by hand (without it every failure is a Warning).</param>
internal sealed class WolverineAuthorization(
    IOptions<WolverineModuleOptions> options,
    IAuthorizationService authorizationService,
    AuthenticationStateProvider authenticationStateProvider,
    ILogger<WolverineAuthorization> logger,
    StudioLogThrottle? throttle = null)
{
    private const string StorePolicy = "store";
    private const string WritePolicy = "write";
    private const string Site = "wolverine-policy";

    /// <summary>Whether any of the module's policies is configured at all.</summary>
    public bool IsEnabled =>
        !string.IsNullOrWhiteSpace(options.Value.StoreAuthorizationPolicy)
        || !string.IsNullOrWhiteSpace(options.Value.WriteAuthorizationPolicy);

    /// <summary>The policy a question about <paramref name="capability" /> goes to, or <see langword="null" /> when nothing is configured for it.</summary>
    /// <param name="capability">The capability, or <see langword="null" /> for a read.</param>
    public string? PolicyFor(WolverineCapability? capability)
    {
        string? store = Normalize(options.Value.StoreAuthorizationPolicy);

        return capability is null ? store : Normalize(options.Value.WriteAuthorizationPolicy) ?? store;
    }

    /// <summary>
    /// What the visitor may read of a store's rows (D57): the whole store (<c>(Store, null, null)</c>), or the store that is exclusively one tenant's database for that tenant (<c>(Store, tenant, null)</c>), or nothing: Wolverine keeps no
    /// tenant filter inside one database, so every list, count and stuck message of a store is a whole-store read.
    /// </summary>
    /// <param name="entry">The store.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    public async ValueTask<WolverineRowAccess> ReadAccessAsync(WolverineStoreEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (await IsAuthorizedAsync(entry.Store, null, null, cancellationToken).ConfigureAwait(false))
        {
            return WolverineRowAccess.Whole;
        }

        return entry.ExclusiveTenant is { } only && await IsAuthorizedAsync(entry.Store, only, null, cancellationToken).ConfigureAwait(false)
            ? WolverineRowAccess.Tenant
            : WolverineRowAccess.NeedsWholeStore;
    }

    /// <summary>
    /// Whether the visitor may use <paramref name="capability" /> on one dead letter: asked with the dead letter's own tenant, and for one with no tenant with the whole store and then, in a database that is exclusively one tenant's, with
    /// that tenant. The service asks it before it writes; a page asks it when it loads, only to draw a button the answer would refuse as disabled, which is not an attempt and leaves no audit entry.
    /// </summary>
    /// <param name="entry">The store.</param>
    /// <param name="tenantId">The dead letter's tenant, or <see langword="null" /> for none.</param>
    /// <param name="capability">Replay or discard.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    public async ValueTask<bool> MayWriteOneAsync(WolverineStoreEntry entry, string? tenantId, WolverineCapability capability, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return await IsAuthorizedAsync(entry.Store, tenantId, capability, cancellationToken).ConfigureAwait(false)
            || (tenantId is null && entry.ExclusiveTenant is { } only && await IsAuthorizedAsync(entry.Store, only, capability, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Whether the visitor may use <paramref name="capability" /> on rows of a store's list: asked for what the visitor may read of it (<see cref="ReadAccessAsync" />), the whole store or the one tenant whose database it exclusively is.
    /// Who asks, and when, is as for <see cref="MayWriteOneAsync" />.
    /// </summary>
    /// <param name="entry">The store.</param>
    /// <param name="access">What the visitor may read of the store's rows.</param>
    /// <param name="capability">Replay or discard.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    public async ValueTask<bool> MayWriteRowsAsync(WolverineStoreEntry entry, WolverineRowAccess access, WolverineCapability capability, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return access != WolverineRowAccess.NeedsWholeStore
            && await IsAuthorizedAsync(entry.Store, access == WolverineRowAccess.Tenant ? entry.ExclusiveTenant : null, capability, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether the visitor of this circuit may reach <paramref name="store" /> (for <paramref name="tenantId" />, or the whole store for <see langword="null" />).</summary>
    /// <param name="store">The store's address as the catalog lists it.</param>
    /// <param name="tenantId">The tenant a list is filtered to, or <see langword="null" /> for a read of the whole store.</param>
    /// <param name="capability">The capability being used, or <see langword="null" /> for a read.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    public async ValueTask<bool> IsAuthorizedAsync(string store, string? tenantId, WolverineCapability? capability = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!IsEnabled)
        {
            return true;
        }

        AskTrace trace = new();

        try
        {
            ClaimsPrincipal user = await PrincipalAsync().ConfigureAwait(false);
            return await AskOneAsync(user, store, tenantId, capability, trace, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            // The caller's token was cancelled and something else was thrown (a handler's scoped service, disposed with the circuit): the question was abandoned, not failed.
            cancellationToken.ThrowIfCancellationRequested();

            Refuse(exception, trace, store);
            return false;
        }
    }

    /// <summary>The same question for a caller that already holds the principal (the audit gate, the listing).</summary>
    /// <param name="user">The visitor.</param>
    /// <param name="store">The store's address.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    /// <param name="capability">The capability being used, or <see langword="null" /> for a read.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    public async ValueTask<bool> IsAuthorizedAsync(ClaimsPrincipal user, string store, string? tenantId, WolverineCapability? capability = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(store);

        AskTrace trace = new();

        try
        {
            return await AskOneAsync(user, store, tenantId, capability, trace, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Refuse(exception, trace, store);
            return false;
        }
    }

    /// <summary>
    /// The stores of <paramref name="stores" /> the visitor may see, in the order they arrived: a store is listed when the store policy allows <c>(Store, null, null)</c>, or when the store is exclusively one tenant's
    /// database and it allows <c>(Store, t, null)</c>. The principal is fetched once; a store whose question throws is not listed, and 9720 says so once.
    /// </summary>
    /// <param name="stores">The catalog's entries.</param>
    /// <param name="cancellationToken">Checked between questions.</param>
    public async ValueTask<IReadOnlyList<WolverineStoreEntry>> FilterStoresAsync(IEnumerable<WolverineStoreEntry> stores, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stores);

        WolverineStoreEntry[] candidates = [.. stores];

        if (!IsEnabled)
        {
            return candidates;
        }

        if (candidates.Length == 0 || await PrincipalOrNullAsync(candidates[0].Store, cancellationToken).ConfigureAwait(false) is not { } user)
        {
            return [];
        }

        List<WolverineStoreEntry> allowed = [];

        foreach (WolverineStoreEntry entry in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await IsListedAsync(user, entry, cancellationToken).ConfigureAwait(false))
            {
                allowed.Add(entry);
            }
        }

        return allowed;
    }

    /// <summary>
    /// The tenant ids of <paramref name="entry" /> the visitor may address, in the entry's order, at most <paramref name="max" /> of them: the store policy is asked <c>(Store, tenant, null)</c> about each, for one principal fetched
    /// once. With no policy configured every one of them. A tenant whose question throws is not listed, and 9720 says so once; a principal the provider cannot name lists none.
    /// </summary>
    /// <param name="entry">The store.</param>
    /// <param name="max">The most tenants to consider (and to ask about).</param>
    /// <param name="cancellationToken">Checked between questions.</param>
    public async ValueTask<IReadOnlyList<string>> FilterTenantsAsync(WolverineStoreEntry entry, int max, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        string[] candidates = [.. entry.TenantIds.Take(max)];

        if (!IsEnabled)
        {
            return candidates;
        }

        if (candidates.Length == 0 || await PrincipalOrNullAsync(entry.Store, cancellationToken).ConfigureAwait(false) is not { } user)
        {
            return [];
        }

        List<string> allowed = [];

        foreach (string tenant in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await IsAuthorizedAsync(user, entry.Store, tenant, null, cancellationToken).ConfigureAwait(false))
            {
                allowed.Add(tenant);
            }
        }

        return allowed;
    }

    /// <summary>Who the circuit belongs to, <c>anonymous</c> when nothing has said, and <c>(unknown)</c> when the authentication state provider could not answer.</summary>
    public ValueTask<string> UserNameAsync() => StudioVisitor.NameOfAsync(authenticationStateProvider);

    /// <summary>
    /// Whether a store is listed: the store policy allows <c>(Store, null, null)</c>, or the store is exclusively one tenant's database (<see cref="WolverineStoreEntry.ExclusiveTenant" />) and it allows
    /// <c>(Store, tenant, null)</c>. At most two questions a store, however many tenant ids Wolverine holds for it: Wolverine keeps no tenant filter inside one database, so a store shared by tenants is the whole
    /// store's to read (D57).
    /// </summary>
    private async ValueTask<bool> IsListedAsync(ClaimsPrincipal user, WolverineStoreEntry entry, CancellationToken cancellationToken)
    {
        if (await IsAuthorizedAsync(user, entry.Store, null, null, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        return entry.ExclusiveTenant is { } tenant && await IsAuthorizedAsync(user, entry.Store, tenant, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The raw question: the policies against the resource, throwing whatever the host's service throws. The overloads above convert a throw into a refusal.</summary>
    private async ValueTask<bool> AskOneAsync(ClaimsPrincipal user, string store, string? tenantId, WolverineCapability? capability, AskTrace trace, CancellationToken cancellationToken)
    {
        string? storePolicy = Normalize(options.Value.StoreAuthorizationPolicy);
        string? writePolicy = Normalize(options.Value.WriteAuthorizationPolicy);

        if (capability is null)
        {
            trace.Policy = StorePolicy;
            return storePolicy is null
                || await AskAsync(user, storePolicy, new WolverineStoreResource(store, tenantId, null), cancellationToken).ConfigureAwait(false);
        }

        // A capability's use: the store policy is always asked first, with no capability named, since it decides which stores the visitor may reach at all; then the capability is asked of the write
        // policy, which falls back to the store policy.
        WolverineStoreResource named = new(store, tenantId, capability.Value.ToString());

        trace.Policy = StorePolicy;
        if (storePolicy is not null
            && !await AskAsync(user, storePolicy, named with { Capability = null }, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        string? policy = writePolicy ?? storePolicy;
        trace.Policy = writePolicy is null ? StorePolicy : WritePolicy;
        return policy is null || await AskAsync(user, policy, named, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<bool> AskAsync(ClaimsPrincipal user, string policy, WolverineStoreResource resource, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        AuthorizationResult result = await authorizationService.AuthorizeAsync(user, resource, policy).ConfigureAwait(false);
        return result.Succeeded;
    }

    private async ValueTask<ClaimsPrincipal> PrincipalAsync()
    {
        AuthenticationState state = await authenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(false);
        return state.User;
    }

    /// <summary>The principal of a sweep, or <see langword="null" /> when the provider could not say (written as 9720 for <paramref name="store" />, which allows nobody). The caller's cancellation propagates.</summary>
    private async ValueTask<ClaimsPrincipal?> PrincipalOrNullAsync(string store, CancellationToken cancellationToken)
    {
        try
        {
            return await PrincipalAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Refuse(exception, new AskTrace(), store);
            return null;
        }
    }

    private static string? Normalize(string? policy) => string.IsNullOrWhiteSpace(policy) ? null : policy;

    /// <summary>Which policy a question was on when it failed.</summary>
    private sealed class AskTrace
    {
        public string Policy { get; set; } = StorePolicy;
    }

    /// <summary>Writes event 9720 for a policy that could not answer: Warning the first time in a window for this policy and kind of failure, Debug after, with the exception attached.</summary>
    private void Refuse(Exception exception, AskTrace trace, string store)
    {
        LogLevel level = StudioLogThrottle.LevelOrWarning(throttle, Site, trace.Policy, null, StudioLogThrottle.KindOf(exception));

        logger.PolicyFailed(level, exception, trace.Policy, store);
    }
}
