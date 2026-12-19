using DataStudio.Wolverine.Services;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>What the store catalog reads of a host, written out in a test.</summary>
internal sealed class FakeStoreParts : IWolverineStoreParts
{
    /// <inheritdoc />
    public WolverineHostState State { get; init; } = WolverineHostState.Started;

    /// <inheritdoc />
    public IMessageStore? Main { get; init; }

    /// <inheritdoc />
    public IReadOnlyList<WolverineTenantedParts> MultiTenanted { get; init; } = [];

    /// <inheritdoc />
    public IReadOnlyList<IMessageStore> Ancillary { get; init; } = [];

    /// <inheritdoc />
    public IReadOnlyList<IMessageStore> Registered { get; init; } = [];
}

/// <summary>Parts of a host that is not running: every member but <c>State</c> throws, so a catalog that read one before the host started fails.</summary>
internal sealed class UnreadableStoreParts(WolverineHostState state) : IWolverineStoreParts
{
    /// <inheritdoc />
    public WolverineHostState State => state;

    /// <inheritdoc />
    public IMessageStore? Main => throw new InvalidOperationException("Main was read while the host is " + state);

    /// <inheritdoc />
    public IReadOnlyList<WolverineTenantedParts> MultiTenanted => throw new InvalidOperationException("MultiTenanted was read while the host is " + state);

    /// <inheritdoc />
    public IReadOnlyList<IMessageStore> Ancillary => throw new InvalidOperationException("Ancillary was read while the host is " + state);

    /// <inheritdoc />
    public IReadOnlyList<IMessageStore> Registered => throw new InvalidOperationException("Registered was read while the host is " + state);
}
