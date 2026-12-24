namespace DataStudio.Fisher.Tests.Sample;

/// <summary>
/// The Fisher sample host as this suite starts it (<see cref="SampleProcess" />): the zero-config <c>dotnet run</c>, which needs no Docker. It removes its throwaway folder in
/// <c>ProcessExit</c>, which a kill never runs, so a test ends it with <see cref="SampleProcess.StopAsync" />.
/// </summary>
internal static class FisherSample
{
    /// <summary>The name of the xunit collection whose members never run in parallel with another test: stopping a host raises a console signal, which is process-wide.</summary>
    internal const string CollectionName = "Fisher sample host";

    // Nothing configured unless the test says so.
    private static readonly SampleStart Start = new("DataStudio.Sample.Fisher") { Environment = new Dictionary<string, string?> { ["FisherSample__Folder"] = null } };

    /// <summary>Starts the sample with the given extra environment and waits until it answers its landing page.</summary>
    /// <param name="environment">Environment variables to set on the child (a <see langword="null" /> value removes one).</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static Task<SampleProcess> StartAsync(IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default) =>
        SampleProcess.StartAsync(Start, environment, cancellationToken);

    /// <summary>Starts the sample with the given extra environment and waits for it to exit by itself, as a host that fails to start does: its exit code and what it wrote.</summary>
    /// <param name="environment">Environment variables to set on the child.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static Task<(int ExitCode, string Log)> RunToExitAsync(IReadOnlyDictionary<string, string?> environment, CancellationToken cancellationToken = default) =>
        SampleProcess.RunToExitAsync(Start, environment, cancellationToken);
}
