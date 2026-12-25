using System.Security.Claims;

using DataStudio.Services;
using DataStudio.Services.Settings;
using DataStudio.Database.Services.Settings;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;

namespace DataStudio.Database.Services;

/// <summary>
/// Holds the scope policy (<see cref="IDatabaseSettings.ScopePolicy" />) and the write policy
/// (<see cref="IDatabaseSettings.WritePolicy" />) against the resource the studio's descriptor builds for a scope
/// (<see cref="StudioDescriptor.CreateResource" /> - the Marten module's public <c>MartenStoreResource</c>).
/// </summary>
/// <remarks>
/// <para>
/// The visitor comes from <see cref="AuthenticationStateProvider" /> and not from an
/// <c>HttpContext</c>: a rendered studio is a circuit, and its request is long gone by the time a page
/// asks for anything. The endpoint policy (<see cref="IShellSettings.AuthorizationPolicy" />) has
/// already decided who gets in; this decides which source, database and tenant, and it is asked on
/// <em>every</em> data call rather than only at the selector (plan D5).
/// </para>
/// <para>
/// With no scope policy configured nothing is asked and everything passes, which is what keeps an
/// application that never set the option exactly as it was.
/// </para>
/// </remarks>
internal sealed class StudioAuthorization
{
    private readonly IDatabaseSettings settings;
    private readonly StudioDescriptor descriptor;
    private readonly IAuthorizationService authorizationService;
    private readonly AuthenticationStateProvider authenticationStateProvider;
    private readonly ILogger<StudioAuthorization> logger;
    private readonly StudioLogThrottle? throttle;

    /// <remarks>
    /// <paramref name="throttle" /> is optional so that a test can build the service by hand; the container always supplies it, and
    /// without one every failure is simply a Warning (<see cref="StudioLogThrottle.LevelOrWarning" />).
    /// </remarks>
    public StudioAuthorization(
        IDatabaseSettings settings,
        StudioDescriptor descriptor,
        IAuthorizationService authorizationService,
        AuthenticationStateProvider authenticationStateProvider,
        ILogger<StudioAuthorization> logger,
        StudioLogThrottle? throttle = null)
    {
        this.settings = settings;
        this.descriptor = descriptor;
        this.authorizationService = authorizationService;
        this.authenticationStateProvider = authenticationStateProvider;
        this.logger = logger;
        this.throttle = throttle;
    }

    /// <summary>
    /// Whether a per-store policy is configured at all. A component reads it to know whether it has
    /// anything to wait for before it renders.
    /// </summary>
    public bool IsEnabled => !string.IsNullOrWhiteSpace(settings.ScopePolicy);

    /// <summary>
    /// Whether the visitor may exercise <paramref name="capability" /> on <paramref name="scope" />.
    /// </summary>
    /// <param name="scope">The store, database and tenant being reached.</param>
    /// <param name="capability">
    /// The capability name for a mutating call, or <see langword="null" /> for a read. A non-null value
    /// selects the write policy (<see cref="IDatabaseSettings.WritePolicy" />), falling back to the scope
    /// policy when the host configured only one.
    /// </param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    /// <remarks>
    /// A fault in anything the host supplies for this question - the authentication state, the authorization service, a policy's handler -
    /// is a refusal: the answer is <see langword="false" /> and event 9231 says so once per window per policy and kind of failure (<see cref="AskOneScopeAsync" />).
    /// A cancellation is not a fault and propagates.
    /// </remarks>
    public ValueTask<bool> IsAuthorizedAsync(
        StudioScope scope,
        string? capability = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return AskOneScopeAsync(null, scope, capability, cancellationToken);
    }

