using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Npgsql;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Postgres.Services.Postgres;

/// <summary>
/// The sources the Postgres module offers (<see cref="StudioSourceRegistry{TDataSource,TDatabaseSource}" />): the
/// application's unkeyed <see cref="NpgsqlDataSource" />, then what <see cref="PostgresDiagnosticsOptions.AddDataSource" />
/// and <see cref="PostgresDiagnosticsOptions.AddDatabaseSource" /> named.
/// </summary>
/// <remarks>
/// <b>The default is listed without being resolved.</b> Its type says it is Postgres. Only a descriptor whose service type is
/// exactly <see cref="NpgsqlDataSource" />, unkeyed, counts: <c>AddNpgsqlDataSource</c> also registers <c>DbDataSource</c>
/// and a transient <c>NpgsqlConnection</c>, and neither is a source (PS-0, E7: it registers factories only, so nothing here
/// reads an instance off a descriptor).
/// </remarks>
internal sealed class PostgresSourceRegistry(IServiceCollection services, IServiceProvider root, TimeProvider? timeProvider = null)
    : StudioSourceRegistry<NpgsqlDataSource, IPostgresDatabaseSource>(services, root, timeProvider)
{
    /// <inheritdoc />
    protected override bool ResolvesDefaultToRecogniseIt => false;

    /// <inheritdoc />
    protected override IAsyncEnumerable<string> ListDatabasesAsync(IPostgresDatabaseSource source, CancellationToken cancellationToken) =>
        source.ListAsync(cancellationToken);

    /// <inheritdoc />
    /// <remarks>9300.</remarks>
    protected override void LogDefaultSkipped(ILogger logger, string lifetime) => logger.DataSourceLifetimeSkipped(lifetime);

    /// <inheritdoc />
    /// <remarks>9301.</remarks>
    protected override void LogNamesLeftOut(ILogger logger, StudioLogThrottle? throttle, string sourceKey, int count, string reason)
    {
        LogLevel level = StudioLogThrottle.LevelOrWarning(throttle, "Postgres.ListedNames", sourceKey, null, reason);
        logger.DatabaseNamesSkipped(level, count, sourceKey, reason);
    }
}
