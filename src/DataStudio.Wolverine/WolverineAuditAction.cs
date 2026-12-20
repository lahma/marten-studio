namespace DataStudio.Wolverine;

/// <summary>What a <see cref="WolverineAuditRecord" /> says was done.</summary>
public enum WolverineAuditAction
{
    /// <summary>Dead letters were marked for replay (<see cref="WolverineCapabilities.ReplayDeadLetters" />).</summary>
    Replay,

    /// <summary>Dead letters were discarded (<see cref="WolverineCapabilities.DiscardDeadLetters" />).</summary>
    Discard,

    /// <summary>One dead letter, its headers and body, was shown to the visitor.</summary>
    Open,
}