    /// <summary>
    /// Whether the visitor may exercise <paramref name="capability" /> on <paramref name="scope" />.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The overload a screen calls. It asks exactly the question
    /// <c>ResolveAsync</c> asks on the visitor's behalf a moment later —
    /// same policy, same resource, same capability name, spelled by
    /// <c>StudioCapability.ToString()</c> the way the write service spells it — so a control this
    /// answers <see langword="false" /> for is a control whose service call would have thrown.
    /// </para>
    /// <para>
    /// It is not the enforcement and must never be mistaken for it (AGENTS.md hard rule 5): a circuit is
    /// a long-lived object a client can drive, so the refusal lives in the service. This is the part a
    /// person reads, and it exists because capabilities are process-wide while a policy is per visitor —
    /// without it, everyone the write policy (<see cref="IDatabaseSettings.WritePolicy" />) refuses sees
    /// live buttons and finds out only after pressing one.
    /// </para>
    /// <para>
    /// Nothing is memoised here. The answer is about <em>this</em> circuit's visitor and this scope, and a
    /// cache on a service that outlives either is how one person's answer is shown to another.
    /// </para>
    /// </remarks>
    public ValueTask<bool> IsAuthorizedAsync(
        StudioScope scope,
        StudioCapability capability,
        CancellationToken cancellationToken = default) =>
        IsAuthorizedAsync(scope, capability.ToString(), cancellationToken);

    /// <summary>
    /// Both questions of a call that needs <paramref name="capability" /> - the scope policy's, then the write policy's with the capability named - and which policy refused:
    /// <see langword="null" /> when neither did. With no capability only the first is asked.
    /// </summary>
    /// <remarks>
    /// For a caller that audits the refusal: event 9203 names the policy that said no (<see cref="StudioActionLog.RecordScopeDenied(StudioScope, StudioPolicyKind?, string, string, StudioCapability?)" />), which one <see langword="bool" /> for two questions cannot say.
    /// </remarks>
    /// <param name="scope">The store, database and tenant being reached.</param>
    /// <param name="capability">The capability name for a mutating call or a read authorized like one, or <see langword="null" /> for a read.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    public async ValueTask<StudioPolicyKind?> RefusedByAsync(StudioScope scope, string? capability, CancellationToken cancellationToken = default)
    {
        if (!await IsAuthorizedAsync(scope, capability: null, cancellationToken).ConfigureAwait(false))
        {
            return StudioPolicyKind.Scope;
        }

        return capability is null || await IsAuthorizedAsync(scope, capability, cancellationToken).ConfigureAwait(false)
            ? null
            : StudioPolicyKind.Write;
    }

    /// <summary>
    /// The same question for a caller that already holds the principal.
    /// </summary>
    public ValueTask<bool> IsAuthorizedAsync(
        ClaimsPrincipal user,
        StudioScope scope,
        string? capability = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(scope);

        return AskOneScopeAsync(user, scope, capability, cancellationToken);
    }

    /// <summary>
    /// The one core of every single-scope question: a policy that cannot answer has allowed nothing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Anything the host supplies that throws while <em>one</em> scope is asked about - the authentication state provider, the authorization
    /// service, a handler - is answered <see langword="false" />, and written as event 9231 at the level <see cref="StudioLogThrottle" />
    /// chose (Warning once per window per policy and kind of failure - the store and database, which the visitor shaped, are not in the key -
    /// Debug after), with the exception attached and no tenant, user or capability in the line; the store and database it names go through
    /// <see cref="StudioLogValue" />. Nothing of the exception reaches a visitor: what they see is what a refused scope shows.
    /// </para>
    /// <para>
    /// <b>Whose cancellation it is.</b> When the caller's own token is cancelled the question is abandoned and the cancellation propagates, whatever was
    /// thrown - a handler's scoped service disposed at circuit teardown is not a policy failure: no 9231, no refusal. When the token is not cancelled,
    /// everything thrown is a refusal, a handler's own <see cref="TaskCanceledException" /> or timeout included (<see cref="StudioVisitor.IsOwnCancellation" />).
    /// </para>
    /// <para>
    /// <see cref="FilterAsync{T}" /> asks this too, once per entry, and drops the entry; <see cref="FilterOrThrowAsync{T}" />, which only the scope
    /// selector's tenant listing calls, does not come through here: a throw reaches its caller, which writes 9221 and lists nothing.
    /// </para>
    /// </remarks>
    /// <param name="user">The principal, or <see langword="null" /> to fetch it from the authentication state provider.</param>
    /// <param name="scope">The store, database and tenant being asked about.</param>
    /// <param name="capability">The capability name for a write, or <see langword="null" /> for a read.</param>
    /// <param name="cancellationToken">Cancels the evaluation.</param>
    private async ValueTask<bool> AskOneScopeAsync(
        ClaimsPrincipal? user,
        StudioScope scope,
        string? capability,
        CancellationToken cancellationToken)
    {
        string? policyName = PolicyFor(capability);
        if (string.IsNullOrWhiteSpace(policyName))
        {
            return true;
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            user ??= (await authenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(false)).User;

            return await AskAsync(user, scope, capability, policyName).ConfigureAwait(false);
        }
        catch (Exception exception) when (!StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            // The caller's token was cancelled and something else was thrown (a scoped service of the handler, disposed with the circuit): the
            // question was abandoned, not failed.
            cancellationToken.ThrowIfCancellationRequested();

            LogFailure(exception, scope, capability);

            return false;
        }
    }

