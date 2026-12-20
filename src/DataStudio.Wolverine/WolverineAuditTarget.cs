namespace DataStudio.Wolverine;

/// <summary>What an action was aimed at. The values are fixed: a member may be added, none is renumbered.</summary>
public enum WolverineAuditTarget
{
    /// <summary>One dead letter, by its id.</summary>
    One = 0,

    /// <summary>The rows the visitor selected on a page of the list, by their ids.</summary>
    Selected = 1,

    /// <summary>Every dead letter a filter matches, which the visitor confirmed by its count.</summary>
    Filter = 2,
}
