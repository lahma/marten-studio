namespace DataStudio.Firebird.Integration.Tests.Browser;

/// <summary>
/// The Firebird sample host as this suite starts it (<see cref="SampleProcess" />): the zero-config <c>dotnet run</c>, on the image <c>DATASTUDIO_FIREBIRD_IMAGE</c> names, which
/// needs Docker for the throwaway server the sample starts. It removes its container once the host has stopped, which a kill never reaches, so a test ends it with
/// <see cref="SampleProcess.StopAsync" />.
/// </summary>
internal static class FirebirdSample
{
    /// <summary>The name of the xunit collection whose members never run in parallel with another test: stopping a host raises a console signal, which is process-wide.</summary>
    internal const string CollectionName = "Firebird sample host";

    // Nothing configured unless the test says so. No traffic, so that what the databases hold after a walk is what they held before it, and a smaller largest table, which no page here
    // needs more of. The first start of an image pulls it and then seeds the demo database, and stopping removes the container.
    private static readonly SampleStart Start = new("DataStudio.Sample.Firebird")
    {
        StartTimeout = TimeSpan.FromMinutes(5),
        StopTimeout = TimeSpan.FromSeconds(60),
        Environment = new Dictionary<string, string?> { ["SAMPLE_FIREBIRD"] = null, ["Sample__Traffic"] = "false", ["Sample__Rows"] = "5000" },
    };

    /// <summary>Starts the sample with the given extra environment and waits until it answers its landing page.</summary>
    /// <param name="environment">Environment variables to set on the child (a <see langword="null" /> value removes one).</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static Task<SampleProcess> StartAsync(IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default) =>
        SampleProcess.StartAsync(Start, environment, cancellationToken);

    extension(SampleProcess process)
    {
        /// <summary>The container the sample says it started, or <see langword="null" /> when it has not said.</summary>
        public string? ContainerId => process.Said(@"^\s+Container:\s+(?<value>\S+)\s*$");

        /// <summary>The throwaway server's address, <c>host:port</c>, as the sample says it.</summary>
        public string? ServerAddress => process.Said(@"^\s+Server:\s+(?<value>\S+)\s*$");
    }
}