    /// <summary>Writes event 9231 for <paramref name="exception" />: what could not be asked, at the level the throttle chose.</summary>
    private void LogFailure(Exception exception, StudioScope scope, string? capability)
    {
        // The policy that was asked, as PolicyFor chose it: the write policy for a capability when the host configured one, the source
        // policy otherwise.
        string which = capability is not null && !string.IsNullOrWhiteSpace(settings.WritePolicy) ? "write" : "source";

        // The scope is the one the visitor addressed, asked about before any registration is found: what they name is theirs to shape, so
        // neither the store nor the database is part of the throttle's key, or a visitor naming a new store each time would mint a Warning
        // each time. One Warning per window per policy and kind of failure, whatever scope was named; the line still names it, capped.
        LogLevel level = StudioLogThrottle.LevelOrWarning(
            throttle, "Store.ScopePolicy", which, null, StudioLogThrottle.KindOf(exception));

        string storeKey = StudioLogValue.Cap(scope.StoreKey) ?? string.Empty;
        string databaseId = StudioLogValue.Cap(scope.DatabaseId) ?? string.Empty;

        logger.ScopePolicyFailed(level, exception, which, storeKey, databaseId);
    }

    /// <summary>The raw question: the policy against the scope's resource. Throws whatever the host's service throws.</summary>
    private async ValueTask<bool> AskAsync(ClaimsPrincipal user, StudioScope scope, string? capability, string policyName)
    {
        AuthorizationResult result = await authorizationService
            .AuthorizeAsync(user, descriptor.CreateResource(scope, capability), policyName)
            .ConfigureAwait(false);

        return result.Succeeded;
    }

    /// <summary>
    /// The scopes of <paramref name="scopes" /> the visitor may see, in the order they arrived.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Listings are filtered rather than annotated, because an entry in a picker is one the visitor can
    /// select - and the count of tenants in a process is itself something a tenant should not learn.
    /// </para>
    /// <para>
    /// <b>The principal is fetched once for the whole sweep.</b>
    /// <see cref="AuthenticationStateProvider.GetAuthenticationStateAsync" /> is not free and is not
    /// promised to be cheap - a host's provider may rebuild the principal - so the per-entry overload
    /// that fetches it every time is the wrong one for a list. That is the reason this method exists
    /// beside <see cref="IsAuthorizedAsync(StudioScope, string?, CancellationToken)" /> rather than every
    /// caller writing its own loop, and the reason <paramref name="take" /> is here rather than a caller
    /// stopping the sweep itself.
    /// </para>
    /// </remarks>
    /// <typeparam name="T">Whatever is being filtered - a listing row, an audit entry.</typeparam>
    /// <param name="scopes">The candidates, in the order they should be returned.</param>
    /// <param name="scopeOf">The store, database and tenant one candidate is about.</param>
    /// <param name="take">
    /// Stop after this many are allowed, or <see langword="null" /> for all of them. A panel that draws
    /// fifteen rows out of a five-hundred-entry ring must not pay five hundred policy evaluations per
    /// refresh to find them: the entry after the last one drawn is the last one worth asking about.
    /// </param>
    /// <param name="cancellationToken">Checked between entries, so a page that went away stops asking.</param>
    /// <remarks>
    /// <b>An entry whose question throws is not allowed</b>, like a <see langword="false" />: it is dropped and the fault is written as event 9231 through
    /// the same throttle, and a handler's fault never reaches the caller (a page would otherwise put its words, naming a tenant, on screen). A principal
    /// that cannot be fetched allows no entry. A cancellation of the caller's token propagates, as in <see cref="IsAuthorizedAsync(StudioScope, string?, CancellationToken)" />.
    /// </remarks>
    public ValueTask<List<T>> FilterAsync<T>(
        IReadOnlyList<T> scopes,
        Func<T, StudioScope> scopeOf,
        int? take = null,
        CancellationToken cancellationToken = default) =>
        FilterCoreAsync(scopes, scopeOf, take, raising: false, cancellationToken);

