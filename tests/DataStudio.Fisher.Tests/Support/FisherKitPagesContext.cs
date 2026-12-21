using Fisher;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Fisher.Tests.Support;

/// <summary>
/// A <see cref="FisherComponentContext" /> over a real Fisher store the test makes, for a test that renders a kit page or service: <c>AddFisher</c> registers the store kit itself (P402-7), so this
/// adds nothing of the kit's. The kit's routes are the module initializer's (<see cref="StoreRoutesForFisherTests" />): <c>fisher</c> served over the <c>sqlite</c> pages' segment.
/// </summary>
/// <remarks>
/// A test of a page over a fake registers the fake through <c>Create</c>'s <c>register</c> callback, which runs before the module's own registrations: every one of them is <c>TryAdd</c>, so the fake wins.
/// </remarks>
internal static class FisherKitPagesContext
{
    /// <summary>Creates the context.</summary>
    /// <param name="store">Configures the Fisher store the host registers.</param>
    /// <param name="configure">Configures the module's options.</param>
    /// <param name="register">The host's own registrations, and the fakes a page is rendered over, before the module's.</param>
    /// <param name="daemon">Whether the application registers Fisher's own coordinator, not started (<see cref="RunningDaemon" /> starts it).</param>
    public static FisherComponentContext Create(
        Action<StoreOptions> store,
        Action<FisherOptions>? configure = null,
        Action<IServiceCollection>? register = null,
        bool daemon = false) =>
        new(store, configure, register, daemon);
}
