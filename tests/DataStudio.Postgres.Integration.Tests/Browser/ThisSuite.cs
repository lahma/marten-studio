using DataStudio.Postgres.Integration.Tests;

namespace DataStudio.Tests.Browser;

public static partial class BrowserAvailability
{
    /// <summary>This suite, as the shared gate asks about it.</summary>
    private static BrowserSuiteDescription Suite { get; } = new("Postgres", "DataStudio.Postgres.Integration.Tests")
    {
        Docker = new DockerGate(static () => DockerAvailability.IsAvailable, DockerAvailability.ThrowIfMissingOnContinuousIntegration),
    };
}
