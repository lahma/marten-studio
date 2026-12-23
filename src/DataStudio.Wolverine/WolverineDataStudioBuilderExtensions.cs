using System.Runtime.CompilerServices;

using DataStudio.Database.Services;
using DataStudio.Services;
using DataStudio.Services.Settings;
using DataStudio.Wolverine;
using DataStudio.Wolverine.Internal;
using DataStudio.Wolverine.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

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
        services.TryAddSingleton<IWolverineDurabilityParts, WolverineRuntimeDurabilityParts>();
        services.TryAddSingleton<IWolverineHandlerParts, WolverineRuntimeHandlerParts>();
        services.TryAddSingleton<IWolverineAgentParts, WolverineRuntimeAgentParts>();

        // Process-wide: the once-per-window helper of events 9720 and 9721, the capability guard (read live from the options), the shared snapshots of the stores' counts and the read runner.
        services.TryAddSingleton(static _ => new StudioLogThrottle());
        services.TryAddSingleton<WolverineCapabilityGuard>();
        services.TryAddSingleton<WolverineSnapshotCache>();
        services.TryAddSingleton<WolverineReads>();
        services.TryAddSingleton<WolverinePageLog>();

        // No TimeProvider is registered: registering Data Studio must not change the host, and a TryAdd here would swallow the host's own later TryAddSingleton<TimeProvider>(...). The services that need a clock take
        // the host's, when it has one, as an optional constructor parameter and the system's otherwise.

        // Scoped, because each is about one circuit: the visitor, the store it is pointed at and what it has been told.
        services.TryAddScoped<WolverineAuthorization>();
        services.TryAddScoped<WolverineState>();
        services.TryAddScoped<WolverineAuditSinks>();
        services.TryAddScoped<WolverineReplayConfirmations>();
        services.TryAddScoped<WolverineReplayGates>();
        services.TryAddScoped<WolverineWriteHooks>();
        services.TryAddScoped<WolverineActionLog>();
        services.TryAddScoped<WolverineStoresService>();
        services.TryAddScoped<WolverineDeadLettersService>();
        services.TryAddScoped<WolverineDeadLetterWrites>();
        services.TryAddScoped<WolverineStuckMessagesService>();
        services.TryAddScoped<WolverineScheduledMessagesService>();
        services.TryAddScoped<WolverineHandlersService>();

        // The Activity page shows an entry of this module only to a visitor who may make the same read.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStudioAuditScopeGate, WolverineAuditGate>());

        // The module's only hosted service: refuses to start a host with no Wolverine, a capability no policy answers, or two of a service the module takes one of (which it counts in the host's registrations).
        services.TryAddSingleton(new WolverineHostSeams(services));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, WolverineStartupGuard>());
    }
}
