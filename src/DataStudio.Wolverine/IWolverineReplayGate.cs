namespace DataStudio.Wolverine;

/// <summary>
/// The host's own replay policy for the Wolverine module (AGENTS.md D57): a service the host registers in its own container
/// (<c>services.AddSingleton&lt;IWolverineReplayGate, MyReplayPolicy&gt;()</c>) and the module asks, once per distinct message type a replay would touch, before it marks anything replayable. Every registered gate must
/// allow every type, and one refusal refuses the whole replay. A gate that throws or runs out of <see cref="WolverineModuleOptions.QueryTimeout" /> refuses (event 9706). A gate never widens anything: with
/// <see cref="WolverineCapabilities.ReplayDeadLetters" /> off, or <see cref="WolverineModuleOptions.ReadOnly" />, nothing changes, and a discard is never asked of a gate. The page also asks the gates up front, for the message types
/// it shows, and draws Replay disabled, with the reason, for a type a gate refuses.
/// </summary>
public interface IWolverineReplayGate
{
    /// <summary>Whether a dead letter of <paramref name="messageType" /> may be replayed in <paramref name="store" />.</summary>
    /// <param name="messageType">The message type's full name as Wolverine stored it.</param>
    /// <param name="store">The store, the tenant the replay names (<see langword="null" /> for the whole store) and the capability, <c>ReplayDeadLetters</c>.</param>
    /// <param name="cancellationToken">Cancelled at <see cref="WolverineModuleOptions.QueryTimeout" />, or when the visitor leaves while only the page is asking.</param>
    ValueTask<WolverineReplayVerdict> CanReplayAsync(string messageType, WolverineStoreResource store, CancellationToken cancellationToken);
}
