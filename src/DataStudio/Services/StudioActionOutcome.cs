namespace DataStudio.Services;

/// <summary>
/// How an audited action ended, as the Activity ring and the log tell it (AGENTS.md hard rule 5). Three, because "the guard said no" (the policy
/// worked: someone reached for more than they may) and "it ran and failed" (a fault) call for different reactions.
/// </summary>
internal enum StudioActionOutcome
{
    /// <summary>The operation ran and worked.</summary>
    Succeeded,

    /// <summary>The operation ran, or was attempted, and failed: the database or the store rejected it, it timed out, or it was cancelled.</summary>
    Failed,

    /// <summary>
    /// The studio's own guard said no before the operation ran: a capability that is off, a policy that refused, or a rule of the studio's own that
    /// refuses an input (the Marten where-clause guard). Nothing reached the database.
    /// </summary>
    Refused,
}
