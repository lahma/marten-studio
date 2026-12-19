using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine.Persistence;
using Wolverine.Persistence.Durability;
using Wolverine.Runtime;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The parts of the catalog read from the host's own <c>IWolverineRuntime</c> (D57, "The stores"): the one place the module reads Wolverine's runtime. It reads what the runtime
/// already holds and calls nothing that finds, refreshes or migrates; <c>WolverineCallAllowListTests</c> lists every call of it. Covered live by the module's live suite, not by the fast one.
/// </summary>
/// <param name="services">The application's root service provider: this is a singleton.</param>
/// <param name="lifetime">The host's lifetime, whose <c>ApplicationStarted</c> says that Wolverine has found its stores.</param>
internal sealed class WolverineRuntimeStoreParts(IServiceProvider services, IHostApplicationLifetime lifetime) : IWolverineStoreParts
{
    /// <inheritdoc />
    public WolverineHostState State
    {
        get
        {
            if (services.GetService<IWolverineRuntime>() is null)
            {
                return WolverineHostState.NoWolverine;
            }

            return lifetime.ApplicationStarted.IsCancellationRequested ? WolverineHostState.Started : WolverineHostState.NotStarted;
        }
    }

    /// <inheritdoc />
    public IMessageStore? Main => services.GetService<IWolverineRuntime>()?.Stores.Main;

    /// <inheritdoc />
    public IReadOnlyList<WolverineTenantedParts> MultiTenanted
    {
        get
        {
            MessageStoreCollection? stores = services.GetService<IWolverineRuntime>()?.Stores;

            if (stores is null)
            {
                return [];
            }

            List<WolverineTenantedParts> result = [];

            foreach (MultiTenantedMessageStore composite in stores.MultiTenanted)
            {
                result.Add(new WolverineTenantedParts(composite, composite.Main, [.. composite.Source.AllActive()]));
            }

            return result;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<IMessageStore> Ancillary => [.. services.GetServices<AncillaryMessageStore>().Select(static x => x.Inner)];
}
