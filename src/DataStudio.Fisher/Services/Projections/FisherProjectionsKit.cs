using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using DataStudio.StoreKit.Services.Projections;

namespace DataStudio.Fisher.Services;

/// <summary>The projections area's hook of <see cref="FisherKitServices" />: the kit's <c>IProjectionDataService</c> and what it is built on.</summary>
internal static partial class FisherKitServices
{
    /// <summary>
    /// Registers the projections' service. The daemon is never built here (and nothing connects): the accessor finds the coordinator the application registered, when a page asks. The live state is
    /// a singleton, because the daemon's tracker is a process-wide object; everything about a circuit is scoped.
    /// </summary>
    /// <param name="services">The application's service collection.</param>
    static partial void AddProjections(IServiceCollection services)
    {
        services.TryAddSingleton<Projections.FisherLiveState>();
        services.TryAddScoped<Projections.FisherReach>();
        services.TryAddScoped<Projections.FisherDaemonAccessor>();
        services.TryAddScoped<IProjectionDataService, Projections.FisherProjectionDataService>();
        services.TryAddScoped<IParkedIdentityDataService, Projections.FisherParkedIdentityDataService>();
    }
}
