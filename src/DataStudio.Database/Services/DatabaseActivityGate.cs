using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Services;

namespace DataStudio.Database.Services;

/// <summary>
/// What a refusal of a read of other connections' activity says. Data and not a hook: every module words these itself (D49), and the flow that says them is one.
/// </summary>
/// <param name="CapabilityOff">When <c>ViewDatabaseActivity</c> is not set.</param>
/// <param name="ReadOnly">When a master switch is on; given the switch as a host spells it.</param>
/// <param name="ScopePolicy">When the scope policy refuses the source or database.</param>
/// <param name="WritePolicy">When the write policy refuses <c>ViewDatabaseActivity</c>.</param>
internal sealed record ActivityDenials(string CapabilityOff, Func<string, string> ReadOnly, string ScopePolicy, string WritePolicy);

/// <summary>Whether a read of activity would be made: the page's question, never audited.</summary>
/// <param name="CapabilityEnabled">Whether the capability is set and no master switch is on.</param>
/// <param name="ReadOnly">Whether a master switch is on.</param>
/// <param name="Authorized">The write policy's answer, or <see langword="null" /> when nobody was asked.</param>
/// <param name="Refusal">Why not, when it would not.</param>
/// <param name="Denial">What to say of it.</param>
internal sealed record ActivityAccess(bool CapabilityEnabled, bool ReadOnly, bool? Authorized, DatabaseRefusal Refusal, string? Denial)
{
    /// <summary>Whether the read would be made.</summary>
    public bool IsOpen => Refusal == DatabaseRefusal.None && CapabilityEnabled && Authorized != false;
}

/// <summary>What the gate answered a read: the database it resolved to, or why not.</summary>
/// <param name="Resolved">The database, when the visitor may have it.</param>
/// <param name="Scope">
/// What the answer is about, with no tenant: the database as a whole, by the names the resolver gave it - or, when the answer came before anything was resolved,
/// the visitor's own spelling.
/// </param>
/// <param name="Refusal">Why not, when the visitor may not.</param>
/// <param name="Reason">What to say of it.</param>
internal sealed record ActivityGrant(ResolvedSource? Resolved, StudioScope Scope, DatabaseRefusal Refusal, string? Reason);

