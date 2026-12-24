using System.Data.Common;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Sources;

/// <summary>
/// The Firebird module's <see cref="IStudioSourceProvider" /> (<see cref="StudioSourceProvider{TDataSource,TDatabaseSource,THandover}" /> over
/// <see cref="FirebirdSourceRegistry" />): a host's database source hands over a connection string, and every database is a <see cref="FirebirdDatabase" />.
/// </summary>
internal sealed class FirebirdSourceProvider : StudioSourceProvider<DbDataSource, IFirebirdDatabaseSource, string>
{
    /// <summary>The module's name, as its sources' sentences say it.</summary>
    internal const string Module = "Firebird";

    private readonly IOptions<FirebirdOptions> options;

    /// <remarks>
    /// <paramref name="throttle" /> is optional so that a test can build a provider by hand; the container always supplies it.
    /// </remarks>
    public FirebirdSourceProvider(
        IOptions<FirebirdOptions> options,
        FirebirdSourceRegistry registry,
        ILogger<FirebirdSourceProvider> logger,
        StudioLogThrottle? throttle = null)
        : base(registry, logger, throttle)
    {
        this.options = options;
    }

    /// <inheritdoc />
    protected override StudioSourceOptions<DbDataSource, IFirebirdDatabaseSource> Options
    {
        get
        {
            FirebirdOptions value = options.Value;
            return new(value.IncludeDefaultDataSource, value.DataSources, value.DatabaseSources, value.QueryTimeout);
        }
    }

    /// <inheritdoc />
    protected override string ModuleName => Module;

    /// <inheritdoc />
    protected override IStudioDatabase CreateDatabase(string key, DbDataSource dataSource) =>
        new FirebirdDatabase(key, dataSource.ConnectionString, dataSource);

    /// <inheritdoc />
    protected override ValueTask<string?> HandOverAsync(IFirebirdDatabaseSource host, string name, CancellationToken cancellationToken) =>
        host.GetConnectionStringAsync(name, cancellationToken);

    /// <inheritdoc />
    protected override IStudioDatabase CreateHostDatabase(string identity, string handover) => new FirebirdDatabase(identity, handover, null);

    /// <inheritdoc />
    protected override string HostFailureWords(Exception exception) => StudioHostFailure.Words(exception, FirebirdText.Instance, DatabaseLog.TenantDiscoveryFailedEvent);

    /// <inheritdoc />
    protected override string NotBuiltReason(string sourceKey) => FirebirdWords.DataSourceCouldNotBeBuilt(sourceKey);

    /// <inheritdoc />
    protected override string NotListedReason(string sourceKey) => FirebirdWords.DatabasesCouldNotBeListed(sourceKey);
}
