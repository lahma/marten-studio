using Fisher;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.StoreKit.Services;

namespace DataStudio.Fisher.Tests.Support;

/// <summary>
/// A <see cref="FisherComponentContext" /> with the store kit registered as the last step of the module will register it (<c>StoreKitRegistration.AddStoreKit</c>), over a real Fisher store the test
/// makes, for a test that renders a kit page or service in isolation before the module registers the kit itself (decision O1). The kit's routes are the module initializer's
/// (<see cref="StoreRoutesForFisherTests" />): <c>fisher</c> served over the <c>sqlite</c> pages' segment.
/// </summary>
/// <remarks>
/// The services a kit page injects - <c>IDocumentDataService</c>, <c>IEventDataService</c> and the rest - are the module's own, which a packet registers through its hook; a test of a page over a
/// fake registers the fake through <c>Create</c>'s <c>register</c> callback.
/// </remarks>
internal static class FisherKitPagesContext
{
    /// <summary>Creates the context.</summary>
    /// <param name="store">Configures the Fisher store the host registers.</param>
    /// <param name="configure">Configures the module's options.</param>
    /// <param name="register">The host's own registrations, and the fakes a page is rendered over, before the kit's.</param>
    public static FisherComponentContext Create(Action<StoreOptions> store, Action<FisherOptions>? configure = null, Action<IServiceCollection>? register = null) =>
        new(
            store,
            configure,
            services =>
            {
                register?.Invoke(services);
                StoreKitRegistration.AddStoreKit(services);
            });
}
