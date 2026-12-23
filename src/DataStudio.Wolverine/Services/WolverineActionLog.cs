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
/// <param name="sinks">The host's own audit sinks, told of every replay, discard and opening beside the ring and the log (#254).</param>
internal sealed class WolverineActionLog(StudioActivity activity, AuthenticationStateProvider authenticationStateProvider, ILogger<WolverineActionLog> logger, WolverineAuditSinks sinks)
{
    /// <summary>The most characters of a target the ring keeps before an ellipsis, like the SQL console's.</summary>
    internal const int MaxTargetLength = 200;

    /// <summary>Whether the host registered an audit sink: a write then reads the message types its record names (#316).</summary>
    public bool HasSinks => sinks.Any;

    /// <summary>Records one action into the ring under the store's scope.</summary>
    /// <param name="store">The store's address as the catalog lists it.</param>
    /// <param name="tenantId">The tenant the action named, or <see langword="null" />.</param>
    /// <param name="action">What was done (<c>ReplayDeadLetters</c>).</param>
    /// <param name="target">What it was done to; bounded here.</param>
    /// <param name="outcome">How it ended: it worked, it ran and failed, or the module's own guard refused it before it ran.</param>
    /// <param name="message">The outcome, or the reason it failed or was refused.</param>
    /// <param name="capability">The capability it required, when it required one.</param>
    public void Record(string store, string? tenantId, string action, string target, StudioActionOutcome outcome, string? message = null, WolverineCapability? capability = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        string label = Bounded(WolverineText.ScopeLabel(WolverineDisplay.StoreName(store), tenantId));
        activity.Record(
            new StudioAuditScope(WolverineText.Key, [label], label, new WolverineAuditScope(store, tenantId)),
            action,
            Bounded(target),
            outcome,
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

        Record(store, tenantId, action, target, StudioActionOutcome.Refused, denial.Message, denial.Capability);
        logger.CapabilityDenied(StudioVisitor.NameOf(authenticationStateProvider), action, target, store, denial.Capability.ToString(), denial.CapabilityOption);
    }

    /// <summary>
    /// Records a replay or a discard (9700, 9701): written when it ran, when it failed, when it was not run and when a replay gate refused it. The ring's entry says the outcome in one sentence; the log's line has the
    /// store, the tenant, the scope, the target, the count affected and the outcome; the message types and what the visitor confirmed go to the host's sinks alone. Nothing of a body, a header or an exception message of a dead letter reaches either. The host's audit sinks are
    /// told last, each on its own, and the answer says whether every one took the record.
    /// </summary>
    /// <param name="write">What the write was: the capability, the store, the tenant and what it was aimed at.</param>
    /// <param name="affected">How many Wolverine affected, or <see langword="null" /> when it did not report.</param>
    /// <param name="outcome">What happened.</param>
    /// <param name="kind">The kind of failure or of refusal.</param>
    /// <param name="message">The ring's one sentence.</param>
    /// <param name="refusedBecause">The gates' reasons, for a refusal; the host's sinks receive them (as the record's <c>Reason</c>) and nothing else does. For any other outcome but a success the sinks' <c>Reason</c> is <paramref name="message" />.</param>
    /// <returns><see langword="true" /> when every audit sink of the host took the record, or none is registered.</returns>
    public async Task<bool> RecordWrittenAsync(WolverineWriteAudit write, int? affected, WolverineWriteOutcome outcome, string kind, string message, string? refusedBecause = null)
    {
        ArgumentNullException.ThrowIfNull(write);

        string action = write.Capability.ToString();

        // The ring tells it as the host's audit sinks do: a replay gate's refusal is Refused, and so is a write the studio's own checks did not run (nothing
        // or too much was named, archived rows); a write that was tried and did not finish, or whose answer is unknown, is Failed, and so is one the visitor abandoned.
        StudioActionOutcome ring = outcome switch
        {
            WolverineWriteOutcome.Succeeded => StudioActionOutcome.Succeeded,
            WolverineWriteOutcome.Refused => StudioActionOutcome.Refused,
            WolverineWriteOutcome.NotRun when kind != "abandoned" => StudioActionOutcome.Refused,
            _ => StudioActionOutcome.Failed,
        };

        Record(write.Store, write.TenantId, action, write.Target, ring, message, write.Capability);

        string user = StudioVisitor.NameOf(authenticationStateProvider);
        string count = outcome == WolverineWriteOutcome.NotRun ? WolverineText.NotReported : affected?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? WolverineText.NotReported;

        if (write.Capability == WolverineCapability.ReplayDeadLetters)
        {
            logger.DeadLettersReplayed(user, write.Store, write.TenantId, write.ScopeName, write.Target, count, outcome, kind);
        }
        else
        {
            logger.DeadLettersDiscarded(user, write.Store, write.TenantId, write.ScopeName, write.Target, count, outcome, kind);
        }

        return await sinks.RecordAsync(new WolverineAuditRecord
        {
            Action = write.Action,
            Resource = write.Resource,
            Target = write.AuditTarget,
            Ids = write.Ids,
            MessageTypes = write.MessageTypes,
            Affected = affected,
            Outcome = outcome switch
            {
                WolverineWriteOutcome.Succeeded => WolverineAuditOutcome.Succeeded,
                WolverineWriteOutcome.Failed => WolverineAuditOutcome.Failed,
                WolverineWriteOutcome.NotRun => WolverineAuditOutcome.NotRun,
                WolverineWriteOutcome.Unknown => WolverineAuditOutcome.Unknown,
                _ => WolverineAuditOutcome.Refused,
            },
            Reason = outcome == WolverineWriteOutcome.Succeeded ? null : refusedBecause ?? message,
            Confirmation = write.Confirmation,
        }).ConfigureAwait(false);
    }

    /// <summary>Records a refusal by the store or write policy: a ring entry that says nothing about why. It is shown on the Activity screen only to a visitor who may read the store (<see cref="WolverineAuditGate" />).</summary>
    /// <param name="store">The store's address.</param>
    /// <param name="tenantId">The tenant, or <see langword="null" />.</param>
    /// <param name="action">The action tried.</param>
    /// <param name="target">What it was aimed at.</param>
    /// <param name="capability">The capability tried, if any.</param>
    public void RecordStoreDenied(string store, string? tenantId, string action, string target, WolverineCapability? capability = null)
    {
        Record(store, tenantId, action, target, StudioActionOutcome.Refused, WolverineText.RefusedEntry, capability);
        logger.StoreDenied(StudioVisitor.NameOf(authenticationStateProvider), action, target, store, tenantId);
    }

    /// <summary>Records that one dead letter, its headers and its body, was shown (9704): the store, the tenant and the id, and nothing of the body or the headers. The host's audit sinks are told as well; a sink that fails does not hide what was shown.</summary>
    /// <param name="store">The store's address.</param>
    /// <param name="tenantId">The dead letter's own tenant, or <see langword="null" />.</param>
    /// <param name="id">The dead letter's id.</param>
    /// <param name="messageType">Its message type as Wolverine stored it, which only the host's sinks are told.</param>
    /// <returns><see langword="true" /> when every audit sink of the host took the record, or none is registered.</returns>
    public async Task<bool> RecordDeadLetterOpenedAsync(string store, string? tenantId, Guid id, string messageType)
    {
        string target = id.ToString("D", System.Globalization.CultureInfo.InvariantCulture);

        Record(store, tenantId, WolverineDeadLettersService.OpenAction, target, StudioActionOutcome.Succeeded);
        logger.DeadLetterOpened(StudioVisitor.NameOf(authenticationStateProvider), target, store, tenantId);

        return await sinks.RecordAsync(new WolverineAuditRecord
        {
            Action = WolverineAuditAction.Open,
            Resource = new WolverineStoreResource(store, tenantId, null),
            Target = WolverineAuditTarget.One,
            Ids = [id],
            MessageTypes = [messageType],
            Outcome = WolverineAuditOutcome.Succeeded,
        }).ConfigureAwait(false);
    }

    /// <summary>The ring's bound for a target or a label: two hundred characters, then an ellipsis.</summary>
    /// <param name="text">The text.</param>
    internal static string Bounded(string text) => text.Length <= MaxTargetLength ? text : text[..MaxTargetLength] + "…";
}
