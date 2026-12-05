using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Live;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Sqlite.Services.Sqlite;

/// <summary>
/// Registers everything the SQLite pages render with - the scope, authorization, capability and audit services, the database browser, the SQL console, the overview, Connection and
/// Storage reads and Relationships - for whichever module's <c>Add…()</c> calls it: <c>AddSqlite()</c>, or a module built on this one.
/// </summary>
/// <remarks>
/// <para>
/// The module supplies what makes it itself: its <see cref="StudioRegistrationMarker" />, its <see cref="StudioDescriptor" /> and its <see cref="IDatabaseSettings" />, which one
/// instance of its own options answers. The options themselves, and their validation, are the caller's: nothing here reads <see cref="SqliteOptions" /> but the SQLite module's own source
/// provider that <c>AddSqlite()</c> relies on. A module that answers the source seam itself passes the registration of its own provider (<c>registerSources</c>), which is then the only
/// provider of the container: the SQLite module's provider and its registry are not registered under that module's marker, so a host's own SQLite data source is never one of its sources.
/// </para>
/// <para>
/// <b>Nothing here changes how the host behaves.</b> Every service is registered with <c>TryAdd</c>, so an application that registered its own first is the one that answers.
/// </para>
/// </remarks>
internal static class SqliteCoreRegistration
{
    /// <summary>Registers the SQLite pages' services for the module <paramref name="marker" /> names.</summary>
    /// <param name="services">The application's service collection.</param>
    /// <param name="marker">The module being registered; a different database module already registered is refused.</param>
    /// <param name="descriptor">The module's descriptor.</param>
    /// <param name="settings">How the module's settings are built from the container: one instance, live over its options and the shell's settings.</param>
    /// <param name="registerSources">
    /// The registration of the module's own source provider, called after the claims and in place of the SQLite module's: <see langword="null" /> registers the SQLite module's, over the
    /// application's own data sources.
    /// </param>
    /// <exception cref="InvalidOperationException">Another database module, or an engine alone, is already registered in this container.</exception>
    public static void Add(
        IServiceCollection services,
        StudioRegistrationMarker marker,
        StudioDescriptor descriptor,
        Func<IServiceProvider, IDatabaseSettings> settings,
        Action<IServiceCollection>? registerSources = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(marker);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(settings);

        // First, so that an engine registered alone (which registers the same source seam) and a second database module in this container are refused before
        // anything of this one is registered: the claim on the seam is the core's, the module's marker the shell's. Both or neither: a refusal leaves the collection as it found it.
        int registered = services.Count;

        try
        {
            StudioSourceSeamClaim.Claim(services, marker.RegisteredBy, byModule: true, SqliteWords.EngineBesideModule);
            StudioRegistrationMarker.Claim(services, marker);
        }
        catch (InvalidOperationException)
        {
            while (services.Count > registered)
            {
                services.RemoveAt(services.Count - 1);
            }

            throw;
        }

        // The database's own descriptor, as itself: the static instance, never composed.
        services.TryAddSingleton(descriptor);

        // The module's settings answer the kit's interface: one instance, live over the options and the shell's settings.
        services.TryAddSingleton(settings);

        // One process-wide memory of which anomalies have already been reported, so a failure on a path every open page polls is a Warning once per source, database and
        // exception type per ten minutes and Debug in between. The host's TimeProvider when it registered one, the system clock when not.
        services.TryAddSingleton(static provider => new StudioLogThrottle(provider.GetService<TimeProvider>() ?? TimeProvider.System));

        // What the database kit's pages render with: the scope, authorization, capability and audit services, the browser's per-circuit memory, the module itself and Find.
        DatabaseKitRegistration.AddDatabaseKit(services);

        if (registerSources is not null)
        {
            // The module answers the source seam itself, over what it owns: the SQLite module's registry and provider are not registered, so nothing of the application's own data sources
            // is a source of this module.
            registerSources(services);
        }
        else
        {
            // The registry captures this collection and scans it lazily, on first use: the registration may be called before the application registers its data source, and a scan
            // now would find nothing. A singleton built by the container, so the provider it is handed is the root one - what the default source and every factory resolve from.
            services.TryAddSingleton(provider => new SqliteSourceRegistry(services, provider, provider.GetService<TimeProvider>()));

            // The source provider is scoped, as the seam asks: its refresh generation is the circuit's.
            services.TryAddScoped<IStudioSourceProvider, SqliteSourceProvider>();
        }

        // The shared seams only a UI has, answered for SQLite: no document, event or projection screen to link to.
        services.TryAddSingleton<IStudioLinks>(SqliteLinks.Instance);

        // The database's half of the rail (D34): its links carry the scope and two entries follow the scope's state. There is nothing to badge.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStudioModuleRail, PlainDatabaseModuleRail>());

        // The database browser: the catalog source and the engine are singletons (what they say is a fact about the database, and the kit's catalog caches it for every circuit), the row
        // source is scoped, like the gate it stands behind. The kit's catalog, gate, object service, row service, Relationships and Find's relation kind read through them (D51); the
        // module registers no graph rules, so a table is a table. Registered before AddDatabaseBrowser, which a host with no such source never calls.
        services.TryAddSingleton<IDatabaseEngine>(SqliteEngine.Instance);
        services.TryAddSingleton<IDatabaseCatalogSource, SqliteCatalogSource>();
        services.TryAddScoped<IDatabaseRowSource, SqliteRowSource>();

        // Who owns what: nobody - a SQLite source declares no store, so every object is the application's own, and its one schema is the source's.
        services.TryAddScoped<IDatabaseDeclarationsSource, SqliteDatabaseDeclarationsSource>();
        DatabaseKitRegistration.AddDatabaseBrowser(services);

        // The SQL console: the kit's gate, audit and log (D51) over this module's engine - the one statement on the guarded connection (D52), the Explain prefix and the library check. The
        // engine is a singleton (it keeps the library's version once read); the kit's service is scoped, like the gate it stands behind.
        services.TryAddSingleton<IDatabaseConsoleEngine>(static provider => new SqliteConsoleEngine(provider.GetService<TimeProvider>(), null));
        DatabaseKitRegistration.AddDatabaseConsole(services);

        // The overview's read: scoped, like every data service, behind the scope policy alone.
        services.TryAddScoped<ISqliteOverviewReader, SqliteOverviewReader>();

        // The Connection and Storage pages' reads: scoped as well, behind the scope policy alone (neither page is a read authorized like a write).
        services.TryAddScoped<ISqliteConnectionReader, SqliteConnectionReader>();
        services.TryAddScoped<ISqliteStorageReader, SqliteStorageReader>();
    }
}
