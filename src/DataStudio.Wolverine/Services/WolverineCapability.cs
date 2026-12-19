namespace DataStudio.Wolverine.Services;

/// <summary>The two writes the Wolverine module may do (D57), named as <see cref="WolverineStoreResource.Capability" /> and the audit scope spell them.</summary>
internal enum WolverineCapability
{
    /// <summary>Mark dead letters as replayable.</summary>
    ReplayDeadLetters,

    /// <summary>Discard dead letters.</summary>
    DiscardDeadLetters,
}
