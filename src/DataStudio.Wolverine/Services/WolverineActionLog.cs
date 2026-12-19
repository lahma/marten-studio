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
        logger.CapabilityDenied(StudioVisitor.NameOf(authenticationStateProvider), action, target, store, denial.Capability.ToString(), denial.CapabilityOption);
    }

    /// <summary>
    /// Records a replay or a discard (9700, 9701): written when it ran, when it failed and when it was not run (the count had changed, or nothing was named). The ring's entry says the outcome in one sentence; the log's line has the
    /// store, the tenant, the scope, the filter in words, the count confirmed, the count affected and the outcome. Nothing of a body, a header or an exception message of a dead letter reaches either.
    /// </summary>
    /// <param name="capability">The write.</param>
    /// <param name="store">The store's address as the catalog lists it.</param>
    /// <param name="tenantId">The tenant the write named, or <see langword="null" />.</param>
    /// <param name="scope">What the write was aimed at: one, selected, or a filter.</param>
    /// <param name="target">The ring's target: an id, a count of selected rows or the filter in words.</param>
    /// <param name="filter">The filter in words, or the target for a smaller scope.</param>
    /// <param name="confirmed">The count the visitor confirmed, for a set.</param>
    /// <param name="affected">How many Wolverine affected, or <see langword="null" /> when it did not report.</param>
    /// <param name="outcome">What happened.</param>
    /// <param name="kind">The kind of failure or of refusal.</param>
    /// <param name="message">The ring's one sentence.</param>
    public void RecordWritten(WolverineCapability capability, string store, string? tenantId, string scope, string target, string filter, int? confirmed, int? affected, WolverineWriteOutcome outcome, string kind, string message)
    {
        string action = capability.ToString();

        Record(store, tenantId, action, target, outcome == WolverineWriteOutcome.Succeeded, message, capability);

        string user = StudioVisitor.NameOf(authenticationStateProvider);
        string count = outcome == WolverineWriteOutcome.NotRun ? WolverineText.NotReported : affected?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? WolverineText.NotReported;

        if (capability == WolverineCapability.ReplayDeadLetters)
        {
            logger.DeadLettersReplayed(user, store, tenantId, scope, filter, confirmed, count, outcome, kind);
        }
        else
        {
            logger.DeadLettersDiscarded(user, store, tenantId, scope, filter, confirmed, count, outcome, kind);
        }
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
        Record(store, tenantId, WolverineDeadLettersService.OpenAction, id, succeeded: true);
        logger.DeadLetterOpened(StudioVisitor.NameOf(authenticationStateProvider), id, store, tenantId);
    }

    /// <summary>The ring's bound for a target or a label: two hundred characters, then an ellipsis.</summary>
    /// <param name="text">The text.</param>
    internal static string Bounded(string text) => text.Length <= MaxTargetLength ? text : text[..MaxTargetLength] + "…";
}
