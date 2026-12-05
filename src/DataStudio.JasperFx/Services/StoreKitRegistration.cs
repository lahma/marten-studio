using DataStudio.Database.Services.Health;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataStudio.StoreKit.Services;

/// <summary>
/// Registers what the store kit's pages and services render with, for whichever store module's <c>Add…()</c> calls it, after the module's own seams (its settings, its data services and its
/// slots). Today it holds the default for the slots and the bound on the databases with state; the kit's services move in with their pages.
/// </summary>
/// <remarks><b>Nothing here changes how the host behaves.</b> Every service is registered with <c>TryAdd</c>; nothing connects at registration.</remarks>
internal static class StoreKitRegistration
{
    /// <summary>Registers the kit's services. A module registers its <see cref="StoreSlots" /> first; a module with none gets <see cref="StoreSlots.None" />.</summary>
    /// <param name="services">The application's service collection.</param>
    public static void AddStoreKit(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(StoreSlots.None);

        // The bound on databases with state (API design section 3.5) is the core's, and the engine registers it too: this registration keeps the lag history bounded per database in a store module
        // that has no Postgres engine under it (TryAdd, so one instance wherever the engine is present).
        services.TryAddSingleton<HealthDatabaseBound>();
    }
}
