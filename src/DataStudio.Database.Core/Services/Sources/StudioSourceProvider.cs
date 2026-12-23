using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.Logging;

namespace DataStudio.Database.Services.Sources;

/// <summary>
/// A database module's <see cref="IStudioSourceProvider" />: the application's own data sources and the database sets it
/// lists itself (<see cref="StudioSourceRegistry{TDataSource,TDatabaseSource}" />), each one database or many, none with a
/// tenant.
/// </summary>
/// <remarks>
/// <para>
/// Scoped, as the interface asks: its refresh generation is the circuit's. Everything process-wide - which sources
/// exist, what each built, a host's list - is the registry's.
/// </para>
/// <para>
/// <b>Cardinality.</b> A data source is one database, <see cref="StudioDatabaseCardinality.Single" />. A host's database
/// source is <see cref="StudioDatabaseCardinality.DynamicMultiple" />: its list may change while the process runs, so the
/// picker draws a refresh beside it. Neither has a tenant selector; a scope naming a tenant is refused as an unknown one
/// is.
/// </para>
/// </remarks>
/// <typeparam name="TDataSource">The module's data source.</typeparam>
/// <typeparam name="TDatabaseSource">The module's interface for a host that lists its databases itself.</typeparam>
/// <typeparam name="THandover">What a host's database source hands over for one database.</typeparam>
internal abstract class StudioSourceProvider<TDataSource, TDatabaseSource, THandover> : IStudioSourceProvider
    where TDataSource : DbDataSource
    where TDatabaseSource : class
    where THandover : class
{
    private readonly StudioSourceRegistry<TDataSource, TDatabaseSource> registry;
    private readonly ILogger logger;
    private readonly StudioLogThrottle? throttle;
    private long generation;

    /// <param name="registry">The process's sources. Nothing is resolved from the circuit's own scope: the registry builds every source from the root container, once.</param>
    /// <param name="logger">The module's own provider's logger.</param>
    /// <param name="throttle">The studio's throttle, or <see langword="null" /> for a Warning every time.</param>
    protected StudioSourceProvider(StudioSourceRegistry<TDataSource, TDatabaseSource> registry, ILogger logger, StudioLogThrottle? throttle)
    {
        this.registry = registry;
        this.logger = logger;
        this.throttle = throttle;
    }

    /// <summary>The module's options, read when they are needed and not before.</summary>
    protected abstract StudioSourceOptions<TDataSource, TDatabaseSource> Options { get; }

    /// <summary>The module's name, as its sentences say it.</summary>
    protected abstract string ModuleName { get; }

    /// <summary>The one database of a data source that built, named by the source's key.</summary>
    protected abstract IStudioDatabase CreateDatabase(string key, TDataSource dataSource);

    /// <summary>Asks the host for one database: <see langword="null" /> when it no longer has it.</summary>
    protected abstract ValueTask<THandover?> HandOverAsync(TDatabaseSource host, string name, CancellationToken cancellationToken);

    /// <summary>The database over what the host handed over.</summary>
    protected abstract IStudioDatabase CreateHostDatabase(string identity, THandover handover);

    /// <summary>What a page may say of what the host's own code threw while it opened a database.</summary>
    protected abstract string HostFailureWords(Exception exception);

    /// <summary>What an unattended caller is told of a source that would not build.</summary>
    protected abstract string NotBuiltReason(string sourceKey);

    /// <summary>What an unattended caller is told of a host's list that could not be read.</summary>
    protected abstract string NotListedReason(string sourceKey);

    /// <inheritdoc />
    public IReadOnlyList<StudioSourceRegistration> Registrations() => registry.Registrations(Options, logger);

    /// <inheritdoc />
    public StudioSourceRegistration? Find(string? key) => registry.Find(key, Options, logger);

    /// <inheritdoc />
    public StoreAvailability TryResolve(StudioSourceRegistration registration, [NotNullWhen(true)] out IStudioSource? source)
    {
        ArgumentNullException.ThrowIfNull(registration);

        source = null;

        if (registry.Find(registration.Key, Options, logger) is not { } known)
        {
            return StoreAvailability.Unavailable(StudioSourceWords.NoDataSourceRegistered(registration.Key), DateTimeOffset.UtcNow);
        }

        if (known.Kind == StudioSourceKind.HostProvider)
        {
            StoreAvailability listed = registry.TryResolveDatabaseSource(known, Options, out TDatabaseSource? host);
            if (listed.IsAvailable && host is not null)
            {
                source = new HostSource(known, host, this);
            }

            return listed;
        }

        StoreAvailability availability = registry.TryResolveDataSource(known, Options, out TDataSource? dataSource);
        if (availability.IsAvailable && dataSource is not null)
        {
            source = new StudioDataSourceSource(known, CreateDatabase(known.Key, dataSource), ModuleName);
        }

        return availability;
    }

    /// <inheritdoc />
    /// <remarks>Also forgets every host's database list, so the refresh beside the picker asks the host again.</remarks>
    public void Invalidate()
    {
        Interlocked.Increment(ref generation);
        registry.InvalidateLists();
    }

    /// <inheritdoc />
    public long Generation => Interlocked.Read(ref generation);

    /// <inheritdoc />
    /// <remarks>
    /// Every source in order. A data source is its one database, named by its key - and is not built to say so: a source
    /// that will not build is found out by whoever resolves it. A host's source is every name it lists, through the
    /// registry's minute-long cache, and nothing it names is opened; a source that will not build, or whose list cannot be
    /// read, is one <see cref="StudioSweepTargetOutcome.SourceNotReached" />.
    /// </remarks>
    public async IAsyncEnumerable<StudioListedDatabase> ListUnattendedAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (StudioSourceRegistration registration in Registrations())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (registration.Kind == StudioSourceKind.DataSource)
            {
                // Its one database's identity is its key: nothing needs building to name it.
                yield return new StudioListedDatabase(registration, StudioSweepTargetOutcome.Database, registration.Key) { SingleDatabaseSource = true };
                continue;
            }

            if (!TryResolve(registration, out IStudioSource? source).IsAvailable || source is not HostSource host)
            {
                // TryResolve has logged why, throttled (9210).
                yield return new StudioListedDatabase(registration, StudioSweepTargetOutcome.SourceNotReached);
                continue;
            }

            IReadOnlyList<string>? names = await host.TryListAsync(cancellationToken).ConfigureAwait(false);

            if (names is null)
            {
                yield return new StudioListedDatabase(registration, StudioSweepTargetOutcome.SourceNotReached);
                continue;
            }

            if (names.Count == 0)
            {
                yield return new StudioListedDatabase(registration, StudioSweepTargetOutcome.SourceNotEnumerated, Count: 0, Detail: "the source listed no databases");
                continue;
            }

            foreach (string name in names)
            {
                yield return new StudioListedDatabase(registration, StudioSweepTargetOutcome.Database, name);
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// A data source answers for its key, or for an empty id. A host's source answers for a name it lists - from the same
    /// cache - and the host is asked for that one database for this operation alone (API design §3.3): null is "not found",
    /// and a throw or a timeout is "not reached", logged at Debug, because the caller counts it.
    /// </remarks>
    public async ValueTask<StudioUnattendedResolution> ResolveUnattendedAsync(string sourceKey, string databaseId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceKey);
        ArgumentNullException.ThrowIfNull(databaseId);

        if (Find(sourceKey) is not { } registration)
        {
            return StudioUnattendedResolution.NotFound(StudioSourceWords.NoDataSourceRegistered(sourceKey));
        }

        if (!TryResolve(registration, out IStudioSource? source).IsAvailable || source is null)
        {
            // TryResolve has logged why, throttled (9210).
            return StudioUnattendedResolution.NotReached(NotBuiltReason(registration.Key));
        }

        if (source is StudioDataSourceSource single)
        {
            return databaseId.Length > 0 && !string.Equals(databaseId, single.Database.Identity, StringComparison.OrdinalIgnoreCase)
                ? StudioUnattendedResolution.NotFound(StudioSourceWords.DataSourceIsOneDatabase(registration.Key, single.Database.Identity, databaseId))
                : StudioUnattendedResolution.Of(
                    new ResolvedSource(new StudioScope(registration.Key, single.Database.Identity, null), registration, single.Database));
        }

        HostSource host = (HostSource) source;
        IReadOnlyList<string>? names = await host.TryListAsync(cancellationToken).ConfigureAwait(false);

        if (names is null)
        {
            return StudioUnattendedResolution.NotReached(NotListedReason(registration.Key));
        }

        string? name = databaseId.Length == 0
            ? (names.Count > 0 ? names[0] : null)
            : names.FirstOrDefault(x => string.Equals(x, databaseId, StringComparison.OrdinalIgnoreCase));

        if (name is null)
        {
            return StudioUnattendedResolution.NotFound(StudioSourceWords.DataSourceListsNoDatabase(registration.Key, databaseId));
        }

        (IStudioDatabase? opened, bool failed) = await host.TryOpenAsync(name, cancellationToken).ConfigureAwait(false);

        return opened is not null
            ? StudioUnattendedResolution.Of(new ResolvedSource(new StudioScope(registration.Key, name, null), registration, opened))
            : failed
                ? StudioUnattendedResolution.NotReached(StudioSourceWords.DatabaseNotHandedOver(registration.Key, name))
                : StudioUnattendedResolution.NotFound(StudioSourceWords.DatabaseGone(registration.Key, name));
    }

    /// <inheritdoc />
    /// <remarks>
    /// Each data source registration's instance - the one the studio builds for the source, once - and nothing else. <b>A host's
    /// database source is never asked</b>: it is promised that the studio asks it for a database only for one somebody opens or
    /// a sweep reaches, and a host that builds lazily would have every tenant's built by the first sweep of an unrelated check.
    /// Lazy: the reader that stops early resolves no more sources than it needs.
    /// </remarks>
    public async IAsyncEnumerable<DbDataSource> HeldDataSourcesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (StudioSourceRegistration registration in Registrations())
        {
            cancellationToken.ThrowIfCancellationRequested();

            // TryResolve has logged why a source would not build, throttled (9210).
            if (registration.Kind == StudioSourceKind.DataSource
                && TryResolve(registration, out IStudioSource? source).IsAvailable
                && source is StudioDataSourceSource { Database.DataSource: { } dataSource })
            {
                yield return dataSource;
            }
        }
    }

    /// <summary>The host's list, through the registry's minute-long cache.</summary>
    private ValueTask<IReadOnlyList<string>> ListAsync(string key, TDatabaseSource host, CancellationToken cancellationToken) =>
        registry.ListAsync(key, host, Options.QueryTimeout, logger, throttle, cancellationToken);

    /// <summary>
    /// What the application hands over for <paramref name="name" />, asked of the host for this operation and never
    /// remembered (API design §3.3): <see langword="null" /> when the host no longer has it.
    /// </summary>
    /// <exception cref="TimeoutException">The host did not answer within <c>QueryTimeout</c>.</exception>
    private async ValueTask<THandover?> OpenAsync(TDatabaseSource host, string key, string name, CancellationToken cancellationToken)
    {
        TimeSpan timeout = Options.QueryTimeout;
        using CancellationTokenSource timer = new(timeout, registry.TimeProvider);
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);

        try
        {
            return await HandOverAsync(host, name, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested && timer.IsCancellationRequested)
        {
            throw new StudioSourceTimeoutException(StudioSourceWords.SourceDidNotHandOver(key, StudioLogValue.Cap(name), timeout), exception);
        }
    }

    /// <summary>Logs a host list that could not be read, as the scope selector's own listing does (9213, throttled).</summary>
    internal void ListFailed(string key, Exception exception)
    {
        LogLevel level = StudioLogThrottle.LevelOrWarning(throttle, "Store.Databases", key, null, StudioLogThrottle.KindOf(exception));
        logger.StoreDatabasesUnreadable(level, exception, key);
    }

    /// <summary>Logs a host-listed database that could not be opened during a sweep, at Debug: the sweep counts it.</summary>
    private void OpenFailed(string key, Exception exception)
    {
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(exception, "Data Studio could not open a database of source {SourceKey} for a sweep", key);
        }
    }

    /// <summary>
    /// A host's database source (issue #8, G11): the names it lists, each opened through the host only when a scope or a
    /// sweep reaches it.
    /// </summary>
    private sealed class HostSource(
        StudioSourceRegistration registration,
        TDatabaseSource host,
        StudioSourceProvider<TDataSource, TDatabaseSource, THandover> provider) : IStudioSource
    {
        /// <inheritdoc />
        public StudioSourceRegistration Registration { get; } = registration;

        /// <inheritdoc />
        public StudioDatabaseCardinality Cardinality => StudioDatabaseCardinality.DynamicMultiple;

        /// <inheritdoc />
        public bool ShowsTenantSelector => false;

        /// <inheritdoc />
        /// <remarks>Names only: nothing is opened, so listing five hundred tenants builds no pool.</remarks>
        public async ValueTask<IReadOnlyList<IStudioDatabase>> DatabasesAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<string> names = await provider.ListAsync(Registration.Key, host, cancellationToken).ConfigureAwait(false);
            return [.. names.Select(name => (IStudioDatabase) new HostListedDatabase(Registration.Key, name))];
        }

        /// <inheritdoc />
        public ValueTask<TenantList> DiscoverTenantsAsync(IStudioDatabase database, IReadOnlyList<IStudioDatabase> all, CancellationToken cancellationToken) =>
            ValueTask.FromResult(TenantList.Unavailable);

        /// <inheritdoc />
        /// <exception cref="KeyNotFoundException">
        /// The scope names a tenant, names no database - never "the first one", whatever a policy said about an empty id - or
        /// the host no longer has the database.
        /// </exception>
        /// <exception cref="StudioStoreUnavailableException">The host could not hand the database over.</exception>
        public async ValueTask<ResolvedSource> CompleteAsync(
            StudioScope scope,
            IStudioDatabase database,
            IReadOnlyList<IStudioDatabase> all,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(scope);
            ArgumentNullException.ThrowIfNull(database);

            StudioTenancy.RefuseTenant(scope, Registration.Key, provider.ModuleName);

            THandover? handover;
            try
            {
                handover = await provider.OpenAsync(host, Registration.Key, database.Identity, cancellationToken).ConfigureAwait(false);
            }
            catch (StudioSourceTimeoutException timeout)
            {
                // The studio's own sentence: the key, a bounded name and the limit.
                throw new StudioStoreUnavailableException(Registration.Key, timeout.Message, "data source", timeout);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The name is the host's list's, so it goes in escaped and bounded (H1); the reason under H1b's rule
                // (the module's words for a host failure), and the exception travels as the inner exception, which the
                // resolver logs once (1.0-HARD).
                throw new StudioStoreUnavailableException(
                    Registration.Key,
                    StudioSourceWords.DatabaseCouldNotBeOpened(StudioLogValue.Cap(database.Identity), provider.HostFailureWords(exception)),
                    "data source",
                    exception);
            }

            if (handover is null)
            {
                throw new KeyNotFoundException(StudioSourceWords.ScopeDatabaseGone(Registration.Key, StudioLogValue.Cap(database.Identity)));
            }

            return new ResolvedSource(scope, Registration, provider.CreateHostDatabase(database.Identity, handover));
        }

        /// <summary>The host's list, or <see langword="null" /> when it could not be read (logged as 9213).</summary>
        public async ValueTask<IReadOnlyList<string>?> TryListAsync(CancellationToken cancellationToken)
        {
            try
            {
                return await provider.ListAsync(Registration.Key, host, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                provider.ListFailed(Registration.Key, exception);
                return null;
            }
        }

        /// <summary>One listed database opened for a sweep: the database, or nothing because it left the list, or a failure.</summary>
        public async ValueTask<(IStudioDatabase? Database, bool Failed)> TryOpenAsync(string name, CancellationToken cancellationToken)
        {
            try
            {
                THandover? handover = await provider.OpenAsync(host, Registration.Key, name, cancellationToken).ConfigureAwait(false);
                return (handover is null ? null : provider.CreateHostDatabase(name, handover), false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                provider.OpenFailed(Registration.Key, exception);
                return (null, true);
            }
        }
    }
}

