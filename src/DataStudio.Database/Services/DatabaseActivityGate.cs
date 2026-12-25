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
/// <param name="Authorized">The write policy's answer, or <see langword="null" /> when it was not asked.</param>
/// <param name="Refusal">Why not, when it would not.</param>
/// <param name="Denial">What to say of it.</param>
internal sealed record ActivityAccess(bool CapabilityEnabled, bool ReadOnly, bool? Authorized, DatabaseRefusal Refusal, string? Denial)
{
    /// <summary>Whether the read would be made.</summary>
    public bool IsOpen => Refusal == DatabaseRefusal.None && CapabilityEnabled && Authorized != false;
}

/// <summary>
/// The one gate of a read of other connections' activity (<c>ViewDatabaseActivity</c>), for every module's page that lists them: the capability, before anybody is
/// asked who is asking; then the scope policy (<see cref="WholeDatabaseGate" />); then the write policy, tenant-less too and of the database by its own names (D29).
/// Every refusal of <see cref="AdmitAsync" /> is audited, under <c>ViewDatabaseActivity</c>, so the Activity screen shows it only to a visitor who may make the same
/// read. A page that asks on every load and poll, where a refusal is nothing a person did, asks the same questions in the same order with <see cref="Closed" />,
/// <see cref="ResolveAsync" /> and <see cref="AccessAsync" />, or with <see cref="AccessToResolvedAsync" /> of a database it holds already, which audit nothing.
/// </summary>
/// <remarks>Stateless, and built by the service that holds these from the circuit: what a service records as its first read is its own.</remarks>
internal sealed class DatabaseActivityGate(
    IDatabaseSettings settings,
    StudioCapabilityGuard capabilities,
    StudioAuthorization authorization,
    StudioSourceResolver resolver,
    StudioActionLog audit)
{
    /// <summary>The database behind <paramref name="scope" /> for what needs the scope policy alone: nothing is audited.</summary>
    /// <param name="scope">The visitor's scope; its tenant is dropped.</param>
    /// <param name="denials">What a refusal says.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task<DatabaseGrant> ResolveAsync(StudioScope scope, ActivityDenials denials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(denials);

        return WholeDatabaseGate.ResolveAsync(resolver, authorization, scope, denials.ScopePolicy, cancellationToken);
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

    /// <summary>
    /// The page's question about a database its caller has resolved already, never audited: the capability, the scope policy, then the write policy. For a page that
    /// shows several databases of one resolution, because <see cref="ResolveAsync" /> would list the source's databases again for each of them.
    /// </summary>
    /// <param name="scope">The database, by the names the resolver gave it; its tenant is dropped.</param>
    /// <param name="denials">What a refusal says.</param>
    /// <param name="cancellationToken">Cancels the questions.</param>
    public async Task<ActivityAccess> AccessToResolvedAsync(StudioScope scope, ActivityDenials denials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(denials);

        if (Closed(denials) is { } closed)
        {
            return closed;
        }

        StudioScope whole = scope with { TenantId = null };

        return await authorization.IsAuthorizedAsync(whole, capability: null, cancellationToken).ConfigureAwait(false)
            ? await AccessAsync(whole, denials, cancellationToken).ConfigureAwait(false)
            : new ActivityAccess(true, false, null, DatabaseRefusal.StorePolicy, denials.ScopePolicy);
    }

    /// <summary>The read itself: every gate, each refusal audited under <paramref name="action" /> and <paramref name="target" />.</summary>
    /// <param name="scope">The visitor's scope; its tenant is dropped.</param>
    /// <param name="action">What the Activity screen calls the read.</param>
    /// <param name="target">What the Activity screen says was to be read.</param>
    /// <param name="denials">What a refusal says.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public async Task<DatabaseGrant> AdmitAsync(StudioScope scope, string action, string target, ActivityDenials denials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrEmpty(action);
        ArgumentException.ThrowIfNullOrEmpty(target);
        ArgumentNullException.ThrowIfNull(denials);

        // 1. The capability, before anybody is asked who is asking.
        try
        {
            capabilities.Require(StudioCapability.ViewDatabaseActivity);
        }
        catch (StudioCapabilityDeniedException denied)
        {
            audit.RecordCapabilityDenied(denied, action, target);

            StudioScope asked = scope with { TenantId = null };

            return denied.Reason == CapabilityDenialReason.ReadOnly
                ? new DatabaseGrant(null, asked, DatabaseRefusal.ReadOnly, denials.ReadOnly(settings.ReadOnlyOptionName))
                : new DatabaseGrant(null, asked, DatabaseRefusal.CapabilityOff, denials.CapabilityOff);
        }

        // 2. The scope policy, asked apart from the write policy so that the refusal names the one that said no.
        DatabaseGrant grant = await ResolveAsync(scope, denials, cancellationToken).ConfigureAwait(false);

        if (grant.Refusal == DatabaseRefusal.StorePolicy)
        {
            audit.RecordScopeDenied(grant.Scope, DatabaseAccess.StorePolicyName(settings), action, target, StudioCapability.ViewDatabaseActivity);
            return grant;
        }

        if (grant.Resolved is null)
        {
            audit.Record(action, target, StudioActionOutcome.Failed, grant.Reason!, StudioCapability.ViewDatabaseActivity, grant.Scope);
            return grant;
        }

        // 3. The write policy, with the capability named.
        if (!await authorization.IsAuthorizedAsync(grant.Scope, StudioCapability.ViewDatabaseActivity, cancellationToken).ConfigureAwait(false))
        {
            audit.RecordScopeDenied(grant.Scope, DatabaseAccess.WritePolicyName(settings), action, target, StudioCapability.ViewDatabaseActivity);
            return new DatabaseGrant(null, grant.Scope, DatabaseRefusal.WritePolicy, denials.WritePolicy);
        }

        return grant;
    }
}
