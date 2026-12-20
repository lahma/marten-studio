using System.Security.Claims;

namespace DataStudio.Wolverine;

/// <summary>
/// What an <see cref="IWolverineReplayGate" /> is asked: one message type a replay would touch, in which store, by whom. Extend-only (hard rule 7): a sealed, non-positional record with <see langword="init" /> properties and
/// no <see langword="required" /> member, so a property added later breaks no gate.
/// </summary>
public sealed record WolverineReplayQuestion
{
    /// <summary>
    /// The message type's full name as Wolverine stored it; for a replay of a filtered set that names a type, the filter's text as the address wrote it (Wolverine compares it exactly). Never <see langword="null" />, and never a
    /// type the module did not read from a dead letter or from the visitor's own filter.
    /// </summary>
    public string MessageType { get; init; } = string.Empty;

    /// <summary>The store's address, the tenant the replay names (<see langword="null" /> for the whole store) and the capability, <c>ReplayDeadLetters</c>.</summary>
    public WolverineStoreResource Resource { get; init; } = new(string.Empty, null, null);

    /// <summary>The visitor, the same principal the store and write policies judged, so that a replay policy that depends on who asks needs no scoped service of its own.</summary>
    public ClaimsPrincipal User { get; init; } = new(new ClaimsIdentity());
}
