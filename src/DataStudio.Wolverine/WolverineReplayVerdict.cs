namespace DataStudio.Wolverine;

/// <summary>What an <see cref="IWolverineReplayGate" /> answered for one message type.</summary>
/// <param name="Allowed">Whether the type may be replayed.</param>
/// <param name="Reason">Why not, for a refusal: the page shows it to the visitor and the audit record carries it.</param>
public sealed record WolverineReplayVerdict(bool Allowed, string? Reason)
{
    /// <summary>The type may be replayed.</summary>
    public static WolverineReplayVerdict Allow() => new(true, null);

    /// <summary>The type may not be replayed.</summary>
    /// <param name="reason">Why; required, because the visitor is shown it.</param>
    public static WolverineReplayVerdict Refuse(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return new WolverineReplayVerdict(false, reason);
    }
}
