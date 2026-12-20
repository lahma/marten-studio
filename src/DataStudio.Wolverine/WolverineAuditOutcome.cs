namespace DataStudio.Wolverine;

/// <summary>How an action ended. The values are fixed: a member may be added, none is renumbered.</summary>
public enum WolverineAuditOutcome
{
    /// <summary>Wolverine ran it (an opening is always this).</summary>
    Succeeded = 0,

    /// <summary>It was tried and did not finish, or the store could not be read first. Nothing was written.</summary>
    Failed = 1,

    /// <summary>Nothing was written: the count had changed, nothing was named or none of what was named exists, or the visitor left before the operation started.</summary>
    NotRun = 2,

    /// <summary>The operation was sent and did not answer in time, or the store could not be reached while it ran: it may have run.</summary>
    Unknown = 3,

    /// <summary>A <see cref="IWolverineReplayGate" /> refused the replay, so nothing was marked. <see cref="WolverineAuditRecord.Reason" /> says why.</summary>
    Refused = 4,
}
