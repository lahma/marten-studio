using DataStudio.Services;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Logging;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The module's own scope as the audit ring records it (D34, D57): the store and the tenant an action named. Read only by <see cref="WolverineAuditGate" />.
/// </summary>
/// <param name="Store">The store's address as the catalog lists it.</param>
/// <param name="TenantId">The tenant the action named, or <see langword="null" /> for the whole store.</param>
internal sealed record WolverineAuditScope(string Store, string? TenantId);

/// <summary>
/// What a Wolverine service calls when a visitor does, or is refused, something worth keeping: the process-wide Activity ring through the studio's <see cref="StudioActivity" />, under the module's own
/// scope. Written on failure as well as on success (AGENTS.md hard rule 5). The audit events that open a message or refuse one are written here as well, to the application's log (9703 and 9704): a value a visitor could
/// shape reaches it only through <see cref="WolverineLog" />'s wrappers, and nothing of a message's body or headers does.
/// </summary>
/// <param name="activity">The studio's way into the ring, which this writes through.</param>
/// <param name="authenticationStateProvider">Who is asking, for the log's own line (the ring's entry names its user itself).</param>
/// <param name="logger">Where events 9703 and 9704 go.</param>
internal sealed class WolverineActionLog(StudioActivity activity, AuthenticationStateProvider authenticationStateProvider, ILogger<WolverineActionLog> logger)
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
    public void RecordStoreDenied(string store, string? tenantId, string action, string target, WolverineCapability? capability = null)
    {
        Record(store, tenantId, action, target, succeeded: false, WolverineText.RefusedEntry, capability);
        logger.StoreDenied(StudioVisitor.NameOf(authenticationStateProvider), action, target, store, tenantId);
    }

    /// <summary>Records that one dead letter, its headers and its body, was shown (9704): the store, the tenant and the id, and nothing of the body or the headers.</summary>
    /// <param name="store">The store's address.</param>
    /// <param name="tenantId">The dead letter's own tenant, or <see langword="null" />.</param>
    /// <param name="id">The dead letter's id.</param>
    public void RecordDeadLetterOpened(string store, string? tenantId, string id)
    {
        Record(store, tenantId, "OpenDeadLetter", id, succeeded: true);
        logger.DeadLetterOpened(StudioVisitor.NameOf(authenticationStateProvider), id, store, tenantId);
    }

    /// <summary>The ring's bound for a target or a label: two hundred characters, then an ellipsis.</summary>
    /// <param name="text">The text.</param>
    internal static string Bounded(string text) => text.Length <= MaxTargetLength ? text : text[..MaxTargetLength] + "…";
}
