using Npgsql;

using Testcontainers.PostgreSql;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>
/// The one PostgreSQL this suite runs against, started once for the whole assembly, with a container reuse identity of its own: Testcontainers decides which running container a reusing run attaches to by a
/// hash of the container's configuration, and <see cref="ReuseLabel" /> puts this suite's name into it, so it never shares a reused container with another live suite. <c>MARTENSTUDIO_PG_REUSE=false</c> turns
/// reuse off for one run (and a run that might overlap another must), never on CI. Isolation is per database: each test class creates databases of its own, dropped before they are created.
/// </summary>
public sealed class WolverineFixture : IAsyncLifetime
{
    /// <summary>The variable that turns container reuse off for one run; the same name every container here reads.</summary>
    public const string ReuseEnvironmentVariable = "MARTENSTUDIO_PG_REUSE";

    /// <summary>The image, the one every other live suite here runs against.</summary>
    public const string Image = "postgres:17-alpine";

    /// <summary>The label that gives this suite's container a reuse identity of its own: its key.</summary>
    public const string ReuseLabel = "marten-studio.tests";

    /// <summary>The label's value: this suite's name.</summary>
    public const string ReuseLabelValue = "DataStudio.Wolverine.Integration.Tests";

    private PostgreSqlContainer? container;
    private bool started;

    /// <summary>Whether this run shares a container with the ones around it: never on CI, and not when <see cref="ReuseEnvironmentVariable" /> is <c>false</c> or <c>0</c>.</summary>
    public static bool ShouldReuse =>
        !DockerAvailability.OnContinuousIntegration && !IsOff(Environment.GetEnvironmentVariable(ReuseEnvironmentVariable));

    private static bool IsOff(string? value) =>
        string.Equals(value?.Trim(), "false", StringComparison.OrdinalIgnoreCase) || string.Equals(value?.Trim(), "0", StringComparison.Ordinal);

    /// <summary>The superuser's connection string to the container's <c>postgres</c> database, once it is running.</summary>
    public string ConnectionString => started
        ? container!.GetConnectionString()
        : throw new InvalidOperationException("The PostgreSQL container is not running. A test that needs it must be a [WolverineFact] so that it skips instead of failing when Docker is absent.");

    /// <summary>Starts the container, unless there is no Docker to start it on.</summary>
    public async ValueTask InitializeAsync()
    {
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        container = new PostgreSqlBuilder(Image)
            .WithLabel(ReuseLabel, ReuseLabelValue)
            .WithReuse(ShouldReuse)
            .Build();

        await container.StartAsync();
        started = true;
    }

    /// <summary>Stops the container, or leaves it running when reuse is on.</summary>
    public async ValueTask DisposeAsync()
    {
        if (container is not null)
        {
            await container.DisposeAsync();
        }
    }

    /// <summary>The connection string for <paramref name="database" /> on the container.</summary>
    /// <param name="database">A literal of the calling test's.</param>
    public string ConnectionStringFor(string database) => new NpgsqlConnectionStringBuilder(ConnectionString) { Database = database, Pooling = false }.ConnectionString;

    /// <summary>An empty database of this name on the container, dropping whatever a previous run left first (ending its sessions), and its connection string.</summary>
    /// <param name="name">A literal of the calling test's, never anything typed.</param>
    /// <param name="cancellationToken">Cancels the statements.</param>
    public async Task<string> CreateDatabaseAsync(string name, CancellationToken cancellationToken = default)
    {
        await DropDatabaseAsync(name, cancellationToken);
        await ExecuteAsync(ConnectionString, $"create database {Quote(name)}", cancellationToken);

        return ConnectionStringFor(name);
    }

    /// <summary>Drops a database of this name if it is there, ending its sessions.</summary>
    /// <param name="name">A literal of the calling test's.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    public Task DropDatabaseAsync(string name, CancellationToken cancellationToken = default) =>
        ExecuteAsync(ConnectionString, $"drop database if exists {Quote(name)} with (force)", cancellationToken);

    /// <summary>Runs one statement on <paramref name="connectionString" />.</summary>
    /// <param name="connectionString">The database.</param>
    /// <param name="sql">A statement of a test's own.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    public static async Task ExecuteAsync(string connectionString, string sql, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = new(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using NpgsqlCommand command = new(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>One identifier, quoted, for a name a test spelled itself.</summary>
    /// <param name="name">The name.</param>
    public static string Quote(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}
