using DataStudio.Wolverine.Integration.Tests;

namespace DataStudio.Tests.Browser;

public static partial class BrowserAvailability
{
    /// <summary>This suite, as the shared gate asks about it.</summary>
    private static BrowserSuiteDescription Suite { get; } = new("Wolverine", "DataStudio.Wolverine.Integration.Tests")
    {
        Docker = new DockerGate(static () => DockerAvailability.IsAvailable, DockerAvailability.ThrowIfMissingOnContinuousIntegration),
    };
}
