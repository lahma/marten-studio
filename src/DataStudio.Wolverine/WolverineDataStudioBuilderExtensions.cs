using System.Runtime.CompilerServices;

using DataStudio.Services.Settings;
using DataStudio.Wolverine;
using DataStudio.Wolverine.Internal;
using DataStudio.Wolverine.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataStudio;

/// <summary>Adds the Wolverine module to Data Studio.</summary>
public static class WolverineDataStudioBuilderExtensions
{
    /// <summary>
    /// Adds the Wolverine module to the studio: its pages and rail section join the shell's own (D34, D57).
    /// </summary>
    /// <remarks>
    /// <para>
    /// There is no map call of its own: <c>MapDataStudio()</c> serves the Wolverine pages under the studio's path, at <c>/wolverine</c>. The module reads the message stores of the
    /// application's own Wolverine, through Wolverine's own API, and needs no database module; it may be called twice.
    /// </para>
    /// <para>
    /// Nothing here connects to a message store, migrates one, sends a message or starts a service, and the registration changes nothing of the host's Wolverine.
    /// </para>
    /// </remarks>
    /// <param name="builder">The builder <c>AddDataStudio()</c> returned.</param>
    /// <param name="configure">Sets the policies, the capabilities and the query timeout.</param>
    /// <returns>The same builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The application was deployed without the DataStudio (the shell) build this one was released with, or with another version of it, or on a WolverineFx
    /// below 7.0.0 or of another major version.
    /// </exception>
    public static DataStudioBuilder AddWolverine(
        this DataStudioBuilder builder,
        Action<WolverineModuleOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Before anything that names a type of Wolverine's: this body names none, so the JIT can compile it and the guard can say what is wrong. Everything else
        // is in AddWolverineServices, which is NoInlining so that it is compiled only once the guard has passed. WolverineVersionGuardTests scans this method's IL.
        WolverineVersionGuard.Ensure();

        AddWolverineServices(builder, configure);

        return builder;
    }

    /// <summary>The body of <see cref="AddWolverine" />, once the shell and Wolverine are known to be the right builds.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddWolverineServices(
        DataStudioBuilder builder,
        Action<WolverineModuleOptions>? configure)
    {
        IServiceCollection services = builder.Services;

        // The module itself: TryAddEnumerable deduplicates by implementation type, so a second call adds it once.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStudioModule, WolverineModule>());

        // The options validation is registered once, whatever the number of calls: AddOptions is idempotent, and so is TryAddEnumerable below.
        services.AddOptions<WolverineModuleOptions>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Microsoft.Extensions.Options.IValidateOptions<WolverineModuleOptions>, WolverineOptionsValidator>());

        if (configure is not null)
        {
            services.Configure(configure);
        }

        // The store catalog: pure, reads what the host's Wolverine already holds when asked, and connects to nothing.
        services.TryAddSingleton<IWolverineStoreParts, WolverineRuntimeStoreParts>();
        services.TryAddSingleton<WolverineStoreCatalog>();
    }
}
