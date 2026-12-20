namespace DataStudio.Wolverine;

/// <summary>What an action was aimed at.</summary>
public enum WolverineAuditTarget
{
    /// <summary>One dead letter, by its id.</summary>
    One,

    /// <summary>The rows the visitor selected on a page of the list, by their ids.</summary>
    Selected,

    /// <summary>Every dead letter a filter matches, which the visitor confirmed by its count.</summary>
    Filter,
}