    /// <summary>
    /// <see cref="FilterAsync{T}" />, except that a fault of the host's policy reaches the caller: all or nothing.
    /// </summary>
    /// <remarks>
    /// Only the scope selector's tenant listing (<c>StudioScopeCatalog</c>) calls it: a listing that could not be judged lists no tenant at all, and the
    /// catalog writes event 9221 for it. Every other listing drops the entry and goes on.
    /// </remarks>
    public ValueTask<List<T>> FilterOrThrowAsync<T>(
        IReadOnlyList<T> scopes,
        Func<T, StudioScope> scopeOf,
        int? take = null,
        CancellationToken cancellationToken = default) =>
        FilterCoreAsync(scopes, scopeOf, take, raising: true, cancellationToken);

    private async ValueTask<List<T>> FilterCoreAsync<T>(
        IReadOnlyList<T> scopes,
        Func<T, StudioScope> scopeOf,
        int? take,
        bool raising,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(scopeOf);

        var limit = take is { } wanted ? Math.Max(wanted, 0) : int.MaxValue;

        if (!IsEnabled)
        {
            // The fast path takes the bound too, or "ask nothing" and "ask as far as fifteen" would
            // disagree about how many rows a panel gets.
            return scopes.Count <= limit ? [.. scopes] : [.. scopes.Take(limit)];
        }

        ClaimsPrincipal user;

        try
        {
            user = (await authenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(false)).User;
        }
        catch (Exception exception) when (!raising && !StudioVisitor.IsOwnCancellation(exception, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Nobody to ask about: nothing is allowed.
            if (scopes.Count > 0)
            {
                LogFailure(exception, scopeOf(scopes[0]), capability: null);
            }

            return [];
        }

        string? policyName = PolicyFor(null);
        List<T> allowed = new(Math.Min(scopes.Count, limit));
        foreach (T candidate in scopes)
        {
            if (allowed.Count >= limit)
            {
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();

            // The raising variant asks the raw question: a handler that throws reaches the caller. The default asks the one-scope question,
            // which answers false for a fault and writes 9231.
            bool admitted = raising
                ? string.IsNullOrWhiteSpace(policyName) || await AskAsync(user, scopeOf(candidate), null, policyName).ConfigureAwait(false)
                : await AskOneScopeAsync(user, scopeOf(candidate), null, cancellationToken).ConfigureAwait(false);

            if (admitted)
            {
                allowed.Add(candidate);
            }
        }

        return allowed;
    }

    /// <summary>
    /// Who the circuit belongs to, <c>anonymous</c> when nothing has said, and <c>(unknown)</c> when the authentication state provider could not answer
    /// (it never throws: the name is asked for on the refusal path). Used by the audit log.
    /// </summary>
    public ValueTask<string> UserNameAsync() => StudioVisitor.NameOfAsync(authenticationStateProvider);

    /// <summary>Which policy answers for this call: the write policy for a capability, the store policy otherwise (<see cref="PolicyOf" />).</summary>
    internal string? PolicyFor(string? capability) => PolicyOf(settings, capability is null ? StudioPolicyKind.Scope : StudioPolicyKind.Write);

    /// <summary>
    /// The name of the policy that answers a question of this <paramref name="kind" />, as the host configured it: the store policy answers for a write too when the host configured only one. The
    /// question and the name an audited refusal gives both come from here, so they cannot differ.
    /// </summary>
    internal static string? PolicyOf(IDatabaseSettings settings, StudioPolicyKind kind) =>
        kind == StudioPolicyKind.Write && !string.IsNullOrWhiteSpace(settings.WritePolicy) ? settings.WritePolicy : settings.ScopePolicy;
}
