using Fisher;
using Fisher.Storage;

using JasperFx.Events.Daemon;
using JasperFx.MultiTenancy;

using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Services.Projections;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Events;
using DataStudio.StoreKit.Services.Projections;

using JasperDatabaseCardinality = JasperFx.Descriptors.DatabaseCardinality;

namespace DataStudio.Fisher.Services;

/// <summary>
/// Reads what a Fisher store says about itself for the Overview and Stores pages: its files, its tenancy, its document types and its event store, from the store's options and the tenancy's own
/// list - never from a file's contents but for one scalar, the SQLite library's version, read on the studio's guarded connection (D52, D54).
/// </summary>
/// <remarks>
/// <para>
/// Every store and database is asked about exactly as <see cref="FisherScope" /> would ask: the store policy for the store before anything is built, then for each file with no tenant, so a store
/// or a file the visitor may not see is absent from the page rather than drawn with a refusal. The questions go to <see cref="StudioAuthorization" /> directly because the listing is a sweep.
/// </para>
/// <para>
/// <b>A file is named by its file name.</b> A <see cref="DatabaseOverview" /> carries the file's name and no server (a file is on none), never a path, and never a
/// connection string (D33). A file that does not exist is listed, and is never opened: its card has no version to read.
/// </para>
/// <para>
/// <b>Nothing here provisions.</b> The files come from <see cref="FisherTenancyReader" />, which registers and migrates nothing, and the daemon's hosting is asked of the container
/// (<see cref="FisherStoreRegistry.FindCoordinator" />) without building a coordinator.
/// </para>
/// </remarks>
internal sealed class FisherStoreInfoService : IStoreInfoService
{
    private readonly FisherStoreRegistry registry;
    private readonly FisherTenancyReader reader;
    private readonly StudioAuthorization authorization;
    private readonly IServiceProvider provider;
    private readonly FisherReadSession session;
    private readonly StudioLogThrottle throttle;
    private readonly ILogger<FisherStoreInfoService> logger;
    private readonly Dictionary<string, string?> versions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The service a container builds.</summary>
    public FisherStoreInfoService(
        FisherStoreRegistry registry,
        FisherTenancyReader reader,
        StudioAuthorization authorization,
        IServiceProvider provider,
        FisherReadSession session,
        StudioLogThrottle throttle,
        ILogger<FisherStoreInfoService> logger)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(throttle);
        ArgumentNullException.ThrowIfNull(logger);

