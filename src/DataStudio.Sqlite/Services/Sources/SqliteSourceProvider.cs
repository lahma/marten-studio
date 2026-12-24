using System.Data.Common;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Services.Sources;

/// <summary>
/// The SQLite module's <see cref="IStudioSourceProvider" />
/// (<see cref="StudioSourceProvider{TDataSource,TDatabaseSource,THandover}" /> over <see cref="SqliteSourceRegistry" />): a
/// host's database source hands over a connection string, and every database is a <see cref="SqliteDatabase" />.
/// </summary>
internal sealed class SqliteSourceProvider : StudioSourceProvider<DbDataSource, ISqliteDatabaseSource, string>
{
    /// <summary>The module's name, as its sources' sentences say it.</summary>
    internal const string Module = "SQLite";

    private readonly IOptions<SqliteOptions> options;

    /// <remarks>
    /// <paramref name="throttle" /> is optional so that a test can build a provider by hand; the container always supplies it.
    /// </remarks>
    public SqliteSourceProvider(
        IOptions<SqliteOptions> options,
        SqliteSourceRegistry registry,
        ILogger<SqliteSourceProvider> logger,
        StudioLogThrottle? throttle = null)
        : base(registry, logger, throttle)
    {
        this.options = options;
    }

    /// <inheritdoc />
    protected override StudioSourceOptions<DbDataSource, ISqliteDatabaseSource> Options
    {
        get
        {
            SqliteOptions value = options.Value;
            return new(value.IncludeDefaultDataSource, value.DataSources, value.DatabaseSources, value.QueryTimeout);
        }
    }

    /// <inheritdoc />
    protected override string ModuleName => Module;

    /// <inheritdoc />
    protected override IStudioDatabase CreateDatabase(string key, DbDataSource dataSource) =>
        new SqliteDatabase(key, dataSource.ConnectionString, dataSource);

    /// <inheritdoc />
    protected override ValueTask<string?> HandOverAsync(ISqliteDatabaseSource host, string name, CancellationToken cancellationToken) =>
        host.GetConnectionStringAsync(name, cancellationToken);

    /// <inheritdoc />
    protected override IStudioDatabase CreateHostDatabase(string identity, string handover) => new SqliteDatabase(identity, handover, null);

    /// <inheritdoc />
    protected override string HostFailureWords(Exception exception) => StudioHostFailure.Words(exception, SqliteText.Instance, DatabaseLog.TenantDiscoveryFailedEvent);

    /// <inheritdoc />
    protected override string NotBuiltReason(string sourceKey) => SqliteWords.DataSourceCouldNotBeBuilt(sourceKey);

    /// <inheritdoc />
    protected override string NotListedReason(string sourceKey) => SqliteWords.DatabasesCouldNotBeListed(sourceKey);
}
