using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Live;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Services.Settings;
using DataStudio.Sqlite;
using DataStudio.Sqlite.Internal;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sources;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio;

/// <summary>
/// Adds the SQLite module to Data Studio.
/// </summary>
public static class SqliteDataStudioBuilderExtensions
{
    /// <summary>
    /// Adds the SQLite module to the studio: its overview, the source provider that finds this application's SQLite databases, and the scope, authorization, capability and audit
    /// services the database pages share.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No option points the module at a database by connection string. It renders the databases <em>this application</em> registered - the unkeyed <c>DbDataSource</c> as
    /// <c>default</c> when its connections are SQLite connections, and whatever <see cref="SqliteOptions.AddDataSource" /> and <see cref="SqliteOptions.AddDatabaseSource" /> name. Call this
    /// before or after the application registers its data source; the scan that finds the default one runs lazily on first use, when the container is complete, and nothing connects
    /// until somebody opens a page. The studio reads through a connection of its own - read-only, never pooled, interruptible (D52) - and never through one of the application's.
    /// </para>
    /// <para>
    /// Nothing here changes how the host behaves. No global JSON or SignalR option is touched, no middleware ordering is required, and every service is registered with
    /// <c>TryAdd</c> so an application that registered its own first is the one that answers. Call <c>MapDataStudio()</c> on the built application to map the endpoints.
    /// </para>
    /// <para>
    /// <b>One database module per application.</b> Calling this in an application that already added another database module throws, and so does the other way
    /// round: they share their services. Calling it twice is safe.
    /// </para>
    /// </remarks>
    /// <param name="builder">The builder <c>AddDataStudio()</c> returned.</param>
    /// <param name="configure">Configures the module, including its sources.</param>
    /// <returns>The same builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// Another database module is already added to this builder's services, or the application carries a newer DataStudio, DataStudio.Database.Core or DataStudio.Database than the
    /// one this package was released with, or another build of the same version. A missing or older shell fails earlier, in the loader, with a <see cref="FileNotFoundException" />
    /// that names it and the version to pin.
    /// </exception>
    public static DataStudioBuilder AddSqlite(
        this DataStudioBuilder builder,
        Action<SqliteOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Before anything that names a type of DataStudio.Database or DataStudio.Database.Core: this body names none, and everything else is in AddSqliteServices, which is
        // NoInlining so that it is compiled only once the guard has passed - so a newer kit whose members moved, or another build of the same version, gets the guard's message
        // rather than a MissingMethodException. SqliteVersionGuardTests scans this method's IL to keep it that way.
        SqliteVersionGuard.Ensure();

        AddSqliteServices(builder, configure);

        return builder;
    }

    /// <summary>The body of <see cref="AddSqlite" />, once the shell, the core and the kit are known to be the right ones.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddSqliteServices(
        DataStudioBuilder builder,
        Action<SqliteOptions>? configure)
    {
        IServiceCollection services = builder.Services;

        // First, so that an engine registered alone (which registers the same source seam) and a second database module in this container are refused before
        // anything of this one is registered: the claim on the seam is the core's, the module's marker the shell's.
        StudioSourceSeamClaim.Claim(services, SqliteDescriptor.Marker.RegisteredBy, byModule: true, SqliteWords.EngineBesideModule);
        StudioRegistrationMarker.Claim(services, SqliteDescriptor.Marker);

        // The database's own descriptor, as itself: the static instance, never composed.
        services.TryAddSingleton(SqliteDescriptor.Instance);

        // The module's settings answer the kit's interface: one instance, live over the options and the shell's settings.
        services.TryAddSingleton<IDatabaseSettings>(static provider => new SqliteSettings(
            provider.GetRequiredService<IOptions<SqliteOptions>>(),
            provider.GetRequiredService<IShellSettings>()));

        // One process-wide memory of which anomalies have already been reported, so a failure on a path every open page polls is a Warning once per source, database and
        // exception type per ten minutes and Debug in between. The host's TimeProvider when it registered one, the system clock when not.
        services.TryAddSingleton(static provider => new StudioLogThrottle(provider.GetService<TimeProvider>() ?? TimeProvider.System));

        // The bounds the options share with every database module, then this module's own: the names its sources go by.
        OptionsBuilder<SqliteOptions> optionsBuilder = services
            .AddOptions<SqliteOptions>()
            .ValidateBounds(SqliteText.OptionsName, nameof(SqliteOptions.MaxInlineValueBytes), Shape)
            .ValidateExactCountThreshold(SqliteText.OptionsName, Shape)
            .ValidateCapabilities(SqliteText.OptionsName, nameof(SqliteCapabilities), Shape)
            .ValidateSourceNames();

        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }

        // What the database kit's pages render with: the scope, authorization, capability and audit services, the browser's per-circuit memory, the module itself and Find.
        DatabaseKitRegistration.AddDatabaseKit(services);

        // The registry captures this collection and scans it lazily, on first use: the registration may be called before the application registers its data source, and a scan
        // now would find nothing. A singleton built by the container, so the provider it is handed is the root one - what the default source and every factory resolve from.
        services.TryAddSingleton(provider => new SqliteSourceRegistry(services, provider, provider.GetService<TimeProvider>()));

        // The source provider is scoped, as the seam asks: its refresh generation is the circuit's.
        services.TryAddScoped<IStudioSourceProvider, SqliteSourceProvider>();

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

    /// <summary>The options every database module shares, as the shared validation reads them.</summary>
    private static DatabaseOptionsShape Shape(SqliteOptions options) => new(
        options.DefaultPageSize,
        options.MaxPageSize,
        options.QueryTimeout,
        options.MaxInlineValueBytes,
        options.MaxSqlConsoleRows,
        options.ExactCountThreshold,
        options.Capabilities is not null);
}
