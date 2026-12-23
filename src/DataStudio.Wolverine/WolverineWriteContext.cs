using System.Security.Claims;

namespace DataStudio.Wolverine;

/// <summary>
/// The replay or discard an <see cref="IWolverineWriteHook" /> is called around. Extend-only (hard rule 7): a sealed, non-positional record with <see langword="init" /> properties and no <see langword="required" /> member, so a property added
/// later breaks no hook.
/// </summary>
public sealed record WolverineWriteContext
{
    /// <summary>What is about to be done: <see cref="WolverineAuditAction.Replay" /> or <see cref="WolverineAuditAction.Discard" />.</summary>
    public WolverineAuditAction Action { get; init; }

    /// <summary>The visitor, as the circuit's authentication state has them (an unauthenticated principal when it could not say).</summary>
    public ClaimsPrincipal User { get; init; } = new(new ClaimsIdentity());

    /// <summary>The message store's address, the tenant the action names (<see langword="null" /> for the whole store) and the capability it uses.</summary>
    public WolverineStoreResource Resource { get; init; } = new(string.Empty, null, null);

    /// <summary>One dead letter, or the rows selected.</summary>
    public WolverineAuditTarget Target { get; init; }

    /// <summary>The dead letters the statement names: the archived ones a replay leaves out are not among them, as they are in <see cref="WolverineAuditRecord.Ids" />.</summary>
    public IReadOnlyList<Guid> Ids { get; init; } = [];

    /// <summary>The distinct message types of <see cref="Ids" />, as Wolverine stored them; empty when they could not be read.</summary>
    public IReadOnlyList<string> MessageTypes { get; init; } = [];

    /// <summary>The lines the visitor confirmed before a replay, one per line, or <see langword="null" /> when none were asked for (<see cref="IWolverineReplayConfirmation" />).</summary>
    public string? Confirmation { get; init; }
}
