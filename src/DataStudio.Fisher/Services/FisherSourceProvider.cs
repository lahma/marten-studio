using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using Fisher;
using Fisher.Storage;

using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The Fisher module's <see cref="IStudioSourceProvider" />: the application's Fisher stores (<see cref="FisherStoreRegistry" />), their database files and their tenants
/// (<see cref="FisherTenancyReader" />), each file a <see cref="DataStudio.Sqlite.Services.Sources.SqliteDatabase" /> read through the SQLite module's guarded read connection (D52).
/// </summary>
/// <remarks>
/// <para>
/// Scoped, like the tenant discovery it holds: a circuit's cached tenants and its refresh button are its own. The store registry underneath is the process-wide singleton, with its
/// ten-second failure cache and its throttled 9210.
/// </para>
/// <para>
/// <b>Nothing here provisions.</b> Listing a store's files, resolving a scope and finding tenants call nothing of Fisher that registers a tenant, creates a file or migrates a table, and open
/// no connection of Fisher's (<see cref="FisherTenancyReader" />).
/// </para>
/// </remarks>
internal sealed class FisherSourceProvider : IStudioSourceProvider
{
    private readonly FisherStoreRegistry registry;
    private readonly FisherTenancyReader reader;
    private readonly FisherTenantDiscovery discovery;
    private readonly IServiceProvider services;
    private readonly ILogger<FisherSourceProvider> logger;
    private readonly StudioLogThrottle? throttle;

    /// <remarks>
    /// <paramref name="throttle" /> is optional so that a test can build a provider by hand; the container always supplies it, and without one every failure is simply a Warning
    /// (<see cref="StudioLogThrottle.LevelOrWarning" />).
    /// </remarks>
    public FisherSourceProvider(
        FisherStoreRegistry registry,
        FisherTenancyReader reader,
        FisherTenantDiscovery discovery,
        IServiceProvider services,
        ILogger<FisherSourceProvider> logger,
        StudioLogThrottle? throttle = null)
    {
        this.registry = registry;
        this.reader = reader;
        this.discovery = discovery;
        this.services = services;
        this.logger = logger;
        this.throttle = throttle;
    }

    /// <inheritdoc />
    public IReadOnlyList<StudioSourceRegistration> Registrations() => [.. registry.Registrations().Select(static x => x.AsSource())];

    /// <inheritdoc />
    public StudioSourceRegistration? Find(string? key) => registry.Find(key)?.AsSource();

    /// <inheritdoc />
    public StoreAvailability TryResolve(StudioSourceRegistration registration, [NotNullWhen(true)] out IStudioSource? source)
    {
        ArgumentNullException.ThrowIfNull(registration);

        source = null;

        if (registry.Find(registration.Key) is not { } fisher)
        {
            return StoreAvailability.Unavailable(FisherWords.NoStoreRegistered(registration.Key), DateTimeOffset.UtcNow);
        }

        StoreAvailability availability = registry.TryResolve(fisher, services, out IDocumentStore? store);
        if (availability.IsAvailable && store is not null)
        {
            source = new FisherSource(fisher, store, reader, discovery);
        }

        return availability;
    }

    /// <inheritdoc />
    public void Invalidate() => discovery.Invalidate();

    /// <inheritdoc />
    public long Generation => discovery.Generation;