        this.registry = registry;
        this.reader = reader;
        this.authorization = authorization;
        this.provider = provider;
        this.session = session;
        this.throttle = throttle;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task<StudioOverview> GetOverviewAsync(string? storeKey = null, CancellationToken cancellationToken = default)
    {
        List<StoreOverview> stores = [];

        foreach (FisherStoreRegistration registration in registry.Registrations())
        {
            // A caller that wants one store never builds, asks the policy about or lists the others: the filter is before everything DescribeStoreAsync does.
            if (storeKey is not null && !string.Equals(registration.Key, storeKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (await DescribeStoreAsync(registration, cancellationToken).ConfigureAwait(false) is { } overview)
            {
                stores.Add(overview);
            }
        }

        return new StudioOverview(stores);
    }

    /// <summary>How <paramref name="store" /> lays its tenants out, in words, from its tenancy's type and its options alone: no I/O, and no file is listed.</summary>
    /// <param name="store">The store.</param>
    internal static StoreTenancy Classify(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        try
        {
            return store.Tenancy switch
            {
                DefaultTenancy => FisherTenancyReader.KeepsRowsPerTenant(store)
                    ? new StoreTenancy(StoreTenancyKind.Conjoined, FisherWords.TenancyConjoined)
                    : new StoreTenancy(StoreTenancyKind.Single, FisherWords.TenancySingle),
                SeparateDatabaseTenancy => new StoreTenancy(StoreTenancyKind.Static, FisherWords.TenancySeparate),
                DynamicTenancy { Source: MasterTableTenantSource } => new StoreTenancy(StoreTenancyKind.MasterTable, FisherWords.TenancyRegistry),
                DynamicTenancy { Source: DirectoryTenantSource } => new StoreTenancy(StoreTenancyKind.OneServer, FisherWords.TenancyDirectory),
                DynamicTenancy => new StoreTenancy(StoreTenancyKind.Custom, FisherWords.TenancySource),
                _ => new StoreTenancy(StoreTenancyKind.Custom, FisherWords.TenancyCustom),
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A tenancy whose properties throw is the application's own: fail closed.
            return new StoreTenancy(StoreTenancyKind.Custom, FisherWords.TenancyCustom);
        }
    }

    /// <summary>
    /// What the configuration says about hosting the async daemon, without building a coordinator or reading a file: a coordinator the application registered in this container, or none.
    /// </summary>
    /// <param name="registration">The store's registration.</param>
    /// <param name="store">The store, whose daemon settings say whether an external system runs the daemon.</param>
    /// <param name="provider">The container.</param>
    internal static StoreDaemonHosting HostingOf(FisherStoreRegistration registration, IDocumentStore store, IServiceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(provider);

        DaemonMode mode = FisherDaemonAccessor.ConfiguredModeOf(registration, store, provider);

        if (mode == DaemonMode.ExternallyManaged)
        {
            return new StoreDaemonHosting(StoreDaemonHostingKind.ExternallyManaged, mode);
        }

        return FisherStoreRegistry.FindCoordinator(registration, provider) is null
            ? new StoreDaemonHosting(StoreDaemonHostingKind.NotHostedHere)
            : new StoreDaemonHosting(StoreDaemonHostingKind.RegisteredHere, mode);
    }

    private async Task<StoreOverview?> DescribeStoreAsync(FisherStoreRegistration registration, CancellationToken cancellationToken)
    {
        string storeKey = registration.Key;

        // 1. The store policy about the store as a whole, before anything is built: a store the visitor may not see is absent, not drawn with a refusal.
        if (!await authorization.IsAuthorizedAsync(new StudioScope(storeKey, string.Empty, null), capability: null, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        // 2. The store itself, which may refuse to build: its own region of the page, not a broken page.
        StoreAvailability availability = registry.TryResolve(registration, provider, out IDocumentStore? store);

        if (!availability.IsAvailable || store is null)
        {
            return new StoreOverview(
                storeKey,
                registration.DisplayName,
                IsAvailable: false,
                availability.Message ?? FisherWords.UnknownReason,
                JasperDatabaseCardinality.Single,
                DocumentTypeCount: 0,
                ServerVersion: null,
                Events: null,
                Databases: [],
                StoreTenancy.Unknown,
                new StoreDaemonHosting(StoreDaemonHostingKind.NotHostedHere),
                ConjoinedDocumentTypes: 0,
                TenantPartitionedEvents: false);
        }

        // 3. Its files, from one listing.
        (IReadOnlyList<DatabaseOverview> databases, FisherFile? firstFile) = await ListDatabasesAsync(storeKey, store, cancellationToken).ConfigureAwait(false);

        StoreOptions options = store.Options;
        IReadOnlyList<DocumentMapping> mappings = options.Schema.AllMappings();

        return new StoreOverview(
            storeKey,
            registration.DisplayName,
            IsAvailable: true,
            UnavailableMessage: null,
            store.Tenancy.Cardinality,
            mappings.Count,
            await SqliteVersionAsync(registration, store, firstFile, cancellationToken).ConfigureAwait(false),
            new EventStoreFacts(
                options.Events.StreamIdentity.ToString(),
                FisherWords.AppendModeValue,
                options.Events.TenancyStyle.ToString(),
                options.Events.DatabaseSchemaName ?? options.DatabaseSchemaName,
                EventTypeNames.Count(options.EventGraph.AllKnownEventTypes())),
            databases,
            Classify(store),
            HostingOf(registration, store, provider),
            mappings.Count(static x => x.TenancyStyle == TenancyStyle.Conjoined),
            TenantPartitionedEvents: false);
    }

    /// <summary>
    /// The files of <paramref name="store" /> the visitor may see, from one listing of the tenancy, and the first of them that exists (the one the version is read from). A store whose files cannot
    /// be listed breaks its own region and nothing else: one card carrying the failure, with no identity, because none could be read.
    /// </summary>
    private async Task<(IReadOnlyList<DatabaseOverview> Databases, FisherFile? First)> ListDatabasesAsync(string storeKey, IDocumentStore store, CancellationToken cancellationToken)
    {
        try
        {
            FisherTenancyListing listing = await reader.ListAsync(storeKey, store, cancellationToken).ConfigureAwait(false);

            List<FisherFile> distinct = [];
            HashSet<string> identities = new(StringComparer.OrdinalIgnoreCase);

            foreach (FisherFile file in listing.Files)
            {
                if (identities.Add(file.Identity))
                {
                    distinct.Add(file);
                }
            }

            List<FisherFile> visible = await authorization
                .FilterAsync(distinct, x => new StudioScope(storeKey, x.Identity, null), take: null, cancellationToken)
                .ConfigureAwait(false);

            string[] schemaNames = [store.Options.DatabaseSchemaName];
            List<DatabaseOverview> databases = new(visible.Count);

            foreach (FisherFile file in visible)
            {
                databases.Add(new DatabaseOverview(file.Identity, file.FileName.Length == 0 ? file.Identity : file.FileName, Server: null, schemaNames, null, RemarkOf(file)));
            }

            return (databases, visible.Find(static x => x.Exists));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Every Overview load in every circuit asks the same question: one Warning per store and kind of failure per window, Debug in between (the shared event 9213).
            LogLevel level = throttle.WarningOrDebug("Store.Databases", storeKey, null, StudioLogThrottle.KindOf(exception));
            logger.StoreDatabasesUnreadable(level, exception, storeKey);

            return ([new DatabaseOverview(string.Empty, string.Empty, string.Empty, [], FisherWords.DatabasesCouldNotBeListed(exception.GetType().Name))], null);
        }
    }

    /// <summary>
    /// What the module says beside a database's name: that its file is not there yet, for a file that has a name and does not exist. A store with no file name at all (an empty or unreadable
    /// <c>Data Source</c>) never has a file to wait for, so it gets no remark.
    /// </summary>
    /// <param name="file">The database's file.</param>
    internal static string? RemarkOf(FisherFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return file.FileName.Length > 0 && !file.Exists ? FisherWords.NoFileYet : null;
    }

    /// <summary>
    /// The SQLite library's version, read once per store per circuit on the first file that exists, on the studio's guarded connection. A store with no file yet has no version to read, and that is
    /// a value, not an error.
    /// </summary>
    private async Task<string?> SqliteVersionAsync(FisherStoreRegistration registration, IDocumentStore store, FisherFile? file, CancellationToken cancellationToken)
    {
        string storeKey = registration.Key;

        if (file is null)
        {
            return null;
        }

        if (versions.TryGetValue(storeKey, out string? cached))
        {
            return cached;
        }

        string? version = null;

        try
        {
            version = await session
                .ReadAsync(
                    new FisherResolvedScope(new StudioScope(storeKey, file.Identity, null), registration, store, file, file.Database, [file]),
                    static connection => Convert.ToString(SqliteOverviewQueries.Scalar(connection, SqliteCatalogQueries.VersionSql), System.Globalization.CultureInfo.InvariantCulture), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A version that cannot be read is "unknown", at Debug: the page draws it as a dash.
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("Data Studio could not read the SQLite version of Fisher store {StoreKey} ({ExceptionType})", StudioLogValue.Cap(storeKey), exception.GetType().Name);
            }
        }

        versions[storeKey] = version;
        return version;
    }
}
