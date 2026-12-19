using DataStudio.Wolverine.Services;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>A clock that stands still at the time a test names.</summary>
/// <param name="now">The time it says.</param>
internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>The durability settings a test names, in place of the runtime's.</summary>
/// <param name="settings">What the reading says.</param>
internal sealed class FakeDurability(WolverineDurabilitySettings settings) : IWolverineDurabilityParts
{
    /// <inheritdoc />
    public bool RunsDurabilityAgent => settings.RunsAgent;

    /// <inheritdoc />
    public WolverineDurabilitySettings Settings => settings;
}
