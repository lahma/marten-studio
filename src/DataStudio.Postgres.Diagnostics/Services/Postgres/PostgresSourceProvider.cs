using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Npgsql;

using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Settings;

namespace DataStudio.Postgres.Services.Postgres;

/// <summary>
/// The Postgres module's <see cref="IStudioSourceProvider" />
/// (<see cref="StudioSourceProvider{TDataSource,TDatabaseSource,THandover}" /> over <see cref="PostgresSourceRegistry" />): a
/// host's database source hands over an <see cref="NpgsqlDataSource" />, and every database is a
/// <see cref="DataSourceDatabase" />.
/// </summary>
internal sealed class PostgresSourceProvider : StudioSourceProvider<NpgsqlDataSource, IPostgresDatabaseSource, NpgsqlDataSource>
{
    private readonly IOptions<PostgresDiagnosticsOptions> options;
    private readonly IDiagnosticsSettings? settings;

    /// <remarks>
    /// <paramref name="throttle" /> is optional so that a test can build a provider by hand; the container always
    /// supplies it.
    /// </remarks>
    public PostgresSourceProvider(
        IOptions<PostgresDiagnosticsOptions> options,
        PostgresSourceRegistry registry,
        ILogger<PostgresSourceProvider> logger,
        StudioLogThrottle? throttle = null,
        IDiagnosticsSettings? settings = null)
        : base(registry, logger, throttle)
    {
        this.options = options;

        // Issue #44: the studio's share of each pool it reads through, and its sessions' name - this process's, set here, and
        // registered for each data source this provider hands out (Pool), so its own settings hold for its own pools.
        if (settings is not null)
        {
            StudioConnectionPools.Configure(settings.MaxStudioConnections, settings.StudioApplicationName, settings.SessionProduct, settings.QueryTimeout);
            this.settings = settings;
        }
    }

    /// <summary>The words a failure of a host source is said in: the settings', or the Postgres module's own while the provider has none.</summary>
    internal DatabaseText Words => settings?.Text ?? PostgresText.Instance;

    /// <inheritdoc />
    protected override StudioSourceOptions<NpgsqlDataSource, IPostgresDatabaseSource> Options
    {
        get
        {
            PostgresDiagnosticsOptions value = options.Value;
            return new(value.IncludeDefaultDataSource, value.DataSources, value.DatabaseSources, value.QueryTimeout);
        }
    }

    /// <inheritdoc />
    protected override string ModuleName => "Postgres";

    /// <inheritdoc />
    protected override IStudioDatabase CreateDatabase(string key, NpgsqlDataSource dataSource) =>
        new DataSourceDatabase(key, dataSource) { Pool = PoolFor(dataSource) };

    /// <inheritdoc />
    protected override ValueTask<NpgsqlDataSource?> HandOverAsync(IPostgresDatabaseSource host, string name, CancellationToken cancellationToken) =>
        host.GetDataSourceAsync(name, cancellationToken);

    /// <inheritdoc />
    protected override IStudioDatabase CreateHostDatabase(string identity, NpgsqlDataSource handover) => new DataSourceDatabase(identity, handover);

    /// <inheritdoc />
    protected override string HostFailureWords(Exception exception) => StudioHostFailure.Words(exception, Words, DatabaseLog.TenantDiscoveryFailedEvent);

    /// <inheritdoc />
    protected override string NotBuiltReason(string sourceKey) =>
        "Data source '" + sourceKey + "' could not be built; the server log says why (event 9210).";

    /// <inheritdoc />
    protected override string NotListedReason(string sourceKey) =>
        "The databases of data source '" + sourceKey + "' could not be listed; the server log says why (event 9213).";

    /// <summary>Issue #44: <paramref name="dataSource" />'s studio share under this provider's settings, or <see langword="null" /> without them.</summary>
    private StudioConnectionPool? PoolFor(NpgsqlDataSource dataSource) =>
        settings is null
            ? null
            : StudioConnectionPools.Register(dataSource, settings.MaxStudioConnections, settings.StudioApplicationName, settings.SessionProduct, settings.QueryTimeout);
}