/// <summary>One of the application's data sources: one database, named by the source's key.</summary>
/// <param name="registration">The registration.</param>
/// <param name="database">Its one database.</param>
/// <param name="moduleName">The module's name, as its sentences say it.</param>
internal sealed class StudioDataSourceSource(StudioSourceRegistration registration, IStudioDatabase database, string moduleName) : IStudioSource
{
    /// <inheritdoc />
    public StudioSourceRegistration Registration { get; } = registration;

    /// <summary>Its one database.</summary>
    public IStudioDatabase Database { get; } = database;

    /// <inheritdoc />
    public StudioDatabaseCardinality Cardinality => StudioDatabaseCardinality.Single;

    /// <inheritdoc />
    public bool ShowsTenantSelector => false;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<IStudioDatabase>> DatabasesAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<IStudioDatabase>>([Database]);

    /// <inheritdoc />
    public ValueTask<TenantList> DiscoverTenantsAsync(IStudioDatabase database, IReadOnlyList<IStudioDatabase> all, CancellationToken cancellationToken) =>
        ValueTask.FromResult(TenantList.Unavailable);

    /// <inheritdoc />
    public ValueTask<ResolvedSource> CompleteAsync(
        StudioScope scope,
        IStudioDatabase database,
        IReadOnlyList<IStudioDatabase> all,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(database);

        StudioTenancy.RefuseTenant(scope, Registration.Key, moduleName);
        return ValueTask.FromResult(new ResolvedSource(scope, Registration, database));
    }
}

