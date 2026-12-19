namespace DataStudio.Wolverine;

/// <summary>
/// What the Wolverine module may do beyond reading (AGENTS.md D57): the two writes it has, on dead letters. Every flag defaults to
/// <see langword="false" /> (D4), so a freshly mapped module is a read-only view of the message stores; both are turned off by the module's
/// <see cref="WolverineModuleOptions.ReadOnly" /> and by the shell's <c>DataStudioOptions.ReadOnly</c>.
/// </summary>
public sealed class WolverineCapabilities
{
    /// <summary>
    /// Mark dead letters as replayable, one, the selected ones or a filtered set, on one store. The studio sends nothing and runs no handler: Wolverine's own
    /// durability agent moves them back to the inbox.
    /// </summary>
    public bool ReplayDeadLetters { get; set; }

    /// <summary>Discard dead letters, one, the selected ones or a filtered set, on one store.</summary>
    public bool DiscardDeadLetters { get; set; }

    /// <summary>No capability: the message stores can be read and nothing is changed.</summary>
    public static WolverineCapabilities None() => new();

    /// <summary>Every capability on, including those a later version adds. Still subject to the module's <c>ReadOnly</c> and the shell's.</summary>
    public static WolverineCapabilities All() => new() { ReplayDeadLetters = true, DiscardDeadLetters = true };
}
