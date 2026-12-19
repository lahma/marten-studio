using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine.Persistence;
using Wolverine.Persistence.Durability;
using Wolverine.Runtime;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The parts of the catalog read from the host's own <c>IWolverineRuntime</c> (D57, "The stores"): the one place the module reads Wolverine's runtime. It reads what the runtime
/// already holds and calls nothing that finds, refreshes or migrates; <c>WolverineCallAllowListTests</c> lists every call of it. Before the host has started it resolves nothing of
/// Wolverine's: the singleton runtime is built on first resolution, so <see cref="State" /> asks the registrations and <c>ApplicationStarted</c> and every other member is read only after.
/// Covered by the fast suite on a real Wolverine host with no persistence, and by the live suite on a real message store.
/// </summary>
/// <remarks>The loops are indexed, never <c>foreach</c> over an interface: that would call <c>IDisposable.Dispose</c>, which the allow-list test reports wherever it is.</remarks>
/// <param name="services">The application's root service provider: this is a singleton.</param>
/// <param name="lifetime">The host's lifetime, whose <c>ApplicationStarted</c> says that Wolverine has found its stores.</param>
internal sealed class WolverineRuntimeStoreParts(IServiceProvider services, IHostApplicationLifetime lifetime) : IWolverineStoreParts
{
    /// <inheritdoc />
    public WolverineHostState State
    {
        get
        {
            if (!lifetime.ApplicationStarted.IsCancellationRequested)
            {
                // Not started: the registrations say whether there is a Wolverine, and nothing is resolved. A container that cannot say is taken to have one.
                IServiceProviderIsService? registrations = services.GetService<IServiceProviderIsService>();

                return registrations is null || registrations.IsService(typeof(IWolverineRuntime)) ? WolverineHostState.NotStarted : WolverineHostState.NoWolverine;
            }

            return services.GetService<IWolverineRuntime>() is null ? WolverineHostState.NoWolverine : WolverineHostState.Started;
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

            IReadOnlyList<MultiTenantedMessageStore> composites = stores.MultiTenanted;
            List<WolverineTenantedParts> result = new(composites.Count);

            for (int index = 0; index < composites.Count; index++)
            {
                MultiTenantedMessageStore composite = composites[index];

                result.Add(new WolverineTenantedParts(composite, composite.Main, new List<IMessageStore>(composite.Source.AllActive())));
            }

            return result;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<IMessageStore> Ancillary
    {
        get
        {
            AncillaryMessageStore[] ancillary = services.GetServices<AncillaryMessageStore>().ToArray();
            IMessageStore[] inners = new IMessageStore[ancillary.Length];

            for (int index = 0; index < ancillary.Length; index++)
            {
                inners[index] = ancillary[index].Inner;
            }

            return inners;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<IMessageStore> Registered => services.GetServices<IMessageStore>().ToArray();
}
