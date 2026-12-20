using System.Security.Claims;

namespace DataStudio.Wolverine;

/// <summary>
/// One action of the Wolverine module as a host's <see cref="IWolverineAuditSink" /> receives it (AGENTS.md D57): who did what to which dead letters, and how it ended. It carries what log events 9700, 9701 and 9704 carry,
/// and never a body, a header or the exception message of a dead letter.
/// </summary>
/// <param name="Action">What was done.</param>
/// <param name="User">The visitor, as the circuit's authentication state has them (an unauthenticated principal when it could not say).</param>
/// <param name="Store">The message store's address, the tenant the action named (<see langword="null" /> for the whole store) and the capability the action used (<see langword="null" /> for <see cref="WolverineAuditAction.Open" />).</param>
/// <param name="Target">One dead letter, the rows selected, or a filtered set.</param>
/// <param name="Ids">The dead letter, or the rows the visitor selected (the ones a replay leaves out, because they are archived, among them); empty for a filtered set.</param>
/// <param name="Filter">The filter in words, for a filtered set; <see langword="null" /> otherwise.</param>
/// <param name="Confirmed">The count the visitor confirmed, for a filtered set; <see langword="null" /> otherwise.</param>
/// <param name="Affected">How many dead letters Wolverine affected, or <see langword="null" /> when it did not report (and for an action that was not run).</param>
/// <param name="Outcome">How the action ended.</param>
/// <param name="RefusedBecause">The refusing gates' reasons, naming each message type, for <see cref="WolverineAuditOutcome.Refused" />; <see langword="null" /> otherwise.</param>
/// <param name="At">When the action ended.</param>
public sealed record WolverineAuditRecord(
    WolverineAuditAction Action,
    ClaimsPrincipal User,
    WolverineStoreResource Store,
    WolverineAuditTarget Target,
    IReadOnlyList<Guid> Ids,
    string? Filter,
    int? Confirmed,
    int? Affected,
    WolverineAuditOutcome Outcome,
    string? RefusedBecause,
    DateTimeOffset At);
