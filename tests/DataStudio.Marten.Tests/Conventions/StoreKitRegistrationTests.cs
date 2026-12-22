using DataStudio.Database.Services.Find;
using DataStudio.Database.Services.Sources;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// <c>AddStoreKit</c> registers the kit's own services for any store module (3.0, P301-H), and nothing the module or an engine registers.
/// </summary>
public class StoreKitRegistrationTests
{
    [Fact]
    public void The_kit_registers_its_services_once_with_the_lifetimes_the_module_gave_them()
    {
        ServiceCollection services = new();

        StoreKitRegistration.AddStoreKit(services);
        StoreKitRegistration.AddStoreKit(services);

        (Type Service, ServiceLifetime Lifetime)[] expected =
        [
            (typeof(StoreSlots), ServiceLifetime.Singleton),
            (typeof(DeadLetterGroupCache), ServiceLifetime.Singleton),
            (typeof(EventTypeListingCache), ServiceLifetime.Singleton),
            (typeof(ShapeCheckCache), ServiceLifetime.Singleton),
            (typeof(EventFlowCache), ServiceLifetime.Singleton),
            (typeof(DocumentBrowserState), ServiceLifetime.Scoped),
            (typeof(IFindScopes), ServiceLifetime.Scoped),
            (typeof(IFindContributor), ServiceLifetime.Scoped),
            (typeof(IFindContributor), ServiceLifetime.Scoped),
            (typeof(IFindContributor), ServiceLifetime.Scoped),
            (typeof(IParkedIdentityDataService), ServiceLifetime.Scoped),
            (typeof(INavIndicatorContributor), ServiceLifetime.Scoped),
        ];

        services.Select(static x => (x.ServiceType, x.Lifetime)).Should().BeEquivalentTo(expected, "twice is the same as once, and nothing the module registers is registered here");
    }
}
