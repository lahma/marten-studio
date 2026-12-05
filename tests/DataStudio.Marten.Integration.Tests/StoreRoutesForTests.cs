using System.Runtime.CompilerServices;

using DataStudio.StoreKit.Services;

namespace DataStudio.Marten.Integration.Tests;

/// <summary>
/// Assigns the store kit's routes the way <c>AddMarten()</c> does, before any test runs, so that a test which builds an address from a link class (<c>EventLinks.StreamsRoute</c>) needs no host.
/// The same values the module assigns: the kit serves one module per process (D51), and a second assignment with other values throws.
/// </summary>
internal static class StoreRoutesForTests
{
#pragma warning disable CA2255 // A module initializer in a test assembly is the point: the routes are assigned before the first test touches a link class.
    [ModuleInitializer]
    internal static void Assign() => StoreRoutes.Configure("marten", "postgres");
#pragma warning restore CA2255
}
