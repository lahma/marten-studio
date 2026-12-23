using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Wolverine.Internal;

/// <summary>
/// The host's own registrations, for the one question the startup guard asks of them: whether it registered two of a service the module takes one of. It reads the service collection and not the container, because resolving a service of the
/// host's at start would construct it, outside any scope (D57: registering Data Studio changes nothing of the host).
/// </summary>
/// <param name="services">The service collection <c>AddWolverine()</c> was called on; read once the host starts, so the order of the registrations does not matter.</param>
internal sealed class WolverineHostSeams(IServiceCollection services)
{
    /// <summary>How many of <typeparamref name="T" /> the host registered.</summary>
    /// <typeparam name="T">The service.</typeparam>
    public int CountOf<T>() => services.Count(static x => x.ServiceType == typeof(T) && !x.IsKeyedService);
}
