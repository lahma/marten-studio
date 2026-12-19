using DataStudio.Services;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The module's own scope as the audit ring records it (D34, D57): the store and the tenant an action named. Read only by <see cref="WolverineAuditGate" />.
/// </summary>
/// <param name="Store">The store's address as the catalog lists it.</param>
/// <param name="TenantId">The tenant the action named, or <see langword="null" /> for the whole store.</param>
internal sealed record WolverineAuditScope(string Store, string? TenantId);

/// <summary>
/// What a Wolverine service calls when a visitor does, or is refused, something worth keeping: the process-wide Activity ring through the studio's <see cref="StudioActivity" />, under the module's own
/// scope. Written on failure as well as on success (AGENTS.md hard rule 5). No audit event is defined here: events 9700 to 9704 come with the steps that write or open a message, and log through their own wrappers.
/// </summary>
/// <param name="activity">The studio's way into the ring, which this writes through.</param>
internal sealed class WolverineActionLog(StudioActivity activity)
{
    /// <summary>The most characters of a target the ring keeps before an ellipsis, like the SQL console's.</summary>
    internal const int MaxTargetLength = 200;

    /// <summary>Records one action into the ring under the store's scope.</summary>
    /// <param name="store">The store's address as the catalog lists it.</param>
    /// <param name="tenantId">The tenant the action named, or <see langword="null" />.</param>
    /// <param name="action">What was done (<c>ReplayDeadLetters</c>).</param>
    /// <param name="target">What it was done to; bounded here.</param>
    /// <param name="succeeded">Whether it worked.</param>
    /// <param name="message">The outcome, or the reason it failed.</param>
    /// <param name="capability">The capability it required, when it required one.</param>
    public void Record(string store, string? tenantId, string action, string target, bool succeeded, string? message = null, WolverineCapability? capability = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        string label = Bounded(WolverineText.ScopeLabel(WolverineDisplay.StoreName(store), tenantId));
        activity.Record(
            new StudioAuditScope(WolverineText.Key, [label], label, new WolverineAuditScope(store, tenantId)),
            action,
            Bounded(target),
            succeeded,
            message,
            capability?.ToString());
    }

    /// <summary>Records a refusal by a capability that is off: the ring entry a person reads.</summary>
    /// <param name="store">The store's address.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    /// <param name="denial">The refusal.</param>
    /// <param name="action">The action tried.</param>
    /// <param name="target">What it was aimed at.</param>
    public void RecordCapabilityDenied(string store, string? tenantId, WolverineCapabilityDeniedException denial, string action, string target)
    {
        ArgumentNullException.ThrowIfNull(denial);

        Record(store, tenantId, action, target, succeeded: false, denial.Message, denial.Capability);
    }

    /// <summary>Records a refusal by the store or write policy: a ring entry that says nothing about why. It is shown on the Activity screen only to a visitor who may read the store (<see cref="WolverineAuditGate" />).</summary>
    /// <param name="store">The store's address.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    /// <param name="action">The action tried.</param>
    /// <param name="target">What it was aimed at.</param>
    /// <param name="capability">The capability tried, if any.</param>
    public void RecordStoreDenied(string store, string? tenantId, string action, string target, WolverineCapability? capability = null) =>
        Record(store, tenantId, action, target, succeeded: false, WolverineText.RefusedEntry, capability);

    /// <summary>The ring's bound for a target or a label: two hundred characters, then an ellipsis.</summary>
    /// <param name="text">The text.</param>
    internal static string Bounded(string text) => text.Length <= MaxTargetLength ? text : text[..MaxTargetLength] + "…";
}
