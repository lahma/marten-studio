using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services.Projections;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Configuration;

namespace DataStudio.Fisher.Services.Configuration;

/// <summary>
/// Reads the store's own configuration back out for the Configuration page: a plain read under the store policy, no capability and no audit entry.
/// </summary>
/// <remarks>
/// <para>
/// Scoped, and it resolves the scope before it reads anything - so a store the visitor may not see refuses here exactly as it does everywhere else, rather than being a page that renders a
/// different store's settings because it never asked. The mapping itself lives in <see cref="FisherConfigurationDescriber" />, which is pure; this class is the part that resolves, lists and
/// catches.
/// </para>
/// <para>
/// <b>Filtered like every other listing.</b> The files are listed from the tenancy (nothing registered, nothing opened) and each is asked about as the scope selector asks: the store policy for
/// the file with no tenant, then for each of its tenants. A file the policy refuses is not listed, and nothing says how many were left out. A connection string never leaves
/// <see cref="FisherFile" />.
/// </para>
/// </remarks>
internal sealed class FisherConfigurationService : IConfigurationService
{
    private readonly FisherScope scope;
    private readonly FisherTenancyReader reader;
    private readonly StudioAuthorization authorization;
    private readonly IStoreInfoService storeInfo;
    private readonly IServiceProvider provider;
    private readonly ILogger<FisherConfigurationService> logger;

    /// <summary>The service a container builds.</summary>
    public FisherConfigurationService(
        FisherScope scope,
        FisherTenancyReader reader,
        StudioAuthorization authorization,
        IStoreInfoService storeInfo,
        IServiceProvider provider,
        ILogger<FisherConfigurationService> logger)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(storeInfo);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(logger);

        this.scope = scope;
        this.reader = reader;
        this.authorization = authorization;
        this.storeInfo = storeInfo;
        this.provider = provider;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task<StudioConfiguration> DescribeAsync(StudioScope requested, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requested);

        FisherResolvedScope resolved = await scope.ResolveAsync(requested, null, cancellationToken).ConfigureAwait(false);

        (IReadOnlyList<ConfiguredDatabase> databases, string? notice) = await DescribeDatabasesAsync(resolved, cancellationToken).ConfigureAwait(false);

        StoreConfiguration store = FisherConfigurationDescriber.DescribeStore(resolved.StoreKey, resolved.Registration.DisplayName, resolved.Store, databases, notice);

        return new StudioConfiguration(
            store,
            FisherConfigurationDescriber.DescribeEvents(resolved.Store, FisherDaemonAccessor.ConfiguredModeOf(resolved.Registration, resolved.Store, provider)),
            FisherConfigurationDescriber.DescribeDocumentTypes(resolved.Store),
            await SqliteVersionAsync(resolved.StoreKey, cancellationToken).ConfigureAwait(false))
        {
            Runtime = FisherRuntimePackages.Detect(),
        };
    }

    /// <summary>
    /// The files, reduced to the fields that cannot carry a credential, and to the ones - and the tenants - this visitor may address. A failure here breaks this card and nothing else: the settings
    /// that are right there in memory are not hidden because a tenant registry was briefly unreadable.
    /// </summary>
    private async Task<(IReadOnlyList<ConfiguredDatabase> Databases, string? Notice)> DescribeDatabasesAsync(FisherResolvedScope resolved, CancellationToken cancellationToken)
    {
        try
        {
            FisherTenancyListing listing = await reader.ListAsync(resolved.StoreKey, resolved.Store, cancellationToken).ConfigureAwait(false);

            List<FisherFile> visible = await authorization
                .FilterAsync(listing.Files, x => new StudioScope(resolved.StoreKey, x.Identity, null), take: null, cancellationToken)
                .ConfigureAwait(false);

            List<ConfiguredDatabase> databases = [];

            foreach (FisherFile file in visible)
            {
                List<string> tenants = await authorization
                    .FilterAsync(file.TenantIds, tenantId => new StudioScope(resolved.StoreKey, file.Identity, tenantId), take: null, cancellationToken)
                    .ConfigureAwait(false);

                databases.Add(FisherConfigurationDescriber.DescribeDatabase(file) with { TenantIds = tenants });
            }

            return (databases, listing.IsTruncated ? FisherWords.DatabasesListingCapped(FisherTenancyReader.MaxFiles) : null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("Data Studio could not describe the databases of Fisher store {StoreKey} ({ExceptionType})", StudioLogValue.Cap(resolved.StoreKey), exception.GetType().Name);
            }

            return ([], FisherWords.DatabasesNotDescribed(exception.GetType().Name));
        }
    }

    /// <summary>The SQLite version, from the same place the Overview tile gets it: the store card's, which reads it once per circuit.</summary>
    private async Task<string?> SqliteVersionAsync(string storeKey, CancellationToken cancellationToken)
    {
        try
        {
            StudioOverview overview = await storeInfo.GetOverviewAsync(storeKey, cancellationToken).ConfigureAwait(false);

            return overview.Stores.FirstOrDefault(x => string.Equals(x.Key, storeKey, StringComparison.OrdinalIgnoreCase))?.ServerVersion;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("Data Studio could not read the SQLite version of Fisher store {StoreKey} ({ExceptionType})", StudioLogValue.Cap(storeKey), exception.GetType().Name);
            }

            return null;
        }
    }
}
