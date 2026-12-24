namespace DataStudio.Postgres.Integration.Tests.Browser;

/// <summary><c>samples/DataStudio.Sample.Postgres</c>, running as a child process (<see cref="SampleProcess" />).</summary>
/// <remarks>
/// A connection string is passed in through <c>ConnectionStrings__Postgres</c>, the shape a real deployment uses; without one the sample starts a throwaway Postgres of its own (D18),
/// and a fresh one - <see cref="PostgresFixture.ReuseEnvironmentVariable" /> is set to <c>false</c> for the child, so it can never attach to a container of this suite's.
/// </remarks>
internal sealed class SampleHost : SampleSiteBase, IAsyncDisposable
{
    private SampleHost(SampleProcess process)
        : base(process)
    {
    }

    /// <summary>Starts the sample and waits until it answers its landing page.</summary>
    /// <param name="connectionString">
    /// The admin database, or <see langword="null" /> for none - the zero-config <c>dotnet run</c>, in which the sample
    /// starts a fresh throwaway Postgres of its own (D18).
    /// </param>
    /// <param name="allowDataGeneration">
    /// Pass <c>--allow-data-generation</c>, without which the sample writes its demo data only to the throwaway Postgres it
    /// started itself, never to a configured one.
    /// </param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static async Task<SampleHost> StartAsync(string? connectionString, bool allowDataGeneration = false, CancellationToken cancellationToken = default)
    {
        SampleStart start = new("DataStudio.Sample.Postgres")
        {
            // A cold container, seeding included.
            StartTimeout = TimeSpan.FromMinutes(3),
            Arguments = allowDataGeneration ? ["--allow-data-generation"] : [],
            Environment = new Dictionary<string, string?>
            {
                // Never a reused container, whatever the shell exported: a zero-config start gets a fresh one of its own.
                [PostgresFixture.ReuseEnvironmentVariable] = "false",
                ["ConnectionStrings__Postgres"] = connectionString,
            },
        };

        return new SampleHost(await SampleProcess.StartAsync(start, cancellationToken: cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => Process.DisposeAsync();
}
