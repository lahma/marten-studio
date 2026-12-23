using System.Data.Common;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Sources;

/// <summary>
/// The sources the SQLite module offers (<see cref="StudioSourceRegistry{TDataSource,TDatabaseSource}" />): the
/// application's unkeyed <see cref="DbDataSource" />, when its connections are SQLite connections, then what
/// <see cref="SqliteOptions.AddDataSource" /> and <see cref="SqliteOptions.AddDatabaseSource" /> named.
/// </summary>
/// <remarks>
/// <b>A <see cref="DbDataSource" /> does not say it is SQLite's.</b> So the container's singleton is resolved once, at the
/// first listing, and listed only if its connections are SQLite connections (one that is not is not listed, and that is not
/// an error); and every factory's answer is held to the same.
/// </remarks>
internal sealed class SqliteSourceRegistry(IServiceCollection services, IServiceProvider root, TimeProvider? timeProvider = null)
    : StudioSourceRegistry<DbDataSource, ISqliteDatabaseSource>(services, root, timeProvider)
{
    /// <summary>Whether <paramref name="dataSource" />'s connections are SQLite connections: an unopened connection is made, looked at and disposed, and nothing connects.</summary>
    internal static bool IsSqlite(DbDataSource dataSource)
    {
        using DbConnection connection = dataSource.CreateConnection();
        return connection is SqliteConnection;
    }

    /// <inheritdoc />
    protected override bool ResolvesDefaultToRecogniseIt => true;

    /// <inheritdoc />
    protected override string? Refusal(DbDataSource dataSource) => IsSqlite(dataSource) ? null : SqliteWords.NotASqliteDataSource;

    /// <inheritdoc />
    protected override IAsyncEnumerable<string> ListDatabasesAsync(ISqliteDatabaseSource source, CancellationToken cancellationToken) =>
        source.ListAsync(cancellationToken);

    /// <inheritdoc />
    /// <remarks>9751.</remarks>
    protected override void LogDefaultSkipped(ILogger logger, string lifetime) => logger.DefaultNotListed(lifetime);

    /// <inheritdoc />
    /// <remarks>9752.</remarks>
    protected override void LogNamesLeftOut(ILogger logger, StudioLogThrottle? throttle, string sourceKey, int count, string reason)
    {
        LogLevel level = StudioLogThrottle.LevelOrWarning(throttle, "Sqlite.ListedNames", sourceKey, null, reason);
        logger.NamesLeftOut(level, count, sourceKey, reason);
    }
}