    /// <inheritdoc />
    /// <remarks>
    /// Every store, every file its tenancy lists (<see cref="FisherTenancyReader" />, which registers and creates nothing), in registration order. A store that will not build is one
    /// <see cref="StudioSweepTargetOutcome.SourceNotReached" />, logged as 9210; one whose files cannot be listed is the same, logged as 9213 under the throttle key the scope selector
    /// uses; a store with no file to name is one <see cref="StudioSweepTargetOutcome.SourceNotEnumerated" />.
    /// </remarks>
    public async IAsyncEnumerable<StudioListedDatabase> ListUnattendedAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (FisherStoreRegistration registration in registry.Registrations())
        {
            cancellationToken.ThrowIfCancellationRequested();

            StudioSourceRegistration source = registration.AsSource();
            (IDocumentStore? store, FisherTenancyListing? listing) = await ListedAsync(registration, cancellationToken).ConfigureAwait(false);

            if (store is null || listing is null)
            {
                // Logged already: 9210 for a store that will not build, 9213 for one whose files could not be listed.
                yield return new StudioListedDatabase(source, StudioSweepTargetOutcome.SourceNotReached);
                continue;
            }

            if (listing.Files.Count == 0)
            {
                yield return new StudioListedDatabase(source, StudioSweepTargetOutcome.SourceNotEnumerated, Count: 0, Detail: listing.State.ToString());
                continue;
            }

            bool single = FisherSource.Map(store.Tenancy.Cardinality) == StudioDatabaseCardinality.Single;

            foreach (FisherFile file in listing.Files)
            {
                yield return new StudioListedDatabase(source, StudioSweepTargetOutcome.Database, file.Identity) { SingleDatabaseSource = single };
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// A file the tenancy lists, matched by identity ignoring case; an empty id is the first file listed, as the visitor's resolver treats it. A file that does not exist is "not found",
    /// said in the studio's own sentence, and is never opened.
    /// </remarks>
    public async ValueTask<StudioUnattendedResolution> ResolveUnattendedAsync(string sourceKey, string databaseId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceKey);
        ArgumentNullException.ThrowIfNull(databaseId);

        if (registry.Find(sourceKey) is not { } registration)
        {
            return StudioUnattendedResolution.NotFound(FisherWords.NoStoreRegistered(sourceKey));
        }

        cancellationToken.ThrowIfCancellationRequested();
        (IDocumentStore? store, FisherTenancyListing? listing) = await ListedAsync(registration, cancellationToken).ConfigureAwait(false);

        if (store is null || listing is null)
        {
            return StudioUnattendedResolution.NotReached(
                "Fisher store '" + registration.Key + "' could not be built, or its databases listed; the server log says why (event 9210 or 9213).");
        }

        FisherFile? file = databaseId.Length == 0
            ? (listing.Files.Count > 0 ? listing.Files[0] : null)
            : listing.Files.FirstOrDefault(x => string.Equals(x.Identity, databaseId, StringComparison.OrdinalIgnoreCase));

        if (file is null)
        {
            return StudioUnattendedResolution.NotFound(FisherWords.NoDatabase(databaseId, registration.Key));
        }

        return file.Exists
            ? StudioUnattendedResolution.Of(new ResolvedSource(new StudioScope(registration.Key, file.Identity, null), registration.AsSource(), file.Database))
            : StudioUnattendedResolution.NotFound(FisherWords.DatabaseNotCreated(file.Identity, file.FileName, registration.Key));
    }

    /// <summary>The store and the files its tenancy lists, or nulls when it will not build or cannot say (both logged).</summary>
    private async Task<(IDocumentStore? Store, FisherTenancyListing? Listing)> ListedAsync(FisherStoreRegistration registration, CancellationToken cancellationToken)
    {
        StoreAvailability availability = registry.TryResolve(registration, services, out IDocumentStore? store);

        if (!availability.IsAvailable || store is null)
        {
            // TryResolve has logged why, throttled (9210).
            return (null, null);
        }

        try
        {
            return (store, await reader.ListAsync(registration.Key, store, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogLevel level = StudioLogThrottle.LevelOrWarning(
                throttle, "Store.Databases", registration.Key, null, StudioLogThrottle.KindOf(exception));
            logger.StoreDatabasesUnreadable(level, exception, registration.Key);
            return (store, null);
        }
    }
}

/// <summary>
/// The tenants a store's files hold as values of a tenant column, found by reading the files, cached for a minute per store and file - a selector that re-ran a <c>select distinct</c> on every
/// render would be a small denial of service against the file the studio exists to help you understand. Scoped: the circuit's refresh button clears this circuit's view.
/// </summary>
internal sealed class FisherTenantDiscovery
{
    private static readonly TimeSpan CacheWindow = TimeSpan.FromSeconds(60);

    private readonly FisherTenancyReader reader;
    private readonly TimeProvider timeProvider;
    private readonly Lock gate = new();
    private readonly Dictionary<(string StoreKey, string DatabaseId), (DateTimeOffset At, TenantList List)> cache = [];
    private long generation;

    /// <param name="reader">The reader that runs the statements.</param>
    /// <param name="timeProvider">The clock of the cache; the host's when it registered one.</param>
    public FisherTenantDiscovery(FisherTenancyReader reader, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(reader);

        this.reader = reader;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>How many times <see cref="Invalidate" /> has run.</summary>
    public long Generation
    {
        get
        {
            lock (gate)
            {
                return generation;
            }
        }
    }

    /// <summary>Forgets what was cached, for the selector's refresh button.</summary>
    public void Invalidate()
    {
        lock (gate)
        {
            cache.Clear();
            generation++;
        }
    }

    /// <summary>The tenants of <paramref name="file" /> that are values of a tenant column, cached for a minute.</summary>
    /// <param name="storeKey">The store's key.</param>
    /// <param name="store">The store.</param>
    /// <param name="file">The file.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public async ValueTask<TenantList> RowTenantsAsync(string storeKey, IDocumentStore store, FisherFile file, CancellationToken cancellationToken)
    {
        (string, string) key = (storeKey, file.Identity);

        lock (gate)
        {
            if (cache.TryGetValue(key, out (DateTimeOffset At, TenantList List) cached) && timeProvider.GetUtcNow() - cached.At < CacheWindow)
            {
                return cached.List;
            }
        }

        TenantList discovered = await reader.DiscoverRowTenantsAsync(storeKey, store, file, cancellationToken).ConfigureAwait(false);

        lock (gate)
        {
            cache[key] = (timeProvider.GetUtcNow(), discovered);
        }

        return discovered;
    }
}

/// <summary>One Fisher store that resolved, as the shared resolver and catalog ask about it.</summary>
internal sealed class FisherSource : IStudioSource
{
    private readonly IDocumentStore store;
    private readonly FisherTenancyReader reader;
    private readonly FisherTenantDiscovery discovery;
    private readonly Lock gate = new();
    private Dictionary<string, FisherFile> files = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="registration">The store's registration.</param>
    /// <param name="store">The built store.</param>
    /// <param name="reader">The tenancy reader.</param>
    /// <param name="discovery">The circuit's discovery of tenants that are rows.</param>
    public FisherSource(FisherStoreRegistration registration, IDocumentStore store, FisherTenancyReader reader, FisherTenantDiscovery discovery)
    {
        Fisher = registration;
        this.store = store;
        this.reader = reader;
        this.discovery = discovery;
        Registration = registration.AsSource();
    }

    /// <inheritdoc />
    public StudioSourceRegistration Registration { get; }

    /// <summary>The Fisher registration.</summary>
    public FisherStoreRegistration Fisher { get; }

    /// <inheritdoc />
    public StudioDatabaseCardinality Cardinality => Map(store.Tenancy.Cardinality);

    /// <inheritdoc />
    /// <remarks>Rows that carry a tenant, or tenants that are files: the two things a tenant selector can mean.</remarks>
    public bool ShowsTenantSelector =>
        FisherTenancyReader.KeepsRowsPerTenant(store) || FisherTenancyReader.KindOf(store) is FisherTenancyKind.Separate or FisherTenancyKind.Dynamic;

    /// <inheritdoc />
    /// <remarks>Only a tenancy named at configuration: its tenant-to-file map is configuration, held in memory. A dynamic one's is a source, and declares nothing.</remarks>
    public bool DeclaresTenants => store.Tenancy is SeparateDatabaseTenancy;

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<string>> DatabasesDeclaringAsync(string tenantId, IReadOnlyList<IStudioDatabase> all, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenantId);
        ArgumentNullException.ThrowIfNull(all);

        if (store.Tenancy is not SeparateDatabaseTenancy)
        {
            return [];
        }

        List<string> identities = [];
        foreach (IStudioDatabase database in all)
        {
            FisherFile file = await FileForAsync(database, cancellationToken).ConfigureAwait(false);
            if (file.TenantIds.Contains(tenantId, StringComparer.Ordinal))
            {
                identities.Add(file.Identity);
            }
        }

        return [.. identities.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<IStudioDatabase>> DatabasesAsync(CancellationToken cancellationToken)
    {
        FisherTenancyListing listing = await reader.ListAsync(Fisher.Key, store, cancellationToken).ConfigureAwait(false);

        lock (gate)
        {
            files = new Dictionary<string, FisherFile>(StringComparer.OrdinalIgnoreCase);
            foreach (FisherFile file in listing.Files)
            {
                files.TryAdd(file.Identity, file);
            }
        }

        return [.. listing.Files.Select(static x => (IStudioDatabase) x.Database)];
    }

    /// <inheritdoc />
    /// <remarks>
    /// What the tenancy itself places in the file first (a file's tenants, a shared file's included), and only when it names none the tenant columns of the file, bounded, cached for a
    /// minute and never read from a file that does not exist.
    /// </remarks>
    public async ValueTask<TenantList> DiscoverTenantsAsync(IStudioDatabase database, IReadOnlyList<IStudioDatabase> all, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(all);

        FisherFile file = await FileForAsync(database, cancellationToken).ConfigureAwait(false);

        if (file.TenantIds.Count > 0)
        {
            return new TenantList(
                [.. file.TenantIds.Take(TenantList.MaxListedTenants)],
                IsTruncated: file.TenantIds.Count > TenantList.MaxListedTenants,
                TenantListSource.Descriptor);
        }

        return FisherTenancyReader.KeepsRowsPerTenant(store)
            ? await discovery.RowTenantsAsync(Fisher.Key, store, file, cancellationToken).ConfigureAwait(false)
            : TenantList.Unavailable;
    }

    /// <inheritdoc />
    /// <exception cref="KeyNotFoundException">The file does not exist, or the tenant is not one this file answers for.</exception>
    public async ValueTask<ResolvedSource> CompleteAsync(
        StudioScope scope,
        IStudioDatabase database,
        IReadOnlyList<IStudioDatabase> all,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(all);

        FisherFile file = await FileForAsync(database, cancellationToken).ConfigureAwait(false);

        // A file nothing has created is shown, and never opened: the visitor's values go in escaped and bounded, since this message is logged and audited whole.
        if (!file.Exists)
        {
            throw new KeyNotFoundException(FisherWords.DatabaseNotCreated(StudioLogValue.Cap(file.Identity), file.FileName, Fisher.Key));
        }

        if (scope.TenantId is { } tenantId)
        {
            TenantList listed = await DiscoverTenantsAsync(database, all, cancellationToken).ConfigureAwait(false);

            if (!TenantList.IsAcceptable(listed, tenantId))
            {
                throw new KeyNotFoundException(FisherWords.NotATenant(StudioLogValue.Cap(tenantId), StudioLogValue.Cap(file.Identity), Fisher.Key));
            }
        }

        return new ResolvedSource(scope, Registration, file.Database);
    }

    /// <summary>The shared cardinality of Fisher's.</summary>
    internal static StudioDatabaseCardinality Map(JasperFx.Descriptors.DatabaseCardinality cardinality) => cardinality switch
    {
        JasperFx.Descriptors.DatabaseCardinality.StaticMultiple => StudioDatabaseCardinality.StaticMultiple,
        JasperFx.Descriptors.DatabaseCardinality.DynamicMultiple => StudioDatabaseCardinality.DynamicMultiple,
        _ => StudioDatabaseCardinality.Single,
    };

    /// <summary>The file behind a database this source answered, listing again when it was not answered by this instance.</summary>
    private async ValueTask<FisherFile> FileForAsync(IStudioDatabase database, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (files.TryGetValue(database.Identity, out FisherFile? known))
            {
                return known;
            }
        }

        _ = await DatabasesAsync(cancellationToken).ConfigureAwait(false);

        lock (gate)
        {
            return files.TryGetValue(database.Identity, out FisherFile? found)
                ? found
                : throw new KeyNotFoundException(FisherWords.NoDatabase(StudioLogValue.Cap(database.Identity), Fisher.Key));
        }
    }
}
