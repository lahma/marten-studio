using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services.Relationships;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher;
using DataStudio.Fisher.Internal;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Services.Database;
using DataStudio.Fisher.Services.Schema;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.StoreKit.Services;

namespace DataStudio;

/// <summary>
/// Adds the Fisher module to Data Studio.
/// </summary>
public static class FisherDataStudioBuilderExtensions
{
    /// <summary>
    /// Adds the Fisher module to the studio: the scope, authorization, capability and audit services, and the database pages - the browser, Connection, Relationships, Storage and the
    /// SQL console - over the SQLite files of this application's Fisher stores.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No option points the module at a store. It renders the stores <em>this application</em> registered, which is why there is no connection string anywhere in the public API. Call
    /// this before or after the host's own Fisher registration; nothing connects until somebody opens a page, and the studio reads through a connection of its own - read-only, never
    /// pooled, interruptible (D52) - and never through one of the application's.
    /// </para>
    /// <para>
    /// Nothing here changes how the host behaves. No global JSON or SignalR option is touched, no middleware ordering is required, and every service is registered with
    /// <c>TryAdd</c> so an application that registered its own first is the one that answers. Call <c>MapDataStudio()</c> on the built application to map the endpoints.
    /// </para>
    /// <para>
    /// <b>One database module per application.</b> Calling this in an application that already added another database module throws, and so does the other way round: they share
    /// their services. Calling it twice is safe.
    /// </para>
    /// </remarks>
    /// <param name="builder">The builder <c>AddDataStudio()</c> returned.</param>
    /// <param name="configure">Configures the module.</param>
    /// <returns>The same builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// Another database module is already added to this builder's services, or the application carries a newer DataStudio, DataStudio.Sqlite, DataStudio.Database.Core,
    /// DataStudio.Database or DataStudio.JasperFx than the one this package was built with, or another build of the same version.
    /// </exception>
    public static DataStudioBuilder AddFisher(
        this DataStudioBuilder builder,
        Action<FisherOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Before anything that names a type of DataStudio.Sqlite, DataStudio.Database or DataStudio.Database.Core: this body names none, and everything else is in AddFisherServices,
        // which is NoInlining so that it is compiled only once the guard has passed - so a newer SQLite module or kit whose members moved, or another build of the same version, gets
        // the guard's message rather than a MissingMethodException. FisherVersionGuardTests scans this method's IL to keep it that way.
        FisherVersionGuard.Ensure();

        AddFisherServices(builder, configure);

        return builder;
    }

    /// <summary>The body of <see cref="AddFisher" />, once the SQLite module, the shell, the core and the kit are known to be the right ones.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddFisherServices(
        DataStudioBuilder builder,
        Action<FisherOptions>? configure)
    {
        IServiceCollection services = builder.Services;

        // The SQLite module's registration makes both claims first - the seam's and the module's marker - so that an engine registered alone and a second database module in this
        // container are refused before anything of this one is registered, and then registers everything the SQLite pages render with. It is given this module's source provider
        // in place of its own: the stores' files are the only sources under this module, never the application's own SQLite data sources.
        SqliteCoreRegistration.Add(
            services,
            FisherDescriptor.Marker,
            FisherDescriptor.Instance,
            static provider => new FisherSettings(
                provider.GetRequiredService<IOptions<FisherOptions>>(),
                provider.GetRequiredService<IShellSettings>()),
            registerSources: static sources =>
            {
                // The registry scans the collection lazily and the reader opens nothing of Fisher's: registering connects to nothing and reads no file.
                sources.TryAddSingleton(new FisherStoreRegistry(sources));
                sources.TryAddSingleton<FisherTenancyReader>();
                sources.TryAddScoped<FisherTenantDiscovery>();
                sources.TryAddScoped<IStudioSourceProvider, FisherSourceProvider>();

                // Whose each table of a file is (D27): the store's, from what its options declare, or the application's. Registered here, before the SQLite module's own answer (a source that declares
                // nothing) and the kit's default graph rules, which are registered with TryAdd after this callback runs, so that these are the ones that answer.
                sources.TryAddScoped<IDatabaseDeclarationsSource, FisherDatabaseDeclarationsSource>();
                sources.TryAddSingleton<IRelationshipGraphRules, FisherRelationshipGraphRules>();
                sources.TryAddScoped<IRelationshipNodeSource, FisherRelationshipNodeSource>();

                // The database pages' links into Documents, Streams, the feed and Projections are the store kit's, and no Schema link: the Schema page lists what differs from the options,
                // not each of the store's tables. Registered before the SQLite module's answer (no such screen), for the reason the declarations are.
                sources.TryAddSingleton<IStudioLinks, StoreLinks>();
            });

        // The store kit builds its addresses from the module's segment and the one the SQLite pages are served at; assigned once per process (D51), and only after the refusal above, so a
        // refused AddFisher() leaves no process-wide state behind. Nothing registered above reads a route until a page asks.
        StoreRoutes.Configure(FisherRoutes.Root, SqliteRoutes.Root);

        // The kit's settings seam, its slots and the module's own seams for the kit (the typed scope, the guarded read, the write gate), then one hook per area; and then the kit's own registration,
        // which adds its singletons and the Find contributors over the services above, so it is the last step. The kit's pages are served by the descriptor.
        FisherKitServices.Add(services);
        StoreKitRegistration.AddStoreKit(services);

        // The Schema page's service: per database file, the check and the preview on the SQLite module's guarded connection. It opens nothing at registration.
        services.TryAddScoped<IFisherSchemaService, FisherSchemaService>();

        // The bounds the options share with every database module.
        OptionsBuilder<FisherOptions> optionsBuilder = services
            .AddOptions<FisherOptions>()
            .ValidateBounds(FisherText.OptionsName, nameof(FisherOptions.MaxInlineValueBytes), Shape)
            .ValidateExactCountThreshold(FisherText.OptionsName, Shape)
            .ValidateCapabilities(FisherText.OptionsName, nameof(FisherCapabilities), Shape)
            .ValidateHealthInterval(FisherText.OptionsName, SqliteWords.HealthIntervalWhy, static options => options.HealthInterval);

        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }
    }

    /// <summary>The options every database module shares, as the shared validation reads them.</summary>
    private static DatabaseOptionsShape Shape(FisherOptions options) => new(
        options.DefaultPageSize,
        options.MaxPageSize,
        options.QueryTimeout,
        options.MaxInlineValueBytes,
        options.MaxSqlConsoleRows,
        options.ExactCountThreshold,
        options.Capabilities is not null);
}
