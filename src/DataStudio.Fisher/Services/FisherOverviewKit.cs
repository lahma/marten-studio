using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using DataStudio.Fisher.Services.Configuration;
using DataStudio.Fisher.Services.Shapes;
using DataStudio.Fisher.Services.Tenants;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Configuration;
using DataStudio.StoreKit.Services.Shapes;
using DataStudio.StoreKit.Services.Tenants;

namespace DataStudio.Fisher.Services;

/// <summary>
/// The overview pages' services of the store kit, for the Fisher module (D53, D54): the store card, the tenants, the configuration and the shape check of documents.
/// </summary>
/// <remarks>
/// <para>
/// The hooks are the ones <see cref="FisherKitServices.Add" /> calls, in order. Every registration is <c>TryAdd</c>, scoped as every data service is (each is about one circuit), and nothing
/// connects. <see cref="IStoreInfoService" /> is registered by the tenants' hook, because the configuration reads the store card's version from it.
/// </para>
/// <para>
/// <b>The shape check asks the container for the kit's cache when it runs</b>, not when it is built: the kit registers the cache as the module's last step (decision O1), and until then nothing of the
/// kit is in the container.
/// </para>
/// <para>
/// <b>The navigation indicators are the kit's own.</b> <c>StoreNavIndicatorContributor</c> reads <c>IEventDataService</c> and <c>IProjectionDataService</c> and names no store, and the kit registers
/// it (<c>StoreKitRegistration.AddStoreKit</c>), so the module registers nothing for them: <see cref="AddNavigation" /> has no implementation.
/// </para>
/// </remarks>
internal static partial class FisherKitServices
{
    /// <summary>The store card and the Tenants page.</summary>
    static partial void AddTenants(IServiceCollection services)
    {
        services.TryAddScoped<IStoreInfoService, FisherStoreInfoService>();
        services.TryAddScoped<ITenantOverviewService, FisherTenantOverviewService>();
    }

    /// <summary>The Configuration page.</summary>
    static partial void AddConfiguration(IServiceCollection services) =>
        services.TryAddScoped<IConfigurationService, FisherConfigurationService>();

    /// <summary>The document shape check.</summary>
    static partial void AddShapes(IServiceCollection services) =>
        services.TryAddScoped<IDocumentShapeCheck, FisherDocumentShapeCheck>();
}
