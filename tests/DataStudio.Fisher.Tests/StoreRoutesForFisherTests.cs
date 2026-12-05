using System.Runtime.CompilerServices;

using DataStudio.StoreKit.Services;

namespace DataStudio.Fisher.Tests;

/// <summary>
/// Assigns the store kit's routes the way <c>AddFisher()</c> does, before any test runs, so that a test which builds an address from a link class needs no host. The same values the module
/// assigns: the kit serves one module per process (D51), and a second assignment with other values throws - which is why this suite can never share a process with the Marten module's.
/// </summary>
internal static class StoreRoutesForFisherTests
{
#pragma warning disable CA2255 // A module initializer in a test assembly is the point: the routes are assigned before the first test touches a link class.
    [ModuleInitializer]
    internal static void Assign() => StoreRoutes.Configure("fisher", "sqlite");
#pragma warning restore CA2255
}
