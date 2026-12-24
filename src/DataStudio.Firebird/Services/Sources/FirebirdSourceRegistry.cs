using System.Data.Common;

using FirebirdSql.Data.FirebirdClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Sources;

/// <summary>
/// The sources the Firebird module offers (<see cref="StudioSourceRegistry{TDataSource,TDatabaseSource}" />): the application's unkeyed <see cref="DbDataSource" />, when
/// its connections are Firebird connections, then what <see cref="FirebirdOptions.AddDataSource" /> and <see cref="FirebirdOptions.AddDatabaseSource" /> named.
/// </summary>
/// <remarks>
/// <b>A <see cref="DbDataSource" /> does not say it is Firebird's</b> (the provider has no data source type of its own). So the container's singleton is resolved once, at
/// the first listing, and listed only if its connections are Firebird connections (one that is not is not listed, and that is not an error); and every factory's answer
/// is held to the same. Recognising one creates a connection object and opens nothing.
/// </remarks>
internal sealed class FirebirdSourceRegistry(IServiceCollection services, IServiceProvider root, TimeProvider? timeProvider = null)
    : StudioSourceRegistry<DbDataSource, IFirebirdDatabaseSource>(services, root, timeProvider)
{
    /// <summary>Whether <paramref name="dataSource" />'s connections are Firebird connections: an unopened connection is made, looked at and disposed, and nothing connects.</summary>
    /// <param name="dataSource">The application's data source.</param>
    /// <exception cref="StudioSourceRefusedException">
    /// The provider cannot read the connection string. Its words quote the value, which can hold a password where a semicolon was left out (<c>Port=1 Password=…</c>), and
    /// event 9210 says what is thrown here: so this says the type alone, and keeps nothing of what was thrown.
    /// </exception>
    internal static bool IsFirebird(DbDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        try
        {
            using DbConnection connection = dataSource.CreateConnection();
            return connection is FbConnection;
        }
        catch (Exception exception) when (FirebirdReadConnectionString.IsUnreadable(exception))
        {
            throw new StudioSourceRefusedException(FirebirdWords.ConnectionStringNotRead(exception.GetType().Name));
        }
    }

    /// <inheritdoc />
    protected override bool ResolvesDefaultToRecogniseIt => true;

    /// <inheritdoc />
    protected override string? Refusal(DbDataSource dataSource) => IsFirebird(dataSource) ? null : FirebirdWords.NotAFirebirdDataSource;

    /// <inheritdoc />
    protected override IAsyncEnumerable<string> ListDatabasesAsync(IFirebirdDatabaseSource source, CancellationToken cancellationToken) =>
        source.ListAsync(cancellationToken);

    /// <inheritdoc />
    /// <remarks>9901.</remarks>
    protected override void LogDefaultSkipped(ILogger logger, string lifetime) => logger.DefaultNotListed(lifetime);

    /// <inheritdoc />
    /// <remarks>9902.</remarks>
    protected override void LogNamesLeftOut(ILogger logger, StudioLogThrottle? throttle, string sourceKey, int count, string reason)
    {
        LogLevel level = StudioLogThrottle.LevelOrWarning(throttle, "Firebird.ListedNames", sourceKey, null, reason);
        logger.ListedNamesLeftOut(level, count, sourceKey, reason);
    }
}
