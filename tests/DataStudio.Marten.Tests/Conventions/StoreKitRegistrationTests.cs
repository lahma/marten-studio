using DataStudio.Database.Services.Find;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Sources;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// <c>AddStoreKit</c> registers the kit's own services for any store module (3.0, P301-H): the bound on databases with state among them, which a module with no Postgres engine under it needs and
/// which every Marten host hides because the engine registers it first.
/// </summary>
public class StoreKitRegistrationTests
{
    [Fact]
    public void The_bound_on_databases_with_state_is_registered_by_the_kit_with_no_engine_in_the_host()
    {
        ServiceCollection services = new();

        StoreKitRegistration.AddStoreKit(services);

        ServiceDescriptor bound = services.Should().ContainSingle(static x => x.ServiceType == typeof(HealthDatabaseBound)).Which;
        bound.Lifetime.Should().Be(ServiceLifetime.Singleton);
        bound.ImplementationType.Should().Be<HealthDatabaseBound>("registered by type, so a module with no engine gets the one the lag history is bounded by");
    }

    [Fact]
    public void An_instance_registered_before_the_kit_is_the_one_that_answers()
    {
        ServiceCollection services = new();
        HealthDatabaseBound own = new(capacity: 3);
        services.AddSingleton(own);

        StoreKitRegistration.AddStoreKit(services);

        services.Count(static x => x.ServiceType == typeof(HealthDatabaseBound)).Should().Be(1);
        services.BuildServiceProvider().GetRequiredService<HealthDatabaseBound>().Should().BeSameAs(own);
    }

    [Fact]
    public void The_kit_registers_its_services_once_with_the_lifetimes_the_module_gave_them()
    {
        ServiceCollection services = new();

        StoreKitRegistration.AddStoreKit(services);
        StoreKitRegistration.AddStoreKit(services);

        (Type Service, ServiceLifetime Lifetime)[] expected =
        [
            (typeof(StoreSlots), ServiceLifetime.Singleton),
            (typeof(HealthDatabaseBound), ServiceLifetime.Singleton),
            (typeof(StudioOperationTracker), ServiceLifetime.Singleton),
            (typeof(DaemonControlState), ServiceLifetime.Singleton),
            (typeof(ProjectionLagHistory), ServiceLifetime.Singleton),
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
