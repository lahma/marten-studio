using Testcontainers.PostgreSql;

namespace DataStudio.Sample.Wolverine;

/// <summary>
/// The throwaway PostgreSQL the sample starts when <c>ConnectionStrings:Postgres</c> names none (AGENTS.md D18): either a connection string was configured, or a container is started, or the host stops saying how to fix it.
/// It never falls back to <c>localhost</c>. The container is never reused: the banner promises it is deleted when the process stops, and what the sample shows is what its own traffic made in this run.
/// </summary>
internal static class EphemeralPostgres
{
    /// <summary>The label every container the sample starts carries.</summary>
    internal const string SampleLabel = "data-studio.sample";

    /// <summary>The connection string of the container this process started, or <see langword="null" /> when it started none.</summary>
    private static string? Started { get; set; }

    /// <summary>Starts a <c>postgres:17-alpine</c> container.</summary>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The connection string, and the container's <c>host:port</c> for the banner.</returns>
    /// <exception cref="InvalidOperationException">Docker is not available.</exception>
    public static async Task<(string ConnectionString, string HostAndPort)> StartAsync(CancellationToken cancellationToken = default)
    {
        // The image goes to the constructor: Testcontainers 4.15 has obsoleted the parameterless one.
        PostgreSqlContainer container = new PostgreSqlBuilder("postgres:17-alpine").WithLabel(SampleLabel, "wolverine").WithReuse(false).Build();

        try
        {
            await container.StartAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException(
                "Data Studio Wolverine sample: no ConnectionStrings:Postgres is configured and Docker is not available to start a throwaway PostgreSQL. "
                + "Start Docker, or set ConnectionStrings:Postgres to a database you own (the sample creates tables and sends messages there only with --allow-data-generation).",
                exception);
        }

        string connectionString = container.GetConnectionString();
        Started = connectionString;

        return (connectionString, $"{container.Hostname}:{container.GetMappedPublicPort(5432)}");
    }

    /// <summary>Whether <paramref name="connectionString" /> is the throwaway container this process started, as opposed to a database somebody configured.</summary>
    /// <param name="connectionString">The store's connection string.</param>
    public static bool IsThrowaway(string? connectionString) =>
        Started is { } started && string.Equals(started, connectionString, StringComparison.Ordinal);
}
