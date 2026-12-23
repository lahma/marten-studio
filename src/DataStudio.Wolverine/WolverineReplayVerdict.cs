namespace DataStudio.Wolverine;

/// <summary>What an <see cref="IWolverineReplayGate" /> answered for one message type at one endpoint.</summary>
/// <param name="Allowed">Whether it may be replayed.</param>
/// <param name="Reason">Why not, for a refusal, or what has to be checked, for a confirmation: the page shows it to the visitor, and the audit record of a replay that was refused carries it.</param>
public sealed record WolverineReplayVerdict(bool Allowed, string? Reason)
{
    /// <summary>
    /// Whether the visitor must confirm what the application's <see cref="IWolverineReplayConfirmation" /> shows before the replay runs. It is read of an allowed verdict only: a refusal is a refusal.
    /// </summary>
    public bool NeedsConfirmation { get; init; }

    /// <summary>The type may be replayed.</summary>
    public static WolverineReplayVerdict Allow() => new(true, null);

    /// <summary>The type may not be replayed.</summary>
    /// <param name="reason">Why; required, because the visitor is shown it.</param>
    public static WolverineReplayVerdict Refuse(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return new WolverineReplayVerdict(false, reason);
    }

    /// <summary>
    /// The type may be replayed one dead letter at a time, from that dead letter's page, once the visitor has confirmed what the application's <see cref="IWolverineReplayConfirmation" /> shows. Cheap to answer, as every verdict must be (the
    /// pages ask up front): the facts to confirm are asked for only when the visitor presses Replay.
    /// </summary>
    /// <param name="reason">What has to be checked first; required, because the visitor is shown it.</param>
    public static WolverineReplayVerdict Confirm(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return new WolverineReplayVerdict(true, reason) { NeedsConfirmation = true };
    }
}
