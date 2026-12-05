using DataStudio.StoreKit.Components.Slots;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DataStudio.StoreKit.Services;

/// <summary>
/// Registers what the store kit's pages and services render with, for whichever store module's <c>Add…()</c> calls it, after the module's own seams (its settings, its data services and its
/// slots). Today it holds the default for the slots; the kit's services move in with their pages.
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
    }
}
