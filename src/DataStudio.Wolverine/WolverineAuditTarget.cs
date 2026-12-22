namespace DataStudio.Wolverine;

/// <summary>What an action was aimed at. The values are fixed: a member may be added, none is renumbered, and 2 (<c>Filter</c>, removed in 3.3.0) is never reused.</summary>
public enum WolverineAuditTarget
{
    /// <summary>One dead letter, by its id.</summary>
    One = 0,

    /// <summary>The rows the visitor selected on a page of the list, by their ids.</summary>
    Selected = 1,
}
