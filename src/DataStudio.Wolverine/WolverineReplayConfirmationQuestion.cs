using System.Security.Claims;

namespace DataStudio.Wolverine;

/// <summary>
/// The dead letter an <see cref="IWolverineReplayConfirmation" /> describes. Extend-only (hard rule 7): a sealed, non-positional record with <see langword="init" /> properties and no <see langword="required" /> member, so a property added
/// later breaks no host.
/// </summary>
public sealed record WolverineReplayConfirmationQuestion
{
    /// <summary>The dead letter's id.</summary>
    public Guid Id { get; init; }

    /// <summary>The message type's full name as Wolverine stored it.</summary>
    public string MessageType { get; init; } = string.Empty;

    /// <summary>The store's address, the dead letter's own tenant (<see langword="null" /> for none) and the capability, <c>ReplayDeadLetters</c>.</summary>
    public WolverineStoreResource Resource { get; init; } = new(string.Empty, null, null);

    /// <summary>The visitor, the same principal the store and write policies judged.</summary>
    public ClaimsPrincipal User { get; init; } = new(new ClaimsIdentity());
}
