using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services.Settings;
using DataStudio.Firebird;
using DataStudio.Firebird.Internal;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Services.Settings;

namespace DataStudio;

/// <summary>
/// Adds the Firebird module to Data Studio.
/// </summary>
public static class FirebirdDataStudioBuilderExtensions
{
    /// <summary>
    /// Adds the Firebird module to the studio: its overview, the source provider that finds this application's Firebird databases, and the scope, authorization,
    /// capability and audit services the database pages share.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No option points the module at a database by connection string. It renders the databases <em>this application</em> registered - the unkeyed <c>DbDataSource</c> as
    /// <c>default</c> when its connections are Firebird connections, and whatever <see cref="FirebirdOptions.AddDataSource" /> and
    /// <see cref="FirebirdOptions.AddDatabaseSource" /> name. Call this before or after the application registers its data source; the scan that finds the default one
    /// runs lazily on first use, when the container is complete, and nothing connects until somebody opens a page. The studio reads through connections of its own - never
    /// pooled, one read-only transaction each, under a time limit (D58) - and never through one of the application's.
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
    /// Another database module is already added to this builder's services, or the application carries a newer DataStudio, DataStudio.Database.Core or DataStudio.Database
    /// than the one this package was released with, or another build of the same version. A missing or older shell fails earlier, in the loader, with a
    /// <see cref="FileNotFoundException" /> that names it and the version to pin.
    /// </exception>
    public static DataStudioBuilder AddFirebird(
        this DataStudioBuilder builder,
        Action<FirebirdOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Before anything that names a type of DataStudio.Database or DataStudio.Database.Core: this body names none, and everything else is in AddFirebirdServices, which
        // is NoInlining so that it is compiled only once the guard has passed - so a newer kit whose members moved, or another build of the same version, gets the guard's
        // message rather than a MissingMethodException. FirebirdVersionGuardTests scans this method's IL to keep it that way.
        FirebirdVersionGuard.Ensure();

        AddFirebirdServices(builder, configure);

        return builder;
    }

    /// <summary>The body of <see cref="AddFirebird" />, once the shell, the core and the kit are known to be the right ones.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddFirebirdServices(
        DataStudioBuilder builder,
        Action<FirebirdOptions>? configure)
    {
        IServiceCollection services = builder.Services;

        // First, so that an engine registered alone and a second database module in this container are refused before anything of this one is registered.
        FirebirdCoreRegistration.Add(
            services,
            FirebirdDescriptor.Marker,
            FirebirdDescriptor.Instance,
            static provider => new FirebirdSettings(
                provider.GetRequiredService<IOptions<FirebirdOptions>>(),
                provider.GetRequiredService<IShellSettings>()));

        // The bounds the options share with every database module, then this module's own: the names its sources go by.
        OptionsBuilder<FirebirdOptions> optionsBuilder = services
            .AddOptions<FirebirdOptions>()
            .ValidateBounds(FirebirdText.OptionsName, nameof(FirebirdOptions.MaxInlineValueBytes), Shape)
            .ValidateExactCountThreshold(FirebirdText.OptionsName, Shape)
            .ValidateCapabilities(FirebirdText.OptionsName, nameof(FirebirdCapabilities), Shape)
            .ValidateSourceNames()
            .ValidateNoneCharacterSet()
            .ValidateHealthInterval(FirebirdText.OptionsName, FirebirdWords.HealthIntervalWhy, static options => options.HealthInterval);

        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }
    }

    /// <summary>The options every database module shares, as the shared validation reads them.</summary>
    private static DatabaseOptionsShape Shape(FirebirdOptions options) => new(
        options.DefaultPageSize,
        options.MaxPageSize,
        options.QueryTimeout,
        options.MaxInlineValueBytes,
        options.MaxSqlConsoleRows,
        options.ExactCountThreshold,
        options.Capabilities is not null);
}
