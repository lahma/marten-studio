namespace DataStudio.Wolverine;

/// <summary>
/// The host's own replay policy for the Wolverine module (AGENTS.md D57): a service the host registers in its own container
/// (<c>services.AddSingleton&lt;IWolverineReplayGate, MyReplayPolicy&gt;()</c>) and the module asks, once per distinct message type a replay would touch, before it marks anything replayable. Every registered gate must
/// allow every type, and one refusal refuses the whole replay. A gate that throws, returns nothing or runs out of the question's time budget refuses (event 9706). For a filtered set the types are asked before the set is counted
/// again, so a set that grew while the gates were asked is refused as changed. A gate never widens anything: with <see cref="WolverineCapabilities.ReplayDeadLetters" /> off, or <see cref="WolverineModuleOptions.ReadOnly" />,
/// nothing changes, and a discard is never asked of a gate. The page also asks the gates up front, for the message types it shows, and draws Replay disabled, with the reason, for a type a gate refuses.
/// </summary>
public interface IWolverineReplayGate
{
    /// <summary>Whether a dead letter of the question's message type may be replayed in its store, by its visitor.</summary>
    /// <param name="question">The message type, the store, the tenant and capability, and the visitor.</param>
    /// <param name="cancellationToken">
    /// Cancelled when the time budget of the whole question is spent (<see cref="WolverineModuleOptions.QueryTimeout" />, shared by every gate and type asked in one call), and when the visitor leaves (a page left, a closed tab)
    /// before the replay has started.
    /// </param>
    ValueTask<WolverineReplayVerdict> CanReplayAsync(WolverineReplayQuestion question, CancellationToken cancellationToken);
}