/// <summary>What every scope of a source without tenants must say before it is completed.</summary>
internal static class StudioTenancy
{
    /// <summary>
    /// Refuses a scope that names a tenant, and one that names no database, with the answer an unknown one gets.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>No tenant:</b> a plain source has none.
    /// </para>
    /// <para>
    /// <b>A database, always.</b> The shared resolver matches an empty database id to a source's first database, and the
    /// policy it asked first was asked about the empty id - so a handler that allows <c>""</c> (which the studio asks
    /// only to list a source that would not build) would be answered with whichever database the source lists first,
    /// one it refuses by name included. Every scope the studio builds names its database; one that does not is refused
    /// here, for a host's database source and for a single data source alike (the module's resource).
    /// </para>
    /// <para>
    /// The tenant is the visitor's own text, from <c>?tenant=</c> or a circuit, and the message is logged and audited
    /// whole (H1): it goes in escaped and bounded (<see cref="StudioLogValue.Cap" />), as the resolver's own refusals do.
    /// </para>
    /// </remarks>
    /// <exception cref="KeyNotFoundException"><paramref name="scope" /> names a tenant, or no database.</exception>
    public static void RefuseTenant(StudioScope scope, string sourceKey, string moduleName)
    {
        if (scope.TenantId is { } tenant)
        {
            throw new KeyNotFoundException(StudioSourceWords.NoTenants(StudioLogValue.Cap(tenant), sourceKey, moduleName));
        }

        if (string.IsNullOrEmpty(scope.DatabaseId))
        {
            throw new KeyNotFoundException(StudioSourceWords.ScopeNamesNoDatabase(sourceKey, moduleName));
        }
    }
}
