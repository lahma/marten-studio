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
    /// across circuits are the kit's, registered by the kit's own registration.
    /// </summary>
    static partial void AddEvents(IServiceCollection services)
    {
        services.TryAddScoped<Events.FisherAggregateService>();
        services.TryAddScoped<Events.FisherEventDataService>();
        services.TryAddScoped<IEventDataService>(static provider => provider.GetRequiredService<Events.FisherEventDataService>());
        services.TryAddScoped<IEventShapeCheck, FisherEventShapeCheck>();
    }
}