/// <summary>
/// The one gate of a read of other connections' activity (<c>ViewDatabaseActivity</c>), for every module's page that lists them: the capability, before anybody is
/// asked who is asking; then the source, resolved with no tenant (the scope policy, asked by the resolver before anything is looked up); then the scope policy and
/// the write policy, one at a time and both tenant-less, of the database by its own names (D29). Every refusal of <see cref="AdmitAsync" /> is audited, under
/// <c>ViewDatabaseActivity</c>, so the Activity screen shows it only to a visitor who may make the same read. A page that asks on every load and poll, where a
/// refusal is nothing a person did, asks the same questions in the same order with <see cref="Closed" />, <see cref="ResolveAsync" /> and
/// <see cref="AccessAsync" />, which audit nothing.
/// </summary>
/// <remarks>Stateless, and built by the service that holds these from the circuit: what a service records as its first read is its own.</remarks>
internal sealed class DatabaseActivityGate(
    IDatabaseSettings settings,
    StudioCapabilityGuard capabilities,
    StudioAuthorization authorization,
    StudioSourceResolver resolver,
    StudioActionLog audit)
{
    /// <summary>The database a resolved scope names, as a whole: the source's registered key, the database's own identity, and no tenant.</summary>
    /// <param name="resolved">What the resolver found.</param>
    public static StudioScope WholeDatabase(ResolvedSource resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        return new StudioScope(resolved.Source.Key, resolved.Target.Identity, null);
    }

    /// <summary>
    /// The scope policy for the resolved source and database. The resolver has asked it already when the visitor spelt both that way, so it is asked again only
    /// when either spelling was another: an empty database, or another case.
    /// </summary>
    /// <param name="authorization">The circuit's authorization.</param>
    /// <param name="asked">The scope as the visitor spelt it.</param>
    /// <param name="whole">The scope by the resolver's names.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    public static async ValueTask<bool> ScopePolicyPassesAsync(StudioAuthorization authorization, StudioScope asked, StudioScope whole, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(whole);

        return (string.Equals(asked.StoreKey, whole.StoreKey, StringComparison.Ordinal)
                && string.Equals(asked.DatabaseId, whole.DatabaseId, StringComparison.Ordinal))
            || await authorization.IsAuthorizedAsync(whole, capability: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The database behind <paramref name="scope" /> for what needs the scope policy alone: nothing is audited.</summary>
    /// <param name="scope">The visitor's scope; its tenant is dropped.</param>
    /// <param name="denials">What a refusal says.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public async Task<ActivityGrant> ResolveAsync(StudioScope scope, ActivityDenials denials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(denials);

        StudioScope asked = scope with { TenantId = null };
        ResolvedSource resolved;

        try
        {
            resolved = await resolver.ResolveAsync(asked, null, cancellationToken).ConfigureAwait(false);
        }
        catch (StudioNotAuthorizedException)
        {
            return Refused(asked, DatabaseRefusal.StorePolicy, denials.ScopePolicy);
        }
        catch (Exception exception) when (exception is KeyNotFoundException or StudioStoreUnavailableException)
        {
            return Refused(asked, DatabaseRefusal.Unavailable, exception.Message);
        }

        StudioScope whole = WholeDatabase(resolved);

        return await ScopePolicyPassesAsync(authorization, asked, whole, cancellationToken).ConfigureAwait(false)
            ? new ActivityGrant(resolved, whole, DatabaseRefusal.None, null)
            : Refused(whole, DatabaseRefusal.StorePolicy, denials.ScopePolicy);
    }

    /// <summary>
    /// What the page's question is answered while the capability is off, without resolving anything or asking anybody, or <see langword="null" /> while it is on:
    /// what a page that reads nothing without the capability asks first. Never audited.
    /// </summary>
    /// <param name="denials">What a refusal says.</param>
    public ActivityAccess? Closed(ActivityDenials denials)
    {
        ArgumentNullException.ThrowIfNull(denials);

        if (capabilities.IsEnabled(StudioCapability.ViewDatabaseActivity))
        {
            return null;
        }

        return capabilities.ReadOnly
            ? new ActivityAccess(false, true, null, DatabaseRefusal.ReadOnly, denials.ReadOnly(settings.ReadOnlyOptionName))
            : new ActivityAccess(false, false, null, DatabaseRefusal.CapabilityOff, denials.CapabilityOff);
    }

    /// <summary>
    /// The page's question, never audited: whether <see cref="AdmitAsync" /> would admit the read. Asked the way it asks, so a section the page draws open is one
    /// the service then serves. The scope policy has passed by the time this is asked.
    /// </summary>
    /// <param name="whole">The database as a whole.</param>
    /// <param name="denials">What a refusal says.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    public async Task<ActivityAccess> AccessAsync(StudioScope whole, ActivityDenials denials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(whole);
        ArgumentNullException.ThrowIfNull(denials);

        // Nobody is asked about a capability the process does not have.
        if (Closed(denials) is { } closed)
        {
            return closed;
        }

        return await authorization.IsAuthorizedAsync(whole, StudioCapability.ViewDatabaseActivity, cancellationToken).ConfigureAwait(false)
            ? new ActivityAccess(true, false, true, DatabaseRefusal.None, null)
            : new ActivityAccess(true, false, false, DatabaseRefusal.WritePolicy, denials.WritePolicy);
    }

    /// <summary>The read itself: every gate, each refusal audited under <paramref name="action" /> and <paramref name="target" />.</summary>
    /// <param name="scope">The visitor's scope; its tenant is dropped.</param>
    /// <param name="action">What the Activity screen calls the read.</param>
    /// <param name="target">What the Activity screen says was to be read.</param>
    /// <param name="denials">What a refusal says.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public async Task<ActivityGrant> AdmitAsync(StudioScope scope, string action, string target, ActivityDenials denials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrEmpty(action);
        ArgumentException.ThrowIfNullOrEmpty(target);
        ArgumentNullException.ThrowIfNull(denials);

        StudioScope asked = scope with { TenantId = null };

        // 1. The capability, before anybody is asked who is asking.
        try
        {
            capabilities.Require(StudioCapability.ViewDatabaseActivity);
        }
        catch (StudioCapabilityDeniedException denied)
        {
            audit.RecordCapabilityDenied(denied, action, target);

            return denied.Reason == CapabilityDenialReason.ReadOnly
                ? Refused(asked, DatabaseRefusal.ReadOnly, denials.ReadOnly(settings.ReadOnlyOptionName))
                : Refused(asked, DatabaseRefusal.CapabilityOff, denials.CapabilityOff);
        }

        // 2. The scope, resolved with no tenant: the scope policy, which the resolver asks before it looks anything up - with the visitor's spelling of the
        //    database, because nothing has been resolved to ask about yet.
        ResolvedSource resolved;

        try
        {
            resolved = await resolver.ResolveAsync(asked, null, cancellationToken).ConfigureAwait(false);
        }
        catch (StudioNotAuthorizedException)
        {
            audit.RecordScopeDenied(asked, DatabaseAccess.StorePolicyName(settings), action, target, StudioCapability.ViewDatabaseActivity);
            return Refused(asked, DatabaseRefusal.StorePolicy, denials.ScopePolicy);
        }
        catch (Exception exception) when (exception is KeyNotFoundException or StudioStoreUnavailableException)
        {
            audit.Record(action, target, StudioActionOutcome.Failed, exception.Message, StudioCapability.ViewDatabaseActivity, asked);
            return Refused(asked, DatabaseRefusal.Unavailable, exception.Message);
        }

        // 3. The two policies, of the source and database it resolved to, by their own names (D29), one at a time so the refusal names the one that said no.
        StudioScope whole = WholeDatabase(resolved);

        if (!await ScopePolicyPassesAsync(authorization, asked, whole, cancellationToken).ConfigureAwait(false))
        {
            audit.RecordScopeDenied(whole, DatabaseAccess.StorePolicyName(settings), action, target, StudioCapability.ViewDatabaseActivity);
            return Refused(whole, DatabaseRefusal.StorePolicy, denials.ScopePolicy);
        }

        if (!await authorization.IsAuthorizedAsync(whole, StudioCapability.ViewDatabaseActivity, cancellationToken).ConfigureAwait(false))
        {
            audit.RecordScopeDenied(whole, DatabaseAccess.WritePolicyName(settings), action, target, StudioCapability.ViewDatabaseActivity);
            return Refused(whole, DatabaseRefusal.WritePolicy, denials.WritePolicy);
        }

        return new ActivityGrant(resolved, whole, DatabaseRefusal.None, null);
    }

    private static ActivityGrant Refused(StudioScope about, DatabaseRefusal refusal, string reason) => new(null, about, refusal, reason);
}
