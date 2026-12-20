namespace DataStudio.Wolverine;

/// <summary>What a <see cref="WolverineAuditRecord" /> says was done. The values are fixed: a member may be added, none is renumbered.</summary>
public enum WolverineAuditAction
{
    /// <summary>Dead letters were marked for replay (<see cref="WolverineCapabilities.ReplayDeadLetters" />).</summary>
    Replay = 0,

    /// <summary>Dead letters were discarded (<see cref="WolverineCapabilities.DiscardDeadLetters" />).</summary>
    Discard = 1,

    /// <summary>One dead letter, its headers and body, was shown to the visitor.</summary>
    Open = 2,
}
