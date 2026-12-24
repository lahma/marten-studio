namespace DataStudio.Sqlite.Tests.Sample;

/// <summary>
/// The SQLite sample host as this suite starts it (<see cref="SampleProcess" />): the zero-config <c>dotnet run</c>, which needs no Docker. It removes its throwaway folder in
/// <c>ProcessExit</c>, which a kill never runs, so a test ends it with <see cref="SampleProcess.StopAsync" />.
/// </summary>
internal static class SqliteSample
{
    /// <summary>The name of the xunit collection whose members never run in parallel with another test: stopping a host raises a console signal, which is process-wide.</summary>
    internal const string CollectionName = "SQLite sample host";

    private const string Project = "DataStudio.Sample.Sqlite";

    // Nothing configured unless the test says so.
    private static readonly SampleStart Start = new(Project) { Environment = new Dictionary<string, string?> { ["ConnectionStrings__Sqlite"] = null } };

    /// <summary>Starts the sample with the given extra environment and waits until it answers its landing page.</summary>
    /// <param name="environment">Environment variables to set on the child (a <see langword="null" /> value removes one).</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static Task<SampleProcess> StartAsync(IReadOnlyDictionary<string, string?>? environment = null, CancellationToken cancellationToken = default) =>
        SampleProcess.StartAsync(Start, environment, cancellationToken);

    /// <summary>
    /// The sample's static web assets manifest, beside its assembly: where Development serves the packages' assets from, ahead of the web root
    /// (ASP.NET Core's <c>StaticWebAssetsLoader</c>), unless <c>ASPNETCORE_STATICWEBASSETS</c> names another.
    /// </summary>
    internal static string StaticWebAssetsManifestPath() =>
        Path.Combine(Path.GetDirectoryName(SampleProcess.AssemblyPath(Project))!, Project + ".staticwebassets.runtime.json");
}
