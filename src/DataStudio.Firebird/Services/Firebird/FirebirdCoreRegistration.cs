using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Database;
using DataStudio.Firebird.Services.Health;
using DataStudio.Firebird.Services.Sources;
using DataStudio.Services.Settings;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>Registers everything the Firebird pages render with, for <c>AddFirebird()</c>.</summary>
/// <remarks>
/// <b>Nothing here changes how the host behaves, and nothing connects.</b> Every service is registered with <c>TryAdd</c>, so an application that registered its own
/// first is the one that answers.
/// </remarks>
internal static class FirebirdCoreRegistration
{
    /// <summary>Registers the Firebird pages' services for the module <paramref name="marker" /> names.</summary>
    /// <param name="services">The application's service collection.</param>
    /// <param name="marker">The module being registered; a different database module already registered is refused.</param>
    /// <param name="descriptor">The module's descriptor.</param>
    /// <param name="settings">How the module's settings are built from the container.</param>
    /// <exception cref="InvalidOperationException">Another database module, or an engine alone, is already registered in this container.</exception>
    public static void Add(
        IServiceCollection services,
        StudioRegistrationMarker marker,
        StudioDescriptor descriptor,
        Func<IServiceProvider, IDatabaseSettings> settings)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(marker);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(settings);

        // First: an engine registered alone and a second database module in this container are refused before anything of this one is registered.
        DatabaseKitRegistration.AddDatabaseModule(services, marker, descriptor, settings, FirebirdWords.EngineBesideModule);

        // The registry captures this collection and scans it lazily, on first use: the registration may be called before the application registers its data source.
        services.TryAddSingleton(provider => new FirebirdSourceRegistry(services, provider, provider.GetService<TimeProvider>()));
        services.TryAddScoped<IStudioSourceProvider, FirebirdSourceProvider>();

        // The one way the module reads (D58), its reach check and the console's login: singletons, for they remember facts of a database, never of a visitor.
        services.TryAddSingleton(static provider =>
        {
            IOptions<FirebirdOptions> options = provider.GetRequiredService<IOptions<FirebirdOptions>>();
            return new FirebirdReader(() => options.Value.QueryTimeout, provider.GetService<TimeProvider>());
        });
        services.TryAddSingleton<FirebirdReachSource>();
        services.TryAddSingleton(static provider =>
            new FirebirdConsoleLogin(provider.GetRequiredService<IOptions<FirebirdOptions>>(), provider.GetRequiredService<FirebirdSourceRegistry>()));

        services.TryAddSingleton<IStudioLinks>(FirebirdLinks.Instance);

        // The database browser (D51): the catalog source and the engine are singletons, the row source is scoped, like the gate it stands behind.
        services.TryAddSingleton<IDatabaseEngine>(FirebirdEngine.Instance);
        services.TryAddSingleton<IDatabaseCatalogSource, FirebirdCatalogSource>();
        services.TryAddScoped<IDatabaseRowSource, FirebirdRowSource>();
        // A Firebird source declares nothing, so the module takes the kit's answer for a module with no store.
        services.TryAddScoped<IDatabaseDeclarationsSource, NoStoreDeclarationsSource>();
        DatabaseKitRegistration.AddDatabaseBrowser(services);

        // The SQL console: the kit's gate, audit and log over this module's engine.
        services.TryAddSingleton<IDatabaseConsoleEngine, FirebirdConsoleEngine>();
        DatabaseKitRegistration.AddDatabaseConsole(services);

        // The overview, the connection page and the storage page: each reads behind the source policy. The measure is apart: it reads every page, one run a database.
        services.TryAddScoped<FirebirdPageSource>();
        services.TryAddScoped<IFirebirdOverviewReader, FirebirdOverviewReader>();
        services.TryAddScoped<IFirebirdConnectionReader, FirebirdConnectionReader>();
        services.TryAddScoped<IFirebirdStorageReader, FirebirdStorageReader>();
        services.TryAddSingleton<FirebirdMeasureFlights>();
        services.TryAddSingleton<IFirebirdStatisticsRunner, FirebirdStatisticsRunner>();
        services.TryAddScoped<IFirebirdMeasureService, FirebirdMeasureService>();

        // The monitoring page: one snapshot of the monitoring tables for every circuit, handed out by a scoped service that stands behind the gates.
        services.TryAddSingleton<IFirebirdActivitySnapshots>(static provider =>
            new FirebirdActivitySnapshots(provider.GetRequiredService<FirebirdReader>(), provider.GetService<TimeProvider>()));
        services.TryAddScoped<IFirebirdActivityService, FirebirdActivityService>();

        // The Health page: the kit's sweep, report, mutes, badge and rail over this module's engine and checks, which read through the reader and the
        // monitoring page's snapshot.
        services.TryAddSingleton<IHealthSettings>(static provider => (IHealthSettings) provider.GetRequiredService<IDatabaseSettings>());
        services.TryAddSingleton(static provider => new FirebirdHealthRegistry(provider.GetRequiredService<StudioDescriptor>()));
        services.TryAddSingleton<IHealthEngine>(static provider => new FirebirdHealthEngine(
            provider.GetRequiredService<FirebirdHealthRegistry>(),
            provider.GetRequiredService<IHealthSettings>(),
            provider.GetRequiredService<FirebirdReader>(),
            provider.GetRequiredService<IFirebirdActivitySnapshots>()));
        services.TryAddSingleton<IHealthVisitorModule, FirebirdHealthVisitor>();
        DatabaseKitRegistration.AddDatabaseHealth(services, FirebirdHealthVisitor.MuteKeyPurpose);
    }
}
