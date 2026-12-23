namespace DataStudio.Wolverine;

/// <summary>What Wolverine's statement did, as an <see cref="IWolverineWriteHook" /> is told by <c>next</c>. Extend-only (hard rule 7).</summary>
public sealed record WolverineWriteReceipt
{
    /// <summary>How many dead letters Wolverine affected, or <see langword="null" /> when the store does not report it.</summary>
    public int? Affected { get; init; }
}
