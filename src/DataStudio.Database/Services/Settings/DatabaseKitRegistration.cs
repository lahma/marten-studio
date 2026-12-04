using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Find;
using DataStudio.Database.Services.Live;
using DataStudio.Database.Services.Sources;
using DataStudio.Services;
using DataStudio.Services.Settings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataStudio.Database.Services.Settings;

/// <summary>
/// Registers what the database kit's pages render with - the scope, authorization, capability and audit services, the database browser's per-circuit memory,
/// the module itself and Find - for whichever database module's <c>Add…()</c> calls it. What a module reads its own database with (its catalog, its row and console
/// services, its rail, its health) is the module's own registration.
/// </summary>
/// <remarks>
/// <b>Nothing here changes how the host behaves.</b> Every service is registered with <c>TryAdd</c> so an application that registered its own first is the one that
/// answers; nothing connects at registration.
/// </remarks>
internal static class DatabaseKitRegistration
{
    /// <summary>Registers the kit's services. The module's descriptor, settings and marker are the module's own to register first.</summary>
    /// <param name="services">The application's service collection.</param>
    public static void AddDatabaseKit(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The database as a module of the shell: the root, always there (D34).
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStudioModule, DatabaseStudioModule>());

        // The shell's IShellSettings is the shell's own object, never this module's: the module's settings answer the shell's members from it.

        services.TryAddSingleton<StudioCapabilityGuard>();
        services.TryAddSingleton<StudioActionLogService>();

        // Scoped, because all of these are about one circuit: what it is pointed at and who is driving it.
        services.TryAddScoped<StudioState>();

        // What the database's scope gate answered for this circuit: written by the module's circuit host, read by its frame.
        services.TryAddScoped<DatabaseScopeAccess>();
        services.TryAddScoped<IStudioScopeCatalog, StudioScopeCatalog>();
        services.TryAddScoped<StudioAuthorization>();
        services.TryAddScoped<StudioSourceResolver>();
        services.TryAddScoped<StudioActionLog>();

        // The database's half of what a visitor may read of the ring: its entries are judged here, as every module's are by its own gate.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStudioAuditScopeGate, DatabaseAuditGate>());

        // The live-update loop's log is this module's: its own log methods, in place of the shell's default (the same sentences, with the
        // container's throttle for event 9220) - Replace, so that the answer does not depend on which of the two registered first. The shell's loop names no throttle:
        // the database side closes over the container's, so event 9220 takes its level where it is logged.
        services.Replace(ServiceDescriptor.Singleton(static provider => DatabaseLiveLogs.For(provider.GetService<StudioLogThrottle>())));

        // DB-5: the Rows tab's per-circuit memory - "Run anyway" answers, keyset history and the page a row
        // was opened from. Scoped, so it is one browser tab's and nobody else's.
        services.TryAddScoped<DatabaseBrowserState>();

        // 1.2-SCOPE-3: Find by id, the header's box. The service is the circuit's (one Find at a time, a newer one cancelling the one
        // in flight); each kind is a contributor that asks the service of the page its hit opens, under that page's gates. A module adds its kinds with
        // TryAddEnumerable, and a module with none draws no box. The relation kind is the kit's own class but needs the module's IDatabaseObjectService, which the kit
        // does not register, so the module that has one registers the kind beside it.
        services.TryAddScoped<FindService>();
    }
}
