using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataStudio.Database.Services.Sources;

/// <summary>
/// The sources a database module offers, process-wide: the application's unkeyed <typeparamref name="TDataSource" /> found in
/// the service collection, then what the module's <c>AddDataSource</c> and <c>AddDatabaseSource</c> named - built on first
/// use, a failure remembered for ten seconds, and a host's database list remembered for a minute.
/// </summary>
/// <remarks>
/// <para>
/// <b>Lazy.</b> Holds the <see cref="IServiceCollection" /> captured at registration time and scans it on first use, because
/// a module may be registered before the application's data source. Only a descriptor whose service type is exactly
/// <typeparamref name="TDataSource" />, unkeyed, counts. And the <b>last</b> such descriptor decides, because it is the one
/// the container resolves: when it is a singleton the source is listed (a module whose data source type does not say what
/// kind of database it reaches resolves it once, at that first use, and lists it only when it is its own kind,
/// <see cref="ResolvesDefaultToRecogniseIt" />), and when it is scoped or transient it is not, whatever an earlier
/// registration said - resolving it would build a pool per circuit, or per resolution.
/// </para>
/// <para>
/// <b>Built from the root container, once.</b> A singleton itself, it holds the application's root
/// <see cref="IServiceProvider" />: the default data source is resolved from it, and a factory given to
/// <c>AddDataSource</c> or <c>AddDatabaseSource</c> is called with it exactly once - under a lock per source, so two
/// circuits asking at the same moment do not call it twice - and what it answers is kept for the process. Since that
/// answer outlives every scope, the provider a factory is handed resolves a data source or a database source only when
/// the container registers it as a singleton: a scoped or transient one is refused, and the source is unavailable with a
/// sentence that says why, rather than one visitor's instance being kept for everybody.
/// </para>
/// <para>
/// <b>Nothing connects.</b> Building a source is resolving it from the container or calling the host's factory once;
/// listing a host's databases is the host's own method, which by contract builds and changes nothing. A data source the
/// studio got from the application is never disposed by it.
/// </para>
/// <para>
/// <b>One identity, one database, for the life of the process.</b> Caches that are facts about a database - the
/// catalog, its columns, its sessions - are keyed on <see cref="IStudioDatabase.Identity" /> alone, and here an identity
/// is a name a source chose. So every identity is claimed by the first source that answers it: a single data source
/// claims its own key, and a host-listed name that another source already holds is left out of the later source's list
/// and counted. Two sources can never present one identity for two databases, which would hand one database's
/// cached catalog to a visitor admitted to the other.
/// </para>
/// </remarks>
/// <typeparam name="TDataSource">The module's data source: what the container's unkeyed registration and each factory answer.</typeparam>
/// <typeparam name="TDatabaseSource">The module's interface for a host that lists its databases itself.</typeparam>
internal abstract class StudioSourceRegistry<TDataSource, TDatabaseSource>
    where TDataSource : DbDataSource
    where TDatabaseSource : class
{
    /// <summary>How long a source that would not build is answered from memory.</summary>
    internal static readonly TimeSpan FailureCacheWindow = TimeSpan.FromSeconds(10);

    /// <summary>How long a host's database list is answered from memory (API design §3.3).</summary>
    internal static readonly TimeSpan ListCacheWindow = TimeSpan.FromSeconds(60);

    /// <summary>The most names one host list is read to (API design §3.3).</summary>
    internal const int MaxListedDatabases = 10_000;

    private readonly IServiceCollection services;
    private readonly IServiceProvider root;
    private readonly Lock gate = new();
    private readonly ConcurrentDictionary<string, Lock> builds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, StoreAvailability> failures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, object> built = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, HostList> lists = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> identities = new(StringComparer.OrdinalIgnoreCase);

    // A lock of its own, not the gate: a module may resolve the host's data source inside the scan, which runs the host's
    // registration code, and every list read and every build takes the gate.
    private readonly Lock scanGate = new();
    private DefaultScan? scanned;
    private long listGeneration;

    /// <param name="services">The application's service collection, scanned on first use.</param>
    /// <param name="root">The application's root service provider: what the default source and every factory resolve from.</param>
    /// <param name="timeProvider">The clock behind every cache and timeout; the system's when <see langword="null" />.</param>
    protected StudioSourceRegistry(IServiceCollection services, IServiceProvider root, TimeProvider? timeProvider)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(root);

        this.services = services;
        this.root = root;
        TimeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>The clock behind the caches and the host timeouts.</summary>
    public TimeProvider TimeProvider { get; }

    /// <summary>
    /// Whether the default source is listed only after it has been resolved and found to be this module's
    /// (<see cref="Refusal" />): for a module whose <typeparamref name="TDataSource" /> is a type any database's data source
    /// has. Otherwise the descriptor says enough, and nothing is resolved to list it. Every module answers it: one that
    /// forgot would list another database's data source as its own, or build the host's to draw a list.
    /// </summary>
    protected abstract bool ResolvesDefaultToRecogniseIt { get; }

    /// <summary>
    /// Why <paramref name="dataSource" /> is not one of this module's, or <see langword="null" /> when it is. Asked of the
    /// default source and of what every data source factory answers; it must open nothing.
    /// </summary>
    protected virtual string? Refusal(TDataSource dataSource) => null;

    /// <summary>The names the host's source lists: its own method.</summary>
    protected abstract IAsyncEnumerable<string> ListDatabasesAsync(TDatabaseSource source, CancellationToken cancellationToken);

    /// <summary>
    /// Says, once at the first listing, that the container's unkeyed data source is not a singleton and so is not listed:
    /// the module's own event.
    /// </summary>
    protected abstract void LogDefaultSkipped(ILogger logger, string lifetime);

    /// <summary>
    /// Says that names a host's source listed were left out: the module's own event, at the level its own throttle key
    /// gives.
    /// </summary>
    protected abstract void LogNamesLeftOut(ILogger logger, StudioLogThrottle? throttle, string sourceKey, int count, string reason);

    /// <summary>
    /// Every source, in order: <c>default</c> (when the container's last unkeyed data source is a singleton and the module's
    /// options include it), then each <c>AddDataSource</c>, then each <c>AddDatabaseSource</c>, in call order (API design
    /// §3.7).
    /// </summary>
    /// <param name="options">The module's options.</param>
    /// <param name="logger">Where the first scan says what it skipped, or <see langword="null" />.</param>
    public IReadOnlyList<StudioSourceRegistration> Registrations(StudioSourceOptions<TDataSource, TDatabaseSource> options, ILogger? logger = null)
    {
        List<StudioSourceRegistration> registrations = [];

        if (options.IncludeDefaultDataSource && HasDefault(logger))
        {
            registrations.Add(new StudioSourceRegistration(StudioSourceNames.Default, "Default", StudioSourceKind.DataSource));
        }

        foreach (StudioSourceDefinition<TDataSource, TDatabaseSource> definition in options.DataSources)
        {
            registrations.Add(new StudioSourceRegistration(definition.Name, definition.Name, StudioSourceKind.DataSource));
        }

        foreach (StudioSourceDefinition<TDataSource, TDatabaseSource> definition in options.DatabaseSources)
        {
            registrations.Add(new StudioSourceRegistration(definition.Name, definition.Name, StudioSourceKind.HostProvider));
        }

        // A single data source's one database is named by the source's key: claimed before any host list is read.
        foreach (StudioSourceRegistration registration in registrations)
        {
            if (registration.Kind == StudioSourceKind.DataSource)
            {
                identities.TryAdd(registration.Key, registration.Key);
            }
        }

        return registrations;
    }

    /// <summary>The registration with this key, ignoring case, or <see langword="null" />.</summary>
    public StudioSourceRegistration? Find(string? key, StudioSourceOptions<TDataSource, TDatabaseSource> options, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        foreach (StudioSourceRegistration registration in Registrations(options, logger))
        {
            if (string.Equals(registration.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return registration;
            }
        }

        return null;
    }

    /// <summary>The data source behind a <see cref="StudioSourceKind.DataSource" /> registration, or why there is none.</summary>
    /// <param name="registration">A registration this registry answered.</param>
    /// <param name="options">The module's options.</param>
    /// <param name="dataSource">The application's data source, when available.</param>
    public StoreAvailability TryResolveDataSource(
        StudioSourceRegistration registration,
        StudioSourceOptions<TDataSource, TDatabaseSource> options,
        [NotNullWhen(true)] out TDataSource? dataSource)
    {
        ArgumentNullException.ThrowIfNull(registration);

        StudioSourceDefinition<TDataSource, TDatabaseSource>? definition = Definition(registration, options.DataSources);
        bool isDefault = string.Equals(registration.Key, StudioSourceNames.Default, StringComparison.OrdinalIgnoreCase);

        StoreAvailability availability = TryBuild(
            registration.Key,
            typeof(TDataSource),
            isDefault
                ? services => Require(services.GetRequiredService<TDataSource>())
                : definition?.DataSource is { } factory
                    ? services => Require(factory(services) ?? throw new StudioSourceRefusedException(StudioSourceWords.FactoryReturnedNoDataSource))
                    : null,
            out object? instance);

        dataSource = instance as TDataSource;
        return availability;
    }

    /// <summary>The host's database source behind a <see cref="StudioSourceKind.HostProvider" /> registration, or why there is none.</summary>
    /// <param name="registration">A registration this registry answered.</param>
    /// <param name="options">The module's options.</param>
    /// <param name="source">The host's source, when available.</param>
    public StoreAvailability TryResolveDatabaseSource(
        StudioSourceRegistration registration,
        StudioSourceOptions<TDataSource, TDatabaseSource> options,
        [NotNullWhen(true)] out TDatabaseSource? source)
    {
        ArgumentNullException.ThrowIfNull(registration);

        StudioSourceDefinition<TDataSource, TDatabaseSource>? definition = Definition(registration, options.DatabaseSources);

        StoreAvailability availability = TryBuild(
            registration.Key,
            typeof(TDatabaseSource),
            definition?.DatabaseSource is { } factory
                ? services => factory(services) ?? throw new StudioSourceRefusedException(StudioSourceWords.FactoryReturnedNoDatabaseSource)
                : null,
            out object? instance);

        source = instance as TDatabaseSource;
        return availability;
    }

    /// <summary>
    /// The names <paramref name="source" /> lists, valid, distinct and claimed for it - from memory for a minute, read
    /// once however many callers ask at the same moment, and given <paramref name="timeout" /> to answer.
    /// </summary>
    /// <param name="key">The source's key.</param>
    /// <param name="source">The host's source.</param>
    /// <param name="timeout">How long the host's listing may take: the studio's <c>QueryTimeout</c>.</param>
    /// <param name="logger">Where names left out are counted.</param>
    /// <param name="throttle">The studio's throttle, or <see langword="null" /> for a Warning every time.</param>
    /// <param name="cancellationToken">Cancels this caller's wait, never a listing other callers share.</param>
    /// <exception cref="Exception">Whatever the host's listing threw, or a <see cref="TimeoutException" />; nothing is remembered then.</exception>
    public async ValueTask<IReadOnlyList<string>> ListAsync(
        string key,
        TDatabaseSource source,
        TimeSpan timeout,
        ILogger logger,
        StudioLogThrottle? throttle,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(logger);

        HostList list;
        lock (gate)
        {
            long generation = listGeneration;
            DateTimeOffset now = TimeProvider.GetUtcNow();

            if (!lists.TryGetValue(key, out HostList? cached)
                || cached.Generation != generation
                || cached.Pending.IsFaulted
                || cached.Pending.IsCanceled
                || (cached.Pending.IsCompletedSuccessfully && now - cached.ReadAt >= ListCacheWindow))
            {
                cached = new HostList(ReadListAsync(key, source, timeout, logger, throttle), now, generation);
                lists[key] = cached;
            }

            list = cached;
        }

        return await list.Pending.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Forgets every host's list, for the scope selector's refresh: the next listing asks the host again.</summary>
    public void InvalidateLists()
    {
        lock (gate)
        {
            listGeneration++;
            lists.Clear();
        }
    }

    private async Task<IReadOnlyList<string>> ReadListAsync(
        string key,
        TDatabaseSource source,
        TimeSpan timeout,
        ILogger logger,
        StudioLogThrottle? throttle)
    {
        // Off the caller's context and never on its token: the listing is shared, and one caller going away must not
        // cancel it for the others.
        await Task.Yield();

        using CancellationTokenSource limit = new(timeout, TimeProvider);

        List<string> names = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        int invalid = 0;
        int duplicate = 0;
        int another = 0;
        bool capped = false;

        try
        {
            await foreach (string? name in ListDatabasesAsync(source, limit.Token).WithCancellation(limit.Token).ConfigureAwait(false))
            {
                if (names.Count >= MaxListedDatabases)
                {
                    capped = true;
                    break;
                }

                if (name is null || !StudioSourceNames.IsValidDatabaseName(name))
                {
                    invalid++;
                    continue;
                }

                if (!seen.Add(name))
                {
                    duplicate++;
                    continue;
                }

                string owner = identities.GetOrAdd(name, key);
                if (!string.Equals(owner, key, StringComparison.OrdinalIgnoreCase))
                {
                    another++;
                    continue;
                }

                names.Add(name);
            }
        }
        catch (OperationCanceledException exception) when (limit.IsCancellationRequested)
        {
            // The host's listing ran out of time: a failure of the source, said as one - never a cancellation, which
            // every caller would read as its own page going away.
            throw new StudioSourceTimeoutException(StudioSourceWords.SourceDidNotList(key, timeout), exception);
        }

        Report(logger, throttle, key, invalid, "they do not match ^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$");
        Report(logger, throttle, key, duplicate, "they repeat another name of the source, ignoring case");
        Report(logger, throttle, key, another, "another source already names a database the same, ignoring case");

        if (capped)
        {
            // The list is not read past the cap - that is the cap's point - so how many more there were is not known: the
            // count is the first name left out.
            Report(logger, throttle, key, 1, "the source listed more than " + MaxListedDatabases.ToString(CultureInfo.InvariantCulture) + " databases, and the list was not read past the cap, so any more are not counted");
        }

        return names;
    }

    private void Report(ILogger logger, StudioLogThrottle? throttle, string key, int count, string reason)
    {
        if (count == 0)
        {
            return;
        }

        LogNamesLeftOut(logger, throttle, key, count, reason);
    }

    /// <summary>
    /// The application's root provider as a factory of the host's is handed it: it resolves a data source or a database source only when the container registers it as
    /// a singleton (see the class's summary). For a module's own factory that the registry does not call itself, such as a console login's.
    /// </summary>
    public IServiceProvider FactoryServices => new SingletonServices(root, services);

    /// <summary>
    /// Builds a source once: under its own lock, so concurrent first callers wait for the one call rather than making a
    /// second, and kept for the process once it succeeded. A failure is remembered for ten seconds.
    /// </summary>
    private StoreAvailability TryBuild(
        string key,
        Type serviceType,
        Func<IServiceProvider, object>? build,
        out object? instance)
    {
        instance = null;

        if (build is null)
        {
            return StoreAvailability.Unavailable(StudioSourceWords.NoDataSourceRegistered(key), TimeProvider.GetUtcNow());
        }

        lock (builds.GetOrAdd(key, static _ => new Lock()))
        {
            lock (gate)
            {
                if (built.TryGetValue(key, out object? existing))
                {
                    instance = existing;
                    return StoreAvailability.Available;
                }

                if (failures.TryGetValue(key, out StoreAvailability? failed)
                    && failed.At is { } failedAt
                    && TimeProvider.GetUtcNow() - failedAt < FailureCacheWindow)
                {
                    return failed;
                }
            }

            try
            {
                object created = build(new SingletonServices(root, services));

                lock (gate)
                {
                    failures.Remove(key);
                    built[key] = created;
                }

                instance = created;
                return StoreAvailability.Available;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                StoreAvailability unavailable = StoreAvailability.Unavailable(StudioSourceRefusedException.ShownReason(exception), TimeProvider.GetUtcNow());

                lock (gate)
                {
                    failures[key] = unavailable;
                }

                LogUnavailable(key, serviceType, exception);
                return unavailable;
            }
        }
    }

    /// <summary>
    /// 9210, under the category of the module's own registry. The failure cache expires every ten seconds and every polling
    /// page asks again after that, so the Warning is throttled across them, as every studio module throttles the same event.
    /// </summary>
    private void LogUnavailable(string key, Type serviceType, Exception exception)
    {
        LogLevel level = StudioLogThrottle.LevelOrWarning(
            root.GetService<StudioLogThrottle>(),
            "Store.Resolve",
            key,
            null,
            StudioLogThrottle.KindOf(exception));

        root.GetService<ILoggerFactory>()?
            .CreateLogger(GetType())
            .StoreUnavailable(level, key, serviceType.FullName ?? serviceType.Name, exception.Message);
    }

    private TDataSource Require(TDataSource dataSource) =>
        Refusal(dataSource) is { } refusal
            ? throw new StudioSourceRefusedException(refusal)
            : dataSource;

    private static StudioSourceDefinition<TDataSource, TDatabaseSource>? Definition(
        StudioSourceRegistration registration,
        IReadOnlyList<StudioSourceDefinition<TDataSource, TDatabaseSource>> definitions)
    {
        foreach (StudioSourceDefinition<TDataSource, TDatabaseSource> definition in definitions)
        {
            if (string.Equals(definition.Name, registration.Key, StringComparison.OrdinalIgnoreCase))
            {
                return definition;
            }
        }

        return null;
    }

    private bool HasDefault(ILogger? logger)
    {
        if (scanned is { } done)
        {
            return done.HasDefault;
        }

        lock (scanGate)
        {
            if (scanned is { } raced)
            {
                return raced.HasDefault;
            }

            // The last unkeyed registration is the one the container resolves, so it alone decides.
            ServiceDescriptor? last = SingletonServices.Last(services, typeof(TDataSource), keyed: false, key: null);
            bool hasDefault = false;

            if (last is { Lifetime: ServiceLifetime.Singleton })
            {
                hasDefault = !ResolvesDefaultToRecogniseIt || TryRecogniseDefault();
            }
            else if (last is { } skipped && logger?.IsEnabled(LogLevel.Information) == true)
            {
                LogDefaultSkipped(logger, skipped.Lifetime.ToString());
            }

            scanned = new DefaultScan(hasDefault);
            return hasDefault;
        }
    }

    /// <summary>Resolves the container's singleton data source once and keeps it when it is this module's; nothing connects.</summary>
    private bool TryRecogniseDefault()
    {
        try
        {
            TDataSource instance = root.GetRequiredService<TDataSource>();

            if (Refusal(instance) is not null)
            {
                return false;
            }

            lock (gate)
            {
                built[StudioSourceNames.Default] = instance;
            }

            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogUnavailable(StudioSourceNames.Default, typeof(TDataSource), exception);
            return false;
        }
    }

    /// <summary>What the scan found: whether the container's last unkeyed data source is listed.</summary>
    private sealed record DefaultScan(bool HasDefault);

    /// <summary>One host's list, shared by every caller while it is fresh.</summary>
    private sealed record HostList(Task<IReadOnlyList<string>> Pending, DateTimeOffset ReadAt, long Generation);

    /// <summary>
    /// The root provider as a source's factory sees it: everything resolves as the container would resolve it, except a
    /// data source or a database source the container does not register as a singleton, which is refused - because what
    /// the factory answers is kept for the life of the process.
    /// </summary>
    private sealed class SingletonServices(IServiceProvider root, IServiceCollection services)
        : IServiceProvider, IKeyedServiceProvider, ISupportRequiredService
    {
        public object? GetService(Type serviceType)
        {
            Require(serviceType, keyed: false, key: null);
            return root.GetService(serviceType);
        }

        public object GetRequiredService(Type serviceType)
        {
            Require(serviceType, keyed: false, key: null);
            return root.GetRequiredService(serviceType);
        }

        public object? GetKeyedService(Type serviceType, object? serviceKey)
        {
            Require(serviceType, keyed: true, serviceKey);
            return root is IKeyedServiceProvider keyed
                ? keyed.GetKeyedService(serviceType, serviceKey)
                : throw new StudioSourceRefusedException(StudioSourceWords.NoKeyedServices);
        }

        public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
        {
            Require(serviceType, keyed: true, serviceKey);
            return root.GetRequiredKeyedService(serviceType, serviceKey);
        }

        /// <summary>The last descriptor of <paramref name="type" /> (with <paramref name="key" />), as the container would pick it.</summary>
        public static ServiceDescriptor? Last(IServiceCollection services, Type type, bool keyed, object? key)
        {
            ServiceDescriptor? last = null;

            foreach (ServiceDescriptor descriptor in services)
            {
                if (descriptor.ServiceType == type
                    && descriptor.IsKeyedService == keyed
                    && (!keyed || Equals(descriptor.ServiceKey, key)))
                {
                    last = descriptor;
                }
            }

            return last;
        }

        private void Require(Type type, bool keyed, object? key)
        {
            if (!typeof(DbDataSource).IsAssignableFrom(type) && !typeof(TDatabaseSource).IsAssignableFrom(type))
            {
                return;
            }

            if (Last(services, type, keyed, key) is { Lifetime: not ServiceLifetime.Singleton } descriptor)
            {
                string registration = keyed ? " under the key '" + key + "'" : string.Empty;
                throw new StudioSourceRefusedException(StudioSourceWords.SingletonRequired(type.Name, registration, descriptor.Lifetime.ToString()));
            }
        }
    }
}
