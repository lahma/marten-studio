using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher;
using DataStudio.Fisher.Internal;
using DataStudio.Fisher.Services;
using DataStudio.Services.Settings;
using DataStudio.Sqlite.Services.Sqlite;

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
    /// Another database module is already added to this builder's services, or the application carries a newer DataStudio, DataStudio.Sqlite, DataStudio.Database.Core or
    /// DataStudio.Database than the one this package was built with, or another build of the same version.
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

        // First, so that an engine registered alone, and a second database module in this container, are refused before anything of this one is registered: the claim on the source
        // seam is the core's and the module's marker the shell's. The SQLite module's registration below makes both again with this module's name, which changes nothing.
        StudioSourceSeamClaim.Claim(services, FisherDescriptor.Marker.RegisteredBy, byModule: true, SqliteWords.EngineBesideModule);
        StudioRegistrationMarker.Claim(services, FisherDescriptor.Marker);

        // What makes this module's source seam its own: the stores it registered, their files and their tenants, in place of the SQLite module's data sources. Registered before the SQLite
        // module's registration, which only adds its own provider where none is registered (TryAdd), so that the one that answers is this one. Nothing here connects, builds a store or
        // reads a file: the registry scans the collection on first use, and the reader opens nothing of Fisher's.
        services.TryAddSingleton(new FisherStoreRegistry(services));
        services.TryAddSingleton<FisherTenancyReader>();
        services.TryAddScoped<FisherTenantDiscovery>();
        services.TryAddScoped<IStudioSourceProvider, FisherSourceProvider>();

        // Everything the SQLite pages render with is registered there; what follows is this module's own options.
        SqliteCoreRegistration.Add(
            services,
            FisherDescriptor.Marker,
            FisherDescriptor.Instance,
            static provider => new FisherSettings(
                provider.GetRequiredService<IOptions<FisherOptions>>(),
                provider.GetRequiredService<IShellSettings>()));

        // The bounds the options share with every database module.
        OptionsBuilder<FisherOptions> optionsBuilder = services
            .AddOptions<FisherOptions>()
            .ValidateBounds(FisherText.OptionsName, nameof(FisherOptions.MaxInlineValueBytes), Shape)
            .ValidateExactCountThreshold(FisherText.OptionsName, Shape)
            .ValidateCapabilities(FisherText.OptionsName, nameof(FisherCapabilities), Shape);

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
