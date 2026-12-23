using System.Security.Claims;

namespace DataStudio.Wolverine;

/// <summary>
/// One action of the Wolverine module as a host's <see cref="IWolverineAuditSink" /> receives it (AGENTS.md D57): who did what to which dead letters, and how it ended. It carries what log events 9700, 9701 and 9704 carry,
/// the message types and what the visitor confirmed, and never a body, a header or the exception message of a dead letter. Extend-only (hard rule 7): a sealed, non-positional record with <see langword="init" /> properties and no <see langword="required" /> member, so a host
/// can build one in its tests and a property added later breaks nothing. A sink is given its own copy of the record and of its lists.
/// </summary>
public sealed record WolverineAuditRecord
{
    /// <summary>What was done.</summary>
    public WolverineAuditAction Action { get; init; }

    /// <summary>The visitor, as the circuit's authentication state has them (an unauthenticated principal when it could not say).</summary>
    public ClaimsPrincipal User { get; init; } = new(new ClaimsIdentity());

    /// <summary>The message store's address, the tenant the action named (<see langword="null" /> for the whole store) and the capability the action used (<see langword="null" /> for <see cref="WolverineAuditAction.Open" />).</summary>
    public WolverineStoreResource Resource { get; init; } = new(string.Empty, null, null);

    /// <summary>One dead letter, or the rows selected.</summary>
    public WolverineAuditTarget Target { get; init; }

    /// <summary>The dead letter, or the rows the visitor selected (the ones a replay leaves out, because they are archived, among them).</summary>
    public IReadOnlyList<Guid> Ids { get; init; } = [];

    /// <summary>
    /// The distinct message types of <see cref="Ids" />, as Wolverine stored them, read before the action ran (a discard deletes the rows). Empty when they are not known: nothing was named, none of what was named exists, or the read failed,
    /// which never stops the action.
    /// </summary>
    public IReadOnlyList<string> MessageTypes { get; init; } = [];

    /// <summary>How many dead letters Wolverine affected, or <see langword="null" /> when it did not report (and for an action that was not run).</summary>
    public int? Affected { get; init; }

    /// <summary>How the action ended.</summary>
    public WolverineAuditOutcome Outcome { get; init; }

    /// <summary>
    /// Why the outcome is what it is, as a sentence for a person: for <see cref="WolverineAuditOutcome.Refused" /> the refusing gates' reasons, naming each message type; for <see cref="WolverineAuditOutcome.NotRun" />,
    /// <see cref="WolverineAuditOutcome.Failed" /> and <see cref="WolverineAuditOutcome.Unknown" /> what the log's kind says (the visitor left, archived rows were left out, nothing was named, none of the
    /// dead letters named exists, the kind of failure). <see langword="null" /> for <see cref="WolverineAuditOutcome.Succeeded" /> and for an opening. It is text to read, not a contract: its wording may change in any release, so a
    /// host keeps it beside the record and never matches on it.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    /// The lines of the application's <see cref="IWolverineReplayConfirmation" /> the visitor confirmed before a replay, as they were shown, one per line; <see langword="null" /> when none were confirmed.
    /// </summary>
    public string? Confirmation { get; init; }

    /// <summary>When the action ended.</summary>
    public DateTimeOffset At { get; init; }
}
