using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using DataStudio.Fisher.Services.Shapes;
using DataStudio.StoreKit.Services.Events;
using DataStudio.StoreKit.Services.Shapes;

namespace DataStudio.Fisher.Services;

internal static partial class FisherKitServices
{
    /// <summary>
    /// The Events area (P402-3, P402-4): the events' data service, which the kit's pages and the Find contributors read through <see cref="IEventDataService" />, with time travel and the stepper
    /// behind it, and the event shape check. The three caches the service shares
    /// across circuits are the kit's and are registered here with <c>TryAdd</c>, so the kit's own registration (which adds them too) is a no-op beside it.
    /// </summary>
    static partial void AddEvents(IServiceCollection services)
    {
        services.TryAddSingleton<EventTypeListingCache>();
        services.TryAddSingleton<DeadLetterGroupCache>();
        services.TryAddSingleton<EventFlowCache>();

        services.TryAddScoped<Events.FisherAggregateService>();
        services.TryAddScoped<Events.FisherEventDataService>();
        services.TryAddScoped<IEventDataService>(static provider => provider.GetRequiredService<Events.FisherEventDataService>());
        services.TryAddScoped<IEventShapeCheck, FisherEventShapeCheck>();
    }
}
