namespace DataStudio.Wolverine;

/// <summary>How an action ended. The values are fixed: a member may be added, none is renumbered.</summary>
public enum WolverineAuditOutcome
{
    /// <summary>Wolverine ran it (an opening is always this).</summary>
    Succeeded = 0,

    /// <summary>It was tried and did not finish, the store could not be read first, or the application's <see cref="IWolverineWriteHook" /> failed before it. Nothing was written.</summary>
    Failed = 1,

    /// <summary>Nothing was written: nothing was named or none of what was named exists, the visitor left before the operation started, or the application's <see cref="IWolverineWriteHook" /> did not run it.</summary>
    NotRun = 2,

    /// <summary>The operation was sent and did not answer in time, the store could not be reached while it ran, or the application's <see cref="IWolverineWriteHook" /> failed after it: it may have run.</summary>
    Unknown = 3,

    /// <summary>A <see cref="IWolverineReplayGate" /> refused the replay, or asked for a confirmation the visitor had not given, so nothing was marked. <see cref="WolverineAuditRecord.Reason" /> says why.</summary>
    Refused = 4,
}
