namespace DataStudio.Wolverine;

/// <summary>A page of the Wolverine module a host can link to (<see cref="WolverinePageExtensions.GetStudioPath" />). May gain members.</summary>
public enum WolverinePage
{
    /// <summary>Message stores, the module's home.</summary>
    MessageStores = 0,

    /// <summary>The Dead letter queue.</summary>
    DeadLetters = 1,

    /// <summary>Stuck messages.</summary>
    StuckMessages = 2,

    /// <summary>Scheduled messages.</summary>
    ScheduledMessages = 3,

    /// <summary>Message handlers.</summary>
    MessageHandlers = 4,
}
